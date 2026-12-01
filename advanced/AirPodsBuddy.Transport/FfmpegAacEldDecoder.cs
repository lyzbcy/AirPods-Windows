using System.Diagnostics;

namespace AirPodsBuddy.Transport;

// Owns one external decoder and sends its PCM to the caller's capture sink.
// The caller is responsible for selecting a trusted local FFmpeg build.
public sealed class FfmpegAacEldDecoder : IAsyncDisposable
{
    readonly Process process;
    readonly AacEldMatroska framing;
    readonly Func<ReadOnlyMemory<byte>, bool> output;
    readonly Action clearOutput;
    readonly SemaphoreSlim input = new(1, 1);
    readonly CancellationTokenSource stopped = new();
    readonly TaskCompletionSource firstPcm = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Task pcmReader;
    readonly Task errors;
    bool inputClosed;
    int stopping;
    int disposed;
    long lastPcmTimestamp;

    FfmpegAacEldDecoder(Process process, AacEldMatroska framing, Func<ReadOnlyMemory<byte>, bool> output,
        Action clearOutput)
    {
        this.process = process;
        this.framing = framing;
        this.output = output;
        this.clearOutput = clearOutput;
        pcmReader = ReadPcmAsync(stopped.Token);
        errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, stopped.Token);
    }

    public static async Task<FfmpegAacEldDecoder> StartAsync(string executable, ReadOnlyMemory<byte> configuration,
        Func<ReadOnlyMemory<byte>, bool> output, Action clearOutput, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(clearOutput);
        if (!Path.IsPathFullyQualified(executable) || executable.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("A local absolute decoder path is required", nameof(executable));
        var framing = new AacEldMatroska(configuration.Span);
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        string[] arguments = ["-nostdin", "-v", "error", "-xerror", "-protocol_whitelist", "pipe",
            "-probesize", "32", "-analyzeduration", "0", "-f", "matroska", "-i", "pipe:0",
            "-map", "0:a:0", "-ac", "1", "-ar", "48000", "-c:a", "pcm_s16le",
            "-f", "s16le", "-flush_packets", "1", "pipe:1"];
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        var process = Process.Start(start) ?? throw new IOException("Could not start the AAC-ELD decoder");
        var decoder = new FfmpegAacEldDecoder(process, framing, output, clearOutput);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(framing.Header(), cancellation);
            return decoder;
        }
        catch
        {
            await decoder.DisposeAsync();
            throw;
        }
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> accessUnit, CancellationToken cancellation)
    {
        using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellation, stopped.Token);
        await input.WaitAsync(active.Token);
        try
        {
            if (inputClosed) throw new InvalidOperationException("Decoder input is closed");
            active.Token.ThrowIfCancellationRequested();
            byte[] cluster = framing.Wrap(accessUnit.Span);
            try { await process.StandardInput.BaseStream.WriteAsync(cluster, active.Token); }
            catch
            {
                // A partial container write makes every following frame ambiguous.
                Stop();
                throw;
            }
        }
        finally { input.Release(); }
    }

    public async Task WaitForPcmAsync(CancellationToken cancellation)
    {
        await Task.WhenAny(firstPcm.Task, pcmReader).WaitAsync(cancellation);
        if (!firstPcm.Task.IsCompletedSuccessfully)
        {
            await pcmReader;
            throw new IOException("Decoder closed before emitting PCM");
        }
    }

    // After initial PCM, watch accepted output and unexpected EOF, even if
    // the input side is still receiving compressed packets.
    public async Task WaitForOutputLossAsync(TimeSpan maximumGap, CancellationToken cancellation)
    {
        if (maximumGap <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maximumGap));
        await WaitForPcmAsync(cancellation);
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var remaining = maximumGap - Stopwatch.GetElapsedTime(Interlocked.Read(ref lastPcmTimestamp));
            if (remaining <= TimeSpan.Zero)
                throw new TimeoutException("Decoder no longer produces accepted PCM");
            try { await pcmReader.WaitAsync(remaining, cancellation); }
            catch (TimeoutException) when (!pcmReader.IsCompleted) { continue; } // Recheck if output arrived during the wait.
            throw new IOException("Decoder ended while capture was active");
        }
    }

    public async Task CompleteAsync(CancellationToken cancellation)
    {
        await input.WaitAsync(cancellation);
        try
        {
            if (!inputClosed)
            {
                inputClosed = true;
                process.StandardInput.Close();
            }
        }
        finally { input.Release(); }
        await Task.WhenAll(pcmReader, errors, process.WaitForExitAsync(cancellation)).WaitAsync(cancellation);
        if (process.ExitCode != 0) throw new IOException("AAC-ELD decoding failed");
    }

    async Task ReadPcmAsync(CancellationToken cancellation)
    {
        var source = process.StandardOutput.BaseStream;
        var bytes = new byte[4096];
        int carry = 0;
        while (true)
        {
            int count = await source.ReadAsync(bytes.AsMemory(carry), cancellation);
            if (count == 0)
            {
                if (carry != 0) throw new InvalidDataException("Decoder ended with an incomplete PCM sample");
                return;
            }
            int total = count + carry;
            int complete = total & ~1;
            if (complete > 0 && output(bytes.AsMemory(0, complete)))
            {
                Interlocked.Exchange(ref lastPcmTimestamp, Stopwatch.GetTimestamp());
                firstPcm.TrySetResult();
            }
            carry = total - complete;
            if (carry != 0) bytes[0] = bytes[complete];
        }
    }

    void Stop()
    {
        if (Interlocked.Exchange(ref stopping, 1) != 0) return;
        stopped.Cancel();
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Stop();
        try { await Task.WhenAll(pcmReader, errors, process.WaitForExitAsync()); }
        catch (Exception problem) when (problem is OperationCanceledException or IOException) { }
        finally
        {
            process.Dispose();
            stopped.Dispose();
            clearOutput();
        }
    }
}
