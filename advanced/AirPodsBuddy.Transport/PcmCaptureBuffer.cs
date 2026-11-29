namespace AirPodsBuddy.Transport;

// A bounded in-memory handoff from the PCM producer to the USB capture
// endpoint. Overflow retains the most recent complete PCM16 samples.
public readonly record struct PcmCaptureAccounting(long WrittenBytes, long ReadBytes, long OverflowBytes, long ClearedBytes, long IncompleteReads, int BufferedBytes);

public sealed class PcmCaptureBuffer
{
    readonly object gate = new();
    readonly byte[] queue;
    int head;
    int used;
    long written, read, overflowed, cleared, incomplete;

    public PcmCaptureAccounting Accounting
    {
        get { lock (gate) return new(written, read, overflowed, cleared, incomplete, used); }
    }

    public PcmCaptureBuffer(int capacityMs = 100)
    {
        if (capacityMs is < 1 or > 250) throw new ArgumentOutOfRangeException(nameof(capacityMs));
        queue = new byte[capacityMs * UsbAudioMicrophone.BytesPerFrame];
    }

    public void Write(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length % 2 != 0) throw new ArgumentException("PCM must contain whole 16-bit samples", nameof(pcm));
        int supplied = pcm.Length;
        if (pcm.Length > queue.Length)
            pcm = pcm[^queue.Length..];
        lock (gate)
        {
            int overflow = Math.Max(0, used + pcm.Length - queue.Length);
            written += supplied;
            overflowed += (long)supplied - pcm.Length + overflow;
            head = (head + overflow) % queue.Length;
            used -= overflow;
            int tail = (head + used) % queue.Length;
            int first = Math.Min(queue.Length - tail, pcm.Length);
            pcm[..first].CopyTo(queue.AsSpan(tail));
            pcm[first..].CopyTo(queue);
            used += pcm.Length;
        }
    }

    public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellation) =>
        ReadCore(destination, cancellation, false);

    // A successful USB audio packet must contain a complete nominal frame.
    // Preserve a fragmented producer write until the next scheduling interval.
    public ValueTask<int> ReadCompleteAsync(Memory<byte> destination, CancellationToken cancellation) =>
        ReadCore(destination, cancellation, true);

    ValueTask<int> ReadCore(Memory<byte> destination, CancellationToken cancellation, bool completeOnly)
    {
        cancellation.ThrowIfCancellationRequested();
        if (destination.Length % 2 != 0)
            throw new ArgumentException("PCM destination must fit whole 16-bit samples", nameof(destination));
        lock (gate)
        {
            if (completeOnly && used < destination.Length) { incomplete++; return ValueTask.FromResult(0); }
            int count = Math.Min(destination.Length, used);
            int first = Math.Min(queue.Length - head, count);
            queue.AsSpan(head, first).CopyTo(destination.Span);
            queue.AsSpan(0, count - first).CopyTo(destination.Span[first..]);
            queue.AsSpan(head, first).Clear();
            queue.AsSpan(0, count - first).Clear();
            head = (head + count) % queue.Length;
            used -= count;
            read += count;
            return ValueTask.FromResult(count);
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            cleared += used;
            Array.Clear(queue);
            head = used = 0;
        }
    }
}
