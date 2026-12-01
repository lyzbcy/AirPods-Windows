namespace AirPodsBuddy.Transport;

// For ISO input, Input holds concatenated packet payloads without transfer-buffer gaps.
public sealed record UsbCompletion(int Status, byte[] Input, int ActualLength,
    IReadOnlyList<UsbIsoResult>? IsoPackets = null, int? StartFrame = null);
public interface IUsbTransferDevice
{
    Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation);
}

public interface IUsbIsoInputDevice : IUsbTransferDevice
{
    Task<UsbCompletion> TransferIsoInputAsync(UsbRequest request, CancellationToken cancellation);

    // Reserve state at wire submission, before the endpoint semaphore can
    // delay execution. Stateless devices can keep the default behavior.
    Func<CancellationToken, Task<UsbCompletion>> ReserveIsoInput(UsbRequest request) =>
        cancellation => TransferIsoInputAsync(request, cancellation);
}

// Runs after USB/IP import has selected a particular device. The caller owns
// the imported stream and device, and closes both when this session ends.
public sealed class UsbIpTransferSession
{
    readonly IUsbTransferDevice device;
    readonly uint deviceId;
    readonly SemaphoreSlim writes = new(1, 1);
    readonly object gate = new();
    readonly Dictionary<uint, CancellationTokenSource> pending = [];
    readonly SemaphoreSlim[] endpoints = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    readonly TimeSpan transferTimeout;
    readonly Action<int>? onIsoInputSent;
    bool used;

    public UsbIpTransferSession(IUsbTransferDevice device, uint deviceId, TimeSpan? transferTimeout = null,
        Action<int>? onIsoInputSent = null)
    {
        this.device = device;
        this.deviceId = deviceId;
        this.transferTimeout = transferTimeout ?? TimeSpan.FromSeconds(20);
        this.onIsoInputSent = onIsoInputSent;
        if (this.transferTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(transferTimeout));
    }

    public async Task RunAsync(Stream stream, CancellationToken cancellation)
    {
        lock (gate)
        {
            if (used) throw new InvalidOperationException("A session cannot be reused");
            used = true;
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var tasks = new List<Task>();
        try
        {
            while (await UsbIpWire.ReadAsync(stream, deviceId, lifetime.Token) is { } message)
            {
                tasks.RemoveAll(task => task.IsCompletedSuccessfully);
                if (message is UsbUnlink unlink)
                {
                    await UnlinkAsync(stream, unlink, lifetime.Token);
                    continue;
                }
                var request = (UsbRequest)message;
                var token = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                token.CancelAfter(transferTimeout);
                lock (gate)
                {
                    if (pending.Count >= 128 || pending.ContainsKey(request.Sequence))
                    {
                        token.Dispose();
                        throw new InvalidDataException("Duplicate sequence or too many pending transfers");
                    }
                    pending.Add(request.Sequence, token);
                }
                tasks.Add(ExecuteAsync(stream, request, token, lifetime));
            }
        }
        finally
        {
            lifetime.Cancel();
            // IUsbTransferDevice must honour cancellation before it returns.
            // Do not release device ownership while USB operations are still live.
            await Task.WhenAll(tasks);
        }
    }

    async Task ExecuteAsync(Stream stream, UsbRequest request, CancellationTokenSource token,
        CancellationTokenSource lifetime)
    {
        var endpoint = endpoints[request.Endpoint == 0 ? 0 : request.Endpoint + (request.Input ? 16 : 0)];
        UsbCompletion completion;
        try
        {
            // ExecuteAsync runs synchronously through this reservation when
            // called by the wire reader; later control requests cannot replace
            // the capture generation of an already submitted ISO request.
            var reservedIso = request.Packets > 0 && device is IUsbIsoInputDevice iso
                ? iso.ReserveIsoInput(request) : null;
            await endpoint.WaitAsync(token.Token);
            try
            {
                if (request.Packets <= 0)
                    completion = await device.TransferAsync(request, token.Token);
                else if (reservedIso is not null)
                    completion = await reservedIso(token.Token);
                else
                    completion = new(-95, [], 0);
            }
            finally { endpoint.Release(); }
        }
        catch (OperationCanceledException) { completion = new(-110, [], 0); }
        catch (Exception) { completion = new(-5, [], 0); }
        try
        {
            if (device is HciUsbBridge { Faulted: true }) lifetime.Cancel();
            await writes.WaitAsync(lifetime.Token);
            try
            {
                bool stillPending;
                lock (gate) { stillPending = RemoveOwned(request.Sequence, token); }
                if (stillPending)
                {
                    byte[] reply = UsbIpWire.SubmitReply(request, completion);
                    await stream.WriteAsync(reply, lifetime.Token);
                    if (request.Input && request.Packets > 0 && completion.Status == 0 && completion.ActualLength > 0)
                        onIsoInputSent?.Invoke(completion.ActualLength);
                }
            }
            finally { writes.Release(); }
        }
        catch (Exception)
        {
            // A failed frame cannot be followed by another frame on this stream.
            lifetime.Cancel();
        }
        finally
        {
            lock (gate) { RemoveOwned(request.Sequence, token); }
            token.Dispose();
        }
    }

    async Task UnlinkAsync(Stream stream, UsbUnlink request, CancellationToken cancellation)
    {
        await writes.WaitAsync(cancellation);
        try
        {
            bool cancelled;
            CancellationTokenSource? token;
            lock (gate)
            {
                cancelled = pending.Remove(request.TargetSequence, out token);
            }
            if (cancelled) token!.Cancel();
            await stream.WriteAsync(UsbIpWire.UnlinkReply(request.Sequence, cancelled), cancellation);
        }
        finally { writes.Release(); }
    }

    bool RemoveOwned(uint sequence, CancellationTokenSource token)
    {
        if (!pending.TryGetValue(sequence, out var current) || !ReferenceEquals(current, token)) return false;
        return pending.Remove(sequence);
    }
}
