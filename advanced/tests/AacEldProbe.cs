using System.Diagnostics;
using System.Text.Json;
using AirPodsBuddy.Transport;

// Optional offline test of the decoder already installed on the test machine.
// The sample is external. PCM stays in memory and is never played or recorded.
static class AacEldProbe
{
    public static async Task RunAsync(string ffmpeg, string ffprobe, string sample)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        byte[] metadata = await RunAsync(ffprobe,
            ["-v", "error", "-select_streams", "a:0", "-read_intervals", "%+#32", "-show_data",
             "-show_entries", "stream=profile,extradata,sample_rate:packet=pos,size", "-of", "json", sample], [], limit.Token);
        using var probe = JsonDocument.Parse(metadata);
        var stream = probe.RootElement.GetProperty("streams")[0];
        if (stream.GetProperty("profile").GetString() != "ELD" || stream.GetProperty("sample_rate").GetString() != "48000")
            throw new InvalidDataException("Expected a 48 kHz AAC-ELD sample");
        var hexdump = stream.GetProperty("extradata").GetString()!;
        byte[] config = Convert.FromHexString(string.Concat(hexdump.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(':', 2)[1].TrimStart().Split("  ", 2)[0].Replace(" ", ""))));
        var mux = new AacEldMatroska(config);
        using var framed = new MemoryStream();
        framed.Write(mux.Header());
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
            framed.Write(mux.Wrap(payload));
            count++;
        }
        if (count != 32) throw new InvalidDataException("AAC sample is missing test packets");
        string[] outputArgs = ["-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le", "-f", "s16le", "-flush_packets", "1", "pipe:1"];
        byte[] pcm = await RunAsync(ffmpeg, ["-nostdin", "-v", "error", "-xerror", "-probesize", "32",
            "-analyzeduration", "0", "-f", "matroska", "-i", "pipe:0", .. outputArgs], framed.ToArray(), limit.Token,
            requireOutputBeforeEof: true);
        byte[] reference = await RunAsync(ffmpeg, ["-nostdin", "-v", "error", "-xerror", "-i", sample,
            "-frames:a", "32", .. outputArgs], [], limit.Token);
        if (pcm.Length < count * 480 * 2 || pcm.Length % 2 != 0 || !pcm.Any(value => value != 0) ||
            !pcm.AsSpan().SequenceEqual(reference))
            throw new InvalidDataException("Streamed AAC-ELD PCM did not match the reference decode");
        Console.WriteLine($"AAC_ELD_PASS packets={count} pcmSamples={pcm.Length / 2} sampleRate=48000 channels=1");
    }

    static async Task<byte[]> RunAsync(string executable, string[] args, byte[] input, CancellationToken cancellation,
        bool requireOutputBeforeEof = false)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        using var output = new MemoryStream();
        var firstOutput = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task ReadOutput()
        {
            var source = process.StandardOutput.BaseStream;
            byte[] buffer = new byte[4096];
            int count;
            while ((count = await source.ReadAsync(buffer, cancellation)) > 0)
            {
                firstOutput.TrySetResult();
                output.Write(buffer, 0, count);
            }
        }
        Task stdout = ReadOutput();
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, cancellation);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(input, cancellation);
            if (requireOutputBeforeEof)
            {
                Task first = await Task.WhenAny(firstOutput.Task, stdout).WaitAsync(cancellation);
                if (first != firstOutput.Task)
                    throw new InvalidDataException("Decoder closed before streaming PCM");
            }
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
