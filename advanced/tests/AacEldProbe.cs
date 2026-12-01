using System.Diagnostics;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using AirPodsBuddy.Beta;
using AirPodsBuddy.Transport;

// Optional offline test of the decoder already installed on the test machine.
// The sample is external. PCM stays in memory and is never played or recorded.
static class AacEldProbe
{
    [SupportedOSPlatform("windows")]
    public static async Task CheckCombinedControlAsync(Action<bool, string> check)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var wire = new CaptureProbeChannel();
        await using var session = new Session(wire);
        await session.StartAsync(true, TimeSpan.FromSeconds(1), limit.Token);
        string nonce = Guid.NewGuid().ToString("N");
        await using var server = LocalRadioControl.CreatePipe(nonce);
        await using var desktop = new NamedPipeClientStream(".", "AirPodsBuddy-Radio-" + nonce,
            PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        using var microphone = new UsbAudioMicrophone(0x1234, 0x5678, new PcmCaptureBuffer());
        UsbRequest control = new(1, 0x10002, false, 0, 0, 0, 0, -1, 0, [], [], []);
        Task<UsbCompletion> UsbControl(string setup) =>
            microphone.TransferAsync(control with { Setup = Convert.FromHexString(setup) }, limit.Token);
        await UsbControl("0009010000000000");
        var consumed = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
        var combined = LocalRadioControl.ServeDuringMicrophoneAsync(server, session,
            token => microphone.RunCaptureStreamsAsync((_, stream) =>
                session.CaptureMicrophoneAsync((frame, _) =>
                {
                    consumed.TrySetResult(frame.Span[0]);
                    return ValueTask.CompletedTask;
                }, TimeSpan.FromSeconds(2), stream), token), limit.Token);
        await desktop.ConnectAsync(limit.Token);
        using var reader = new StreamReader(desktop);
        check((await reader.ReadLineAsync(limit.Token))?.Contains("channel-open") == true && !wire.Started,
            "combined_diagnostic_exposes_the_noise_pipe_before_windows_opens_the_microphone");
        await UsbControl("010B010001000000");
        check(await wire.MicrophoneCommands.Reader.ReadAsync(limit.Token), "opening_usb_capture_starts_the_earbud_microphone");
        await desktop.WriteAsync("transparency\n"u8.ToArray(), limit.Token);
        await wire.NoiseWrite.Task.WaitAsync(limit.Token);
        wire.SendAudio([[0x31, 0x32]]);
        check(await consumed.Task.WaitAsync(limit.Token) == 0x31 && !wire.Stopped,
            "h2_microphone_frames_continue_during_an_outstanding_noise_command");
        wire.SendReport(Protocol.SetNoise(NoiseMode.Transparency));
        using var reply = JsonDocument.Parse((await reader.ReadLineAsync(limit.Token))!);
        check(reply.RootElement.GetProperty("observedMode").GetString() == "Transparency" &&
            reply.RootElement.GetProperty("matched").GetBoolean(), "combined_diagnostic_returns_the_earbuds_noise_report");
        await UsbControl("010B000001000000");
        check(!await wire.MicrophoneCommands.Reader.ReadAsync(limit.Token), "closing_usb_capture_stops_the_earbud_microphone");
        await desktop.WriteAsync("status\n"u8.ToArray(), limit.Token);
        using var idleReply = JsonDocument.Parse((await reader.ReadLineAsync(limit.Token))!);
        check(idleReply.RootElement.GetProperty("observedMode").GetString() == "Transparency" && !combined.IsCompleted,
            "closing_usb_capture_keeps_the_existing_noise_control_session");
        await UsbControl("010B010001000000");
        check(await wire.MicrophoneCommands.Reader.ReadAsync(limit.Token),
            "reopening_usb_capture_restarts_the_microphone_on_the_same_aap_session");
        // The capture is waiting for its first audio frame when the desktop quits.
        await desktop.WriteAsync("quit\n"u8.ToArray(), limit.Token);
        await combined.WaitAsync(limit.Token);
        check(!await wire.MicrophoneCommands.Reader.ReadAsync(limit.Token), "quitting_combined_controls_sends_the_h2_microphone_stop");
    }

