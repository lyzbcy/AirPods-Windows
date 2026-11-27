using System.Diagnostics;
using System.Buffers.Binary;
using System.Text.Json;
using AirPodsBuddy.Transport;

// Optional offline test of the decoder already installed on the test machine.
// The sample is external. PCM stays in memory and is never played or recorded.
static class AacEldProbe
{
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
        await using var decoder = await FfmpegAacEldDecoder.StartAsync(ffmpeg, config, pcmBuffer, limit.Token);
        using var source = File.OpenRead(sample);
        int count = 0;
        foreach (var packet in probe.RootElement.GetProperty("packets").EnumerateArray())
        {
            int size = int.Parse(packet.GetProperty("size").GetString()!);
            long position = long.Parse(packet.GetProperty("pos").GetString()!);
            if (size is < 1 or > 4096 || position < 0 || position > source.Length - size)
                throw new InvalidDataException("Invalid AAC sample bounds");
            source.Position = position;
            var payload = new byte[size];
            await source.ReadExactlyAsync(payload, limit.Token);
            await decoder.WriteAsync(payload, limit.Token);
            count++;
        }
        if (count != expectedPackets) throw new InvalidDataException("AAC sample is missing test packets");
        await decoder.WaitForPcmAsync(limit.Token);
        await decoder.CompleteAsync(limit.Token);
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
        if (BinaryPrimitives.ReadInt32BigEndian(reply.AsSpan(24)) != reference.Length ||
            !reply.AsSpan(48, reference.Length).SequenceEqual(reference) || UsbIpWire.U32(reply, 36) != 0)
            throw new InvalidDataException("USB capture data did not match the direct AAC-ELD decode");
        pcmBuffer.Write([1, 2]);
        await decoder.DisposeAsync();
        if (await pcmBuffer.ReadAsync(new byte[2], limit.Token) != 0)
            throw new InvalidDataException("Decoder disposal retained PCM");
        Console.WriteLine($"AAC_ELD_USB_PASS packets={count} pcmSamples={reference.Length / 2} sampleRate=48000 channels=1");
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
