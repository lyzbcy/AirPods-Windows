using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using AirPodsBuddy.Beta;
using AirPodsBuddy.Transport;

[SupportedOSPlatform("windows")]
sealed class MicrophoneDiagnostic(string executable, FileStream pinnedExecutable, ushort vendor, ushort product) : IDisposable
{
    public static MicrophoneDiagnostic Open(string vendorText, string productText)
    {
        if (vendorText.Length != 4 || !ushort.TryParse(vendorText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort vendor) ||
            vendor is 0 or ushort.MaxValue || productText.Length != 4 ||
            !ushort.TryParse(productText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort product) || product == 0)
            throw new ArgumentException("The owner must supply authorized USB vendor and product IDs in four hexadecimal digits");
        string path = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_FFMPEG")
            ?? throw new ArgumentException("The owner must supply the local FFmpeg binary");
        string hash = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_FFMPEG_SHA256")
            ?? throw new ArgumentException("The owner must supply the expected FFmpeg SHA-256");
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || hash.Length != 64)
            throw new ArgumentException("Expected a local FFmpeg path and SHA-256");
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(file), Convert.FromHexString(hash)))
                throw new IOException("FFmpeg checksum did not match");
            return new MicrophoneDiagnostic(path, file, vendor, product);
        }
        catch { file.Dispose(); throw; }
    }

    public async Task RunAsync(Session session, HciUsbBridge bridge, InstalledUsbIpClient client, CancellationToken cancellation)
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task<HciTargetLink.MicrophoneConflict> conflict = bridge.WaitForMicrophoneConflictAsync(guard.Token);
        if (conflict.IsCompleted)
        {
            ReportConflict(await conflict);
            return;
        }
        var buffer = new PcmCaptureBuffer();
        using var microphone = new UsbAudioMicrophone(vendor, product, buffer);
        var description = microphone.DescribeExport();
        int import = 0;
        var server = new UsbIpExportServer(description.Device, description.Interfaces, () =>
        {
            if (Interlocked.Exchange(ref import, 1) != 0) throw new IOException("Microphone diagnostic import ended");
            return microphone;
        });
        using var servingLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var serving = server.RunAsync(servingLifetime.Token);
        try
        {
            if (serving.IsCompleted) await serving;
            RecoveryOwner.RecordVirtualExport(server.Port, UsbIpExportKind.Microphone);
            using (var attach = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                attach.CancelAfter(TimeSpan.FromSeconds(10));
                int virtualPort = await client.AttachAsync(server.Port, attach.Token, UsbIpExportKind.Microphone);
                Console.WriteLine(JsonSerializer.Serialize(new { operation = "microphone-attach", virtualPort }));
            }
            var state = microphone.CaptureState;
            while (!state.Streaming)
            {
                Task change = microphone.WaitForCaptureChangeAsync(state.Generation, servingLifetime.Token);
                if (await Task.WhenAny(change, conflict) == conflict)
                {
                    ReportConflict(await conflict);
                    break;
                }
                await change;
                state = microphone.CaptureState;
            }
            if (state.Streaming)
                await RunCaptureAsync(session, microphone, state.Generation, buffer, conflict, cancellation);
        }
        finally
        {
            guard.Cancel();
            servingLifetime.Cancel();
            await serving;
        }
    }

    async Task RunCaptureAsync(Session session, UsbAudioMicrophone microphone, int generation,
        PcmCaptureBuffer buffer, Task<HciTargetLink.MicrophoneConflict> conflict, CancellationToken cancellation)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        await using var decoder = await FfmpegAacEldDecoder.StartAsync(executable,
            AapMicrophoneProtocol.AudioSpecificConfig, buffer, active.Token);
        if (conflict.IsCompleted)
        {
            ReportConflict(await conflict);
            return;
        }
        Task streamChanged = microphone.WaitForCaptureChangeAsync(generation, active.Token);
        if (streamChanged.IsCompleted)
        {
            await streamChanged;
            return;
        }
        Task captured = session.CaptureMicrophoneAsync(decoder.WriteAsync, TimeSpan.FromSeconds(5), active.Token);
        Task decoded = decoder.WaitForPcmAsync(active.Token);
        try
        {
            Task first = await Task.WhenAny(decoded, captured, streamChanged, conflict);
            if (conflict.IsCompleted)
            {
                ReportConflict(await conflict);
                return;
            }
            await first;
            if (first == decoded && !streamChanged.IsCompleted)
            {
                Console.WriteLine("{\"operation\":\"microphone-capture\",\"decodedPcm\":true,\"sampleRate\":48000}");
                Task terminal = await Task.WhenAny(captured, streamChanged, conflict);
                if (conflict.IsCompleted) ReportConflict(await conflict);
                else await terminal;
            }
        }
        finally
        {
            active.Cancel();
            try { await Task.WhenAll(captured, decoded, streamChanged); }
            catch (OperationCanceledException) when (active.IsCancellationRequested) { }
        }
    }

    static void ReportConflict(HciTargetLink.MicrophoneConflict conflict) =>
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            operation = "microphone-capture",
            state = conflict == HciTargetLink.MicrophoneConflict.HandsFree ? "hands-free-observed" : "target-link-lost"
        }));

    public void Dispose() => pinnedExecutable.Dispose();
}