    public static async Task RunAsync(string ffmpeg, string ffprobe, string sample)
    {
        const int expectedPackets = 16;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        byte[] metadata = await RunAsync(ffprobe,
            ["-v", "error", "-select_streams", "a:0", "-read_intervals", $"%+#{expectedPackets}", "-show_data",
             "-show_entries", "stream=profile,extradata,sample_rate:packet=pos,size", "-of", "json", sample], limit.Token);
        using var probe = JsonDocument.Parse(metadata);
        var stream = probe.RootElement.GetProperty("streams")[0];
        if (stream.GetProperty("profile").GetString() != "ELD" || stream.GetProperty("sample_rate").GetString() != "48000")
            throw new InvalidDataException("Expected a 48 kHz AAC-ELD sample");
        var hexdump = stream.GetProperty("extradata").GetString()!;
        byte[] config = Convert.FromHexString(string.Concat(hexdump.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2)[1].TrimStart().Split("  ", 2)[0].Replace(" ", ""))));
        var pcmBuffer = new PcmCaptureBuffer(250);
        var capture = new UsbAudioMicrophone(0x1234, 0x5678, pcmBuffer);
        UsbRequest control = new(1, 0x10002, false, 0, 0, 0, 0, -1, 0, [], [], []);
        await capture.TransferAsync(control with { Setup = Convert.FromHexString("0009010000000000") }, limit.Token);
        await capture.TransferAsync(control with { Setup = Convert.FromHexString("010B010001000000") }, limit.Token);
        int generation = capture.CaptureState.Generation;
        await using var decoder = await FfmpegAacEldDecoder.StartAsync(ffmpeg, config,
            pcm => capture.TryWriteCapturePcm(generation, pcm.Span), () => capture.ClearCapturePcm(generation), limit.Token);
        var wire = new CaptureProbeChannel();
        await using var aap = new Session(wire);
        await aap.StartAsync(true, TimeSpan.FromSeconds(2), limit.Token);
        using var stopCapture = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
        var allAccessUnits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int decoded = 0;
        var receiving = aap.CaptureMicrophoneAsync(async (frame, cancellation) =>
        {
            await decoder.WriteAsync(frame, cancellation);
            if (++decoded == expectedPackets) allAccessUnits.TrySetResult();
        }, TimeSpan.FromSeconds(5), stopCapture.Token);
        if (!wire.Started) throw new InvalidDataException("AAP microphone start was not sent");
        using var source = File.OpenRead(sample);
        var group = new List<byte[]>();
        int count = 0;
        foreach (var packet in probe.RootElement.GetProperty("packets").EnumerateArray())
        {
            int size = int.Parse(packet.GetProperty("size").GetString()!);
            long position = long.Parse(packet.GetProperty("pos").GetString()!);
            if (size is < 1 or > 255 || position < 0 || position > source.Length - size)
                throw new InvalidDataException("Invalid AAC sample bounds");
            source.Position = position;
            var payload = new byte[size];
            await source.ReadExactlyAsync(payload, limit.Token);
            group.Add(payload);
            count++;
            if (group.Count == 4)
            {
                wire.SendAudio(group);
                group.Clear();
            }
        }
        if (count != expectedPackets) throw new InvalidDataException("AAC sample is missing test packets");
        await allAccessUnits.Task.WaitAsync(limit.Token);
        await decoder.WaitForPcmAsync(limit.Token);
        try
        {
            await decoder.WaitForOutputLossAsync(TimeSpan.FromMilliseconds(150), limit.Token);
            throw new InvalidOperationException("Quiet decoder did not report output loss");
        }
        catch (TimeoutException) { Console.WriteLine("PASS decoder_detects_missing_pcm_after_initial_output"); }
        stopCapture.Cancel();
        try { await receiving; }
        catch (OperationCanceledException) when (stopCapture.IsCancellationRequested) { }
        if (!wire.Stopped) throw new InvalidDataException("AAP microphone stop was not sent");
        await decoder.CompleteAsync(limit.Token);
        try
        {
            await decoder.WaitForOutputLossAsync(TimeSpan.FromSeconds(10), limit.Token);
            throw new InvalidOperationException("Decoder EOF did not report output loss");
        }
        catch (IOException) { Console.WriteLine("PASS decoder_detects_eof_after_initial_output"); }
        string[] outputArgs = ["-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le", "-f", "s16le", "-flush_packets", "1", "pipe:1"];
        byte[] reference = await RunAsync(ffmpeg, ["-nostdin", "-v", "error", "-xerror", "-i", sample,
            "-frames:a", expectedPackets.ToString(System.Globalization.CultureInfo.InvariantCulture), .. outputArgs], limit.Token);
        if (reference.Length < count * 480 * 2 || reference.Length > 24_000 || !reference.Any(value => value != 0))
            throw new InvalidDataException("AAC sample does not fit the bounded PCM test");
        const int packetBytes = UsbAudioMicrophone.BytesPerFrame;
        int packets = (reference.Length + packetBytes - 1) / packetBytes;
        UsbIsoPacket[] layout = Enumerable.Range(0, packets).Select(i => new UsbIsoPacket(i * packetBytes, packetBytes)).ToArray();
        UsbRequest read = new(2, 0x10002, true, 1, 0, packets * packetBytes, 0, packets, 1, new byte[8], [], layout);
        var completion = await capture.TransferIsoInputAsync(read, limit.Token);
        byte[] reply = UsbIpWire.SubmitReply(read, completion);
        int remainder = reference.Length % packetBytes;
        int fullBytes = reference.Length - remainder;
        if (BinaryPrimitives.ReadInt32BigEndian(reply.AsSpan(24)) != fullBytes ||
            !reply.AsSpan(48, fullBytes).SequenceEqual(reference.AsSpan(0, fullBytes)) ||
            UsbIpWire.U32(reply, 36) != (remainder == 0 ? 0u : 1u) ||
            pcmBuffer.Accounting.BufferedBytes != remainder)
            throw new InvalidDataException($"USB capture data did not match the direct AAC-ELD decode: expected={reference.Length}, actual={completion.ActualLength}, packetErrors={UsbIpWire.U32(reply, 36)}, buffered={pcmBuffer.Accounting.BufferedBytes}");
        if (remainder != 0)
        {
            // The public sample has a final partial millisecond. Verify that
            // its samples survive intact until real data completes a USB frame.
            byte[] continuation = Enumerable.Repeat((byte)0x5a, packetBytes - remainder).ToArray();
            capture.TryWriteCapturePcm(generation, continuation);
            var tail = await capture.TransferIsoInputAsync(read with
            {
                Length = packetBytes, Packets = 1, IsoPackets = [new(0, packetBytes)]
            }, limit.Token);
            if (tail.ActualLength != packetBytes ||
                !tail.Input.AsSpan(0, remainder).SequenceEqual(reference.AsSpan(fullBytes)) ||
                !tail.Input.AsSpan(remainder).SequenceEqual(continuation) ||
                tail.IsoPackets!.Single().Status != 0)
                throw new InvalidDataException("The buffered decoder tail did not survive the next complete USB frame");
            Console.WriteLine($"PASS decoder_tail_completes_next_usb_frame retainedBytes={remainder}");
        }
        pcmBuffer.Write([1, 2]);
        await decoder.DisposeAsync();
        if (await pcmBuffer.ReadAsync(new byte[2], limit.Token) != 0)
            throw new InvalidDataException("Decoder disposal retained PCM");
        Console.WriteLine($"AAC_ELD_USB_PASS packets={count} pcmSamples={reference.Length / 2} sampleRate=48000 channels=1");
    }

    sealed class CaptureProbeChannel : IChannel
    {
        readonly Channel<byte[]> incoming = Channel.CreateUnbounded<byte[]>();
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public TaskCompletionSource NoiseWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<bool> MicrophoneCommands { get; } = Channel.CreateUnbounded<bool>();
        public Task WriteAsync(byte[] packet, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (packet.AsSpan().SequenceEqual(AapMicrophoneProtocol.Start))
            {
                Started = true;
                MicrophoneCommands.Writer.TryWrite(true);
            }
            if (packet.AsSpan().SequenceEqual(AapMicrophoneProtocol.Stop))
            {
                Stopped = true;
                MicrophoneCommands.Writer.TryWrite(false);
            }
            if (packet.AsSpan().SequenceEqual(Protocol.SetNoise(NoiseMode.Transparency))) NoiseWrite.TrySetResult();
            return Task.CompletedTask;
        }
        public void SendAudio(IEnumerable<byte[]> frames)
        {
            using var packet = new MemoryStream();
            packet.Write(Convert.FromHexString("0400040058000100"));
            packet.Write(new byte[14]);
            foreach (byte[] frame in frames)
            {
                packet.Write([0, 0, 0, 0, (byte)frame.Length]);
                packet.Write(frame);
            }
            SendReport(packet.ToArray());
        }
        public void SendReport(byte[] packet)
        {
            if (!incoming.Writer.TryWrite(packet)) throw new InvalidOperationException("The fixture channel ended");
        }
        public async Task<byte[]> ReadAsync(CancellationToken cancellation) => await incoming.Reader.ReadAsync(cancellation);
        public ValueTask DisposeAsync() { incoming.Writer.TryComplete(); return ValueTask.CompletedTask; }
    }

    static async Task<byte[]> RunAsync(string executable, string[] args, CancellationToken cancellation)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        Task stdout = process.StandardOutput.BaseStream.CopyToAsync(output, cancellation);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
        try
        {
            process.StandardInput.Close();
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellation));
            if (process.ExitCode != 0)
                throw new InvalidDataException("The local AAC-ELD validation tool rejected its input");
            return output.ToArray();
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }
}
