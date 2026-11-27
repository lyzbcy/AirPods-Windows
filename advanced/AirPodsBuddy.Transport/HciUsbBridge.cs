using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public sealed record HciUsbEndpoints(byte AclOut, byte AclIn, byte EventIn);

// USB transfer backend for a single import. The owner starts it from an empty
// controller and supplies the measured capacity for the shared ACL buffer pool.
// The owner also retires the import if a physical write has an unknown outcome.
public sealed class HciUsbBridge : IUsbTransferDevice
{
    readonly IUsbTransferDevice physical;
    readonly HciUsbEndpoints endpoints;
    readonly HciTargetLink target;
    readonly HciAclCredits credits;
    readonly HciAclRouter router;
    readonly SemaphoreSlim writer = new(1, 1);
    readonly object gate = new();
    readonly Queue<byte[]> windowsReads = [];
    TaskCompletionSource progress = Signal();
    bool faulted;

    public HciUsbBridge(IUsbTransferDevice physical, HciUsbEndpoints endpoints, HciTargetLink target,
        HciAclRouter router, HciAclCredits credits)
    {
        if (endpoints.AclOut is 0 or > 15 || endpoints.AclIn is 0 or > 15 ||
            endpoints.EventIn is 0 or > 15 || endpoints.EventIn == endpoints.AclIn)
            throw new ArgumentException("Expected distinct, nonzero HCI endpoint numbers");
        this.physical = physical;
        this.endpoints = endpoints;
        this.target = target;
        this.router = router;
        this.credits = credits;
    }

    public bool Faulted { get { lock (gate) return faulted; } }

    public async Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation)
    {
        lock (gate) DemandActive();
        if (request.Input && request.Endpoint == endpoints.EventIn)
            return await ReadEventAsync(request, cancellation);
        if (request.Input && request.Endpoint == endpoints.AclIn)
            return await ReadAclAsync(request, cancellation);
        if (!request.Input && request.Endpoint == endpoints.AclOut)
        {
            try
            {
                await writer.WaitAsync(cancellation);
                try
                {
                    RoutedAcl routed;
                    lock (gate)
                    {
                        DemandActive();
                        routed = router.Route(request.Payload, windowsToController: true);
                    }
                    await SendPacketsAsync(request, routed.Forward, AclSender.Windows, null, cancellation);
                }
                finally { writer.Release(); }
                return new UsbCompletion(0, [], request.Length);
            }
            catch { Fault(); throw; }
        }
        return await physical.TransferAsync(request, cancellation);
    }

    public async Task SendControlAsync(HciTargetLink.Lease lease, IReadOnlyList<byte[]> packets,
        CancellationToken cancellation)
    {
        await writer.WaitAsync(cancellation);
        try
        {
            var request = new UsbRequest(0, 0, false, endpoints.AclOut, 0, 0, 0, -1, 0, new byte[8], [], []);
            await SendPacketsAsync(request, packets, AclSender.Control, lease, cancellation);
        }
        catch { Fault(); throw; }
        finally { writer.Release(); }
    }

    async Task<UsbCompletion> ReadEventAsync(UsbRequest request, CancellationToken cancellation)
    {
        while (true)
        {
            var result = await physical.TransferAsync(request, cancellation);
            if (result.Status != 0 || result.ActualLength == 0) return result;
            try
            {
                byte[]? forwarded;
                lock (gate)
                {
                    DemandActive();
                    forwarded = FilterEvent(result.Input.AsSpan(0, result.ActualLength));
                    Pulse();
                }
                if (forwarded is not null) return new UsbCompletion(0, forwarded, forwarded.Length);
            }
            catch { Fault(); throw; }
        }
    }

    byte[]? FilterEvent(ReadOnlySpan<byte> bytes)
    {
        target.Observe(bytes);
        if (bytes.Length == 6 && bytes[0] == 0x05 && bytes[1] == 4 && bytes[2] == 0)
            credits.Disconnect(BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]));
        return credits.FilterControllerEvent(bytes);
    }

    async Task<UsbCompletion> ReadAclAsync(UsbRequest request, CancellationToken cancellation)
    {
        while (true)
        {
            lock (gate)
            {
                DemandActive();
                if (windowsReads.TryDequeue(out byte[]? ready))
                {
                    if (ready.Length <= request.Length) return new UsbCompletion(0, ready, ready.Length);
                    Fault();
                    throw new IOException("Windows ACL read is smaller than the forwarded packet");
                }
            }
            var result = await physical.TransferAsync(request, cancellation);
            if (result.Status != 0 || result.ActualLength == 0) return result;
            try
            {
                RoutedAcl routed;
                HciTargetLink.Lease? lease;
                lock (gate)
                {
                    DemandActive();
                    lease = target.Current;
                    routed = router.Route(result.Input.AsSpan(0, result.ActualLength), windowsToController: false);
                    foreach (byte[] packet in routed.Forward) windowsReads.Enqueue(packet);
                }
                if (routed.ToController.Count != 0 && lease is { } selected)
                    await SendControlAsync(selected, routed.ToController, cancellation);
            }
            catch { Fault(); throw; }
        }
    }

    async Task SendPacketsAsync(UsbRequest template, IReadOnlyList<byte[]> packets, AclSender sender,
        HciTargetLink.Lease? lease, CancellationToken cancellation)
    {
        foreach (byte[] packet in packets)
        {
            ushort handle = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(packet) & 0x0fff);
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                Task changed;
                lock (gate)
                {
                    DemandActive();
                    if (lease is { } selected && (target.Current != selected || selected.Handle != handle))
                        throw new IOException("Control write lost its selected connection");
                    if (credits.TryReserve(handle, sender)) break;
                    changed = progress.Task;
                }
                await changed.WaitAsync(cancellation);
            }
            var result = await physical.TransferAsync(template with { Length = packet.Length, Payload = packet }, cancellation);
            if (result.Status != 0 || result.ActualLength != packet.Length)
                throw new IOException("Physical ACL write did not complete");
        }
    }

    void DemandActive()
    {
        if (faulted) throw new IOException("Bluetooth USB import requires teardown");
    }

    void Fault()
    {
        lock (gate)
        {
            faulted = true;
            target.Invalidate();
            router.End();
            Pulse();
        }
    }

    void Pulse()
    {
        var previous = progress;
        progress = Signal();
        previous.TrySetResult();
    }

    static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
