using System.Threading.Channels;
using AirPodsBuddy.Beta;

namespace AirPodsBuddy.Transport;

// Connects the existing AAP session to the selected L2CAP channel. The radio
// owner submits ACL batches in order and validates the lease at dispatch.
public sealed class AapControlChannel : IChannel
{
    readonly L2capBasicChannel channel;
    readonly HciTargetLink.Lease lease;
    readonly int aclCapacity;
    readonly Func<HciTargetLink.Lease, IReadOnlyList<byte[]>, CancellationToken, Task> send;
    readonly Func<ValueTask> close;
    readonly Channel<byte[]> reports = Channel.CreateBounded<byte[]>(32);
    int ended;
    int closed;

    internal bool IsFor(L2capBasicChannel channel) => ReferenceEquals(this.channel, channel);

    public AapControlChannel(L2capBasicChannel channel, int aclCapacity,
        Func<HciTargetLink.Lease, IReadOnlyList<byte[]>, CancellationToken, Task> send, Func<ValueTask> close)
    {
        if (channel.State != L2capChannelState.Open)
            throw new InvalidOperationException("AAP requires a configured L2CAP channel");
        this.channel = channel;
        lease = channel.Link;
        this.aclCapacity = aclCapacity;
        this.send = send;
        this.close = close;
    }

    // Returns true only for frames owned by this channel. Windows traffic
    // should continue through its normal path.
    public bool TryReceive(L2capFrame frame)
    {
        if (!channel.Owns(frame)) return false;
        if (Volatile.Read(ref ended) != 0) return true;
        if (!channel.Accepts(frame) || frame.Payload.Length == 0 || !reports.Writer.TryWrite(frame.Payload.ToArray()))
            End(new IOException("AAP receive queue cannot accept the report"));
        return true;
    }

    // The radio owner calls this when the link or channel terminates, including
    // when Windows detaches and no more packets will arrive to wake the reader.
    public void End(Exception? error = null)
    {
        Interlocked.Exchange(ref ended, 1);
        reports.Writer.TryComplete(error);
    }

    public Task WriteAsync(byte[] packet, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref closed) != 0, this);
        if (Volatile.Read(ref ended) != 0) throw new IOException("AAP channel ended");
        return send(lease, channel.EncodeData(packet, aclCapacity), token);
    }

    public async Task<byte[]> ReadAsync(CancellationToken token)
    {
        try
        {
            var packet = await reports.Reader.ReadAsync(token);
            return Volatile.Read(ref ended) == 0 && channel.State == L2capChannelState.Open ? packet : [];
        }
        catch (ChannelClosedException e) when (e.InnerException is null) { return []; }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return ValueTask.CompletedTask;
        End();
        return close();
    }
}
