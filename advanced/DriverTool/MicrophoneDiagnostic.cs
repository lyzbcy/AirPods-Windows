using System.Globalization;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text.Json;
using AirPodsBuddy.Beta;
using AirPodsBuddy.Transport;

[SupportedOSPlatform("windows")]
sealed class MicrophoneDiagnostic(string executable, FileStream pinnedExecutable, ushort vendor, ushort product, bool class2) : IDisposable
{
    public static MicrophoneDiagnostic Open(string vendorText, string productText, bool class2)
    {
        var (vendor, product) = ReadIds(vendorText, productText);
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
            return new MicrophoneDiagnostic(path, file, vendor, product, class2);
        }
        catch { file.Dispose(); throw; }
    }

    static (ushort Vendor, ushort Product) ReadIds(string vendorText, string productText)
    {
        if (vendorText.Length != 4 || !ushort.TryParse(vendorText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort vendor) ||
            vendor is 0 or ushort.MaxValue || productText.Length != 4 ||
            !ushort.TryParse(productText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort product) || product == 0)
            throw new ArgumentException("The owner must supply authorized USB vendor and product IDs in four hexadecimal digits");
        return (vendor, product);
    }

    // An isolated enumeration test. No Bluetooth adapter or audio source is
    // opened, and the crash watcher is restricted to the microphone journal.
    public enum EnumerationProfile { Audio1, Audio2, VendorControl }

    public static async Task EnumerateTestAsync(string vendorText, string productText, EnumerationProfile profile)
    {
        var (vendor, product) = ReadIds(vendorText, productText);
        RecoveryOwner.RequireProtectedDirectory();
        using var lease = RecoveryOwner.AcquireRadioLease();
        if (RecoveryOwner.HasVirtualJournal)
            throw new InvalidOperationException("A previous USB/IP export is awaiting cleanup");
        using var client = InstalledUsbIpClient.Open();
        using var watcher = await RecoveryOwner.StartWatcherAsync(microphoneOnly: true);
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        bool vendorControl = profile == EnumerationProfile.VendorControl;
        using var microphone = vendorControl ? null : new UsbAudioMicrophone(vendor, product, (_, _) => ValueTask.FromResult(0),
            class2: profile == EnumerationProfile.Audio2);
        var control = vendorControl ? new UsbEnumerationControl(vendor, product) : null;
        var observed = new EnumerationFixture((IUsbTransferDevice?)microphone ?? control!);
        var description = microphone?.DescribeExport() ?? control!.DescribeExport();
        string operation = vendorControl ? "usb-control-enumeration" : "microphone-enumeration";
        var baseline = await ObservePnpAsync(vendor, product, lifetime.Token);
        int imports = 0;
        var server = new UsbIpExportServer(description.Device, description.Interfaces, () =>
        {
            Interlocked.Increment(ref imports);
            return observed;
        });
        var serving = server.RunAsync(lifetime.Token);
        bool recorded = false;
        try
        {
            if (serving.IsCompleted) await serving;
            RecoveryOwner.RecordVirtualExport(server.Port, UsbIpExportKind.Microphone);
            recorded = true;
            using (var attach = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                attach.CancelAfter(TimeSpan.FromSeconds(8));
                int port = await client.AttachAsync(server.Port, attach.Token, UsbIpExportKind.Microphone);
                Console.WriteLine(JsonSerializer.Serialize(new { operation, attached = true, virtualPort = port }));
            }
            var snapshots = new List<PnpObservation>();
            for (int i = 0; i < 10; i++)
            {
                snapshots.Add(await ObservePnpAsync(vendor, product, lifetime.Token));
                await Task.Delay(TimeSpan.FromSeconds(1), lifetime.Token);
            }
            int? highestMatchingCount = snapshots.Max(snapshot => snapshot.MatchingVirtualNodes);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                operation, phase = "pnp-observation", baseline.MatchingVirtualNodes,
                baselineInstallQueue = baseline.InstallQueue.ToString(), highestMatchingCount,
                readableNodeSnapshots = snapshots.Count(snapshot => snapshot.MatchingVirtualNodes.HasValue),
                pendingInstallSnapshots = snapshots.Count(snapshot => snapshot.InstallQueue == WindowsPnp.InstallQueueState.Pending),
                unreadableInstallSnapshots = snapshots.Count(snapshot => snapshot.InstallQueue == WindowsPnp.InstallQueueState.Unavailable)
            }));
        }
        finally
        {
            try
            {
                if (recorded)
                {
                    await RecoveryOwner.RecoverMicrophoneOnlyAsync(client);
                    Console.WriteLine(JsonSerializer.Serialize(new { operation, detached = true }));
                }
            }
            finally
            {
                lifetime.Cancel();
                await serving;
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    operation, profile = profile.ToString(),
                    imports, observed.ControlRequests, observed.DescriptorRequests, observed.Stalls, observed.InputRequests,
                    controls = observed.ControlStages()
                }));
            }
        }
    }

    sealed record PnpObservation(int? MatchingVirtualNodes, WindowsPnp.InstallQueueState InstallQueue);

    static Task<PnpObservation> ObservePnpAsync(ushort vendor, ushort product, CancellationToken cancellation) =>
        Task.Run(() =>
        {
            int? matching = null;
            try { matching = WindowsPnp.CountVirtualUsbDevices(vendor, product); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            return new PnpObservation(matching, WindowsPnp.ReadInstallQueue());
        }, cancellation).WaitAsync(cancellation);

    sealed class EnumerationFixture(IUsbTransferDevice device) : IUsbIsoInputDevice
    {
        int control, descriptors, stalls, input;
        readonly List<ControlStage> controls = [];
        sealed record ControlStage(string Setup, int Requested, int Status, int Returned);

        public object[] ControlStages()
        {
            lock (controls) return controls.ToArray();
        }

        public int ControlRequests => Volatile.Read(ref control);
        public int DescriptorRequests => Volatile.Read(ref descriptors);
        public int Stalls => Volatile.Read(ref stalls);
        public int InputRequests => Volatile.Read(ref input);

        public async Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation)
        {
            if (request.Endpoint == 0)
            {
                Interlocked.Increment(ref control);
                if (request.Setup.Length == 8 && request.Setup[0] == 0x80 && request.Setup[1] == 6)
                    Interlocked.Increment(ref descriptors);
            }
            var result = await device.TransferAsync(request, cancellation);
            if (request.Endpoint == 0 && request.Setup.Length == 8)
            {
                lock (controls)
                    if (controls.Count < 32)
                        controls.Add(new(Convert.ToHexString(request.Setup), request.Length, result.Status, result.ActualLength));
            }
            if (result.Status == -32) Interlocked.Increment(ref stalls);
            return result;
        }

        public Task<UsbCompletion> TransferIsoInputAsync(UsbRequest request, CancellationToken cancellation)
        {
            Interlocked.Increment(ref input);
            return device is IUsbIsoInputDevice iso ? iso.TransferIsoInputAsync(request, cancellation)
                : Task.FromResult(new UsbCompletion(-32, [], 0));
        }
    }

    public Task RunAsync(Session session, HciUsbBridge bridge, InstalledUsbIpClient client,
        NamedPipeServerStream? controls, CancellationToken cancellation) =>
        controls is null
            ? RunCaptureDiagnosticAsync(session, bridge, client, cancellation)
            : LocalRadioControl.ServeDuringMicrophoneAsync(controls, session,
                stop => RunCaptureDiagnosticAsync(session, bridge, client, stop), cancellation);

    async Task RunCaptureDiagnosticAsync(Session session, HciUsbBridge bridge, InstalledUsbIpClient client,
        CancellationToken cancellation)
    {
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Task<HciTargetLink.MicrophoneConflict> conflict = bridge.WaitForMicrophoneConflictAsync(guard.Token);
        if (conflict.IsCompleted)
        {
            ReportConflict(await conflict);
            return;
        }
        var buffer = new PcmCaptureBuffer();
        using var microphone = new UsbAudioMicrophone(vendor, product, buffer, class2: class2);
        var description = microphone.DescribeExport();
        int import = 0;
        int firstUsbBytes = 0;
        var server = new UsbIpExportServer(description.Device, description.Interfaces, () =>
        {
            if (Interlocked.Exchange(ref import, 1) != 0) throw new IOException("Microphone diagnostic import ended");
            return microphone;
        }, onIsoInputSent: bytes =>
        {
            if (Interlocked.CompareExchange(ref firstUsbBytes, bytes, 0) != 0) return;
            try { Console.WriteLine(JsonSerializer.Serialize(new { operation = "microphone-usb", firstPcmBytesSent = bytes })); }
            catch (IOException) { }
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
                Console.WriteLine(JsonSerializer.Serialize(new { operation = "microphone-attach", virtualPort, profile = class2 ? "Audio2" : "Audio1" }));
            }
            if (conflict.IsCompleted)
            {
                ReportConflict(await conflict);
                return;
            }
            using var captureLifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            Task streams = microphone.RunCaptureStreamsAsync(
                (generation, stop) => RunCaptureAsync(session, microphone, generation, stop), captureLifetime.Token);
            await Task.WhenAny(streams, conflict);
            if (conflict.IsCompletedSuccessfully)
            {
                captureLifetime.Cancel();
                ReportConflict(await conflict);
                try { await streams; }
                catch (OperationCanceledException) when (captureLifetime.IsCancellationRequested) { }
            }
            else await streams;
        }
        finally
        {
            guard.Cancel();
            servingLifetime.Cancel();
            try { await serving; }
            finally { try { Console.WriteLine(JsonSerializer.Serialize(new { operation = "microphone-pcm-accounting", counts = buffer.Accounting })); } catch (IOException) { } }
        }
    }

    async Task RunCaptureAsync(Session session, UsbAudioMicrophone microphone, int generation,
        CancellationToken cancellation)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        Console.WriteLine("{\"operation\":\"microphone-usb\",\"streamingInterfaceSelected\":true}");
        await using var decoder = await FfmpegAacEldDecoder.StartAsync(executable,
            AapMicrophoneProtocol.AudioSpecificConfig, pcm => microphone.TryWriteCapturePcm(generation, pcm.Span),
            () => microphone.ClearCapturePcm(generation), active.Token);
        Task captured = session.CaptureMicrophoneAsync(decoder.WriteAsync, TimeSpan.FromSeconds(5),
            active.Token, idlePacketTimeout: TimeSpan.FromSeconds(5));
        Task decoded = ObserveDecoderAsync();
        try
        {
            Task first = await Task.WhenAny(decoded, captured);
            await first;
        }
        finally
        {
            active.Cancel();
            try { await Task.WhenAll(captured, decoded); }
            catch (OperationCanceledException) when (active.IsCancellationRequested) { }
        }

        async Task ObserveDecoderAsync()
        {
            using (var firstOutput = CancellationTokenSource.CreateLinkedTokenSource(active.Token))
            {
                firstOutput.CancelAfter(TimeSpan.FromSeconds(10));
                try { await decoder.WaitForPcmAsync(firstOutput.Token); }
                catch (OperationCanceledException) when (!active.IsCancellationRequested)
                { throw new TimeoutException("No accepted PCM came from the decoder"); }
            }
            active.Token.ThrowIfCancellationRequested();
            Console.WriteLine("{\"operation\":\"microphone-capture\",\"decodedPcm\":true,\"sampleRate\":48000}");
            await decoder.WaitForOutputLossAsync(TimeSpan.FromSeconds(5), active.Token);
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
