using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public sealed record HciUsbEndpoints(byte AclOut, byte AclIn, byte EventIn);

// USB transfer backend for one fresh import. It learns classic buffer capacity
// from Windows' initialization. Construct the physical USB backend without a
// second link observer so each HCI event is observed exactly once.
public sealed class HciUsbBridge : IUsbTransferDevice, IDisposable
{
    readonly IUsbTransferDevice physical;
    readonly HciUsbEndpoints endpoints;
    readonly HciTargetLink target;
    readonly HciAclFraming passiveWindows;
    readonly HciAclFraming passivePeer;
    readonly HashSet<ushort> windowsCids = [];
    readonly Dictionary<byte, byte> outstandingWindows = [];
    HciTargetLink.Lease? observedWindowsLink;
    HciAclCredits? credits;
    HciAclRouter? router;
    ushort aclPacketLength;
    bool untrackedWrites;
    readonly SemaphoreSlim writer = new(1, 1);
    readonly object gate = new();
    readonly Queue<byte[]> windowsReads = [];
    TaskCompletionSource progress = Signal();
    bool faulted;
    int disposed;
    bool sendingControlReply;

    public HciUsbBridge(IUsbTransferDevice physical, HciUsbEndpoints endpoints, HciTargetLink target,
        HciAclRouter router, HciAclCredits credits)
        : this(physical, endpoints, target)
    {
        this.router = router;
        this.credits = credits;
    }

    public HciUsbBridge(IUsbTransferDevice physical, HciUsbEndpoints endpoints, HciTargetLink target)
    {
        if (endpoints.AclOut is 0 or > 15 || endpoints.AclIn is 0 or > 15 ||
            endpoints.EventIn is 0 or > 15 || endpoints.EventIn == endpoints.AclIn)
            throw new ArgumentException("Expected distinct, nonzero HCI endpoint numbers");
        this.physical = physical;
        this.endpoints = endpoints;
        this.target = target;
        passiveWindows = new HciAclFraming(target, includeUnencrypted: true);
        passivePeer = new HciAclFraming(target, includeUnencrypted: true);
    }

    public bool Faulted { get { lock (gate) return faulted; } }

    public Task<HciTargetLink.MicrophoneConflict> WaitForMicrophoneConflictAsync(CancellationToken cancellation) =>
        target.WaitForMicrophoneConflictAsync(cancellation);

    public async Task WaitForControlReadyAsync(CancellationToken cancellation)
    {
        while (true)
        {
            Task changed;
            lock (gate)
            {
                DemandActive();
                if (untrackedWrites)
                    throw new IOException("The controller sent ACL data before buffer capacity could be observed");
                if (credits is not null && aclPacketLength != 0 && target.Current is not null)
                    return;
                changed = progress.Task;
            }
            await changed.WaitAsync(cancellation);
        }
    }

    public async Task<AirPodsBuddy.Beta.Session> OpenAapAsync(ushort psm, ushort localChannel,
        byte connectId, byte configureId, byte disconnectId, TimeSpan timeout, CancellationToken cancellation,
        bool enableH2 = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(timeout);
        var channel = await BeginControlAsync(psm, localChannel, connectId, configureId, disconnectId, deadline.Token);
        AirPodsBuddy.Beta.Session? session = null;
        try
        {
            while (session is null)
            {
                Task changed;
                lock (gate)
                {
                    DemandActive();
                    if (channel.State is L2capChannelState.Closing or L2capChannelState.Closed)
                        throw new IOException("The peer closed or rejected the control channel");
                    if (channel.State == L2capChannelState.Open && !sendingControlReply)
                    {
                        var application = new AapControlChannel(channel, aclPacketLength, SendControlAsync,
                            () => CloseControlAsync(channel));
                        router!.AttachApplication(application);
                        session = new AirPodsBuddy.Beta.Session(application);
                    }
                    changed = progress.Task;
                }
                if (session is null) await changed.WaitAsync(deadline.Token);
            }
            await session.StartAsync(enableH2, timeout, deadline.Token);
            return session;
        }
        catch
        {
            if (session is not null) await session.DisposeAsync();
            else await CloseControlAsync(channel);
            throw;
        }
    }

    async ValueTask CloseControlAsync(L2capBasicChannel channel)
    {
        IReadOnlyList<byte[]> packets;
        lock (gate)
        {
            if (faulted || channel.State is L2capChannelState.Closing or L2capChannelState.Closed) return;
            byte[]? request = channel.Close();
            if (request is null)
            {
                // A late connection success could otherwise leave an orphaned CID.
                Fault();
                return;
            }
            packets = HciAclFraming.Encode(channel.Link, L2capSignaling.Channel, request, aclPacketLength);
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await SendControlAsync(channel.Link, packets, deadline.Token); }
        catch (IOException) when (Faulted) { }
        catch (OperationCanceledException) { Fault(); }
    }

    // Zero selects an unused CID or, if all three IDs are zero, unused identifiers.
    public async Task<L2capBasicChannel> BeginControlAsync(ushort psm, ushort localChannel,
        byte connectId, byte configureId, byte disconnectId, CancellationToken cancellation)
    {
        HciTargetLink.Lease lease;
        HciTargetLink.Lease? activationLink = null;
        L2capBasicChannel channel;
        IReadOnlyList<byte[]> request;
        while (true)
        {
            Task changed;
            lock (gate)
            {
                cancellation.ThrowIfCancellationRequested();
                DemandActive();
                if (router is not null || credits is null || aclPacketLength == 0 ||
                    untrackedWrites || target.Current is not { } observed)
                    throw new InvalidOperationException("Control needs a measured buffer pool and an encrypted target link");
                activationLink ??= observed;
                if (activationLink != observed)
                    throw new IOException("Selected Bluetooth connection changed before control activation");
                ObserveWindowsLink();
                // A PDU already forwarded in part must finish in pass-through mode.
                if (!passiveWindows.HasPendingFrame && !passivePeer.HasPendingFrame)
                {
                    lease = observed;
                    ushort selectedCid = localChannel == 0 ? SelectFreeChannel() : localChannel;
                    if (windowsCids.Contains(selectedCid))
                        throw new InvalidOperationException("The requested L2CAP channel is already used by Windows");
                    if (connectId == 0 && configureId == 0 && disconnectId == 0)
                    {
                        var ids = Enumerable.Range(1, byte.MaxValue).Reverse().Select(id => (byte)id)
                            .Where(id => !outstandingWindows.ContainsKey(id)).Take(3).ToArray();
                        if (ids.Length != 3)
                            throw new InvalidOperationException("No unused L2CAP signaling identifiers are available");
                        (connectId, configureId, disconnectId) = (ids[0], ids[1], ids[2]);
                    }
                    if (outstandingWindows.ContainsKey(connectId) || outstandingWindows.ContainsKey(configureId) ||
                        outstandingWindows.ContainsKey(disconnectId))
                        throw new InvalidOperationException("The requested L2CAP identifier is already used by Windows");
                    channel = new L2capBasicChannel(target, lease, selectedCid, connectId, configureId, disconnectId);
                    request = HciAclFraming.Encode(lease, L2capSignaling.Channel, channel.Start(psm), aclPacketLength);
                    router = new HciAclRouter(target, channel, aclPacketLength, outstandingWindows);
                    Pulse();
                    break;
                }
                changed = progress.Task;
            }
            await changed.WaitAsync(cancellation);
        }
        try { await SendControlAsync(lease, request, cancellation); }
        catch { Fault(); throw; }
        return channel;
    }

    ushort SelectFreeChannel()
    {
        for (int candidate = 0xff00; candidate >= 0x0040; candidate--)
            if (!windowsCids.Contains((ushort)candidate)) return (ushort)candidate;
        throw new InvalidOperationException("No unused local L2CAP channel is available");
    }

    void ObserveWindowsLink()
    {
        var current = target.Connected;
        if (observedWindowsLink != current)
        {
            windowsCids.Clear();
            outstandingWindows.Clear();
            observedWindowsLink = current;
        }
    }

    void ObserveWindowsAllocations(ReadOnlySpan<byte> packet)
    {
        if (passiveWindows.Receive(packet) is not { Channel: L2capSignaling.Channel } frame) return;
        foreach (var command in L2capSignaling.Decode(frame.Payload))
        {
            if (router is null && L2capIdentifierRouter.ResponseCode(command.Code) is byte response)
                outstandingWindows[command.Identifier] = response;
            var cids = L2capIdentifierRouter.WindowsAllocatedCids(command);
            for (int offset = 0; offset + 1 < cids.Length; offset += 2)
            {
                ushort cid = BinaryPrimitives.ReadUInt16LittleEndian(cids[offset..]);
                if (cid >= 0x0040) windowsCids.Add(cid);
            }
        }
    }

    void ObservePeerResponse(ReadOnlySpan<byte> packet)
    {
        if (passivePeer.Receive(packet) is not { Channel: L2capSignaling.Channel } frame) return;
        foreach (var command in L2capSignaling.Decode(frame.Payload))
            if (outstandingWindows.TryGetValue(command.Identifier, out byte response) &&
                (command.Code == response || command.Code == 0x01) && !L2capIdentifierRouter.Continues(command))
                outstandingWindows.Remove(command.Identifier);
    }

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
                        if (credits is null && !untrackedWrites)
                        {
                            untrackedWrites = true;
                            Pulse();
                        }
                        bool finishingPassiveFrame = router is null && passiveWindows.HasPendingFrame;
                        ObserveWindowsLink();
                        ObserveWindowsAllocations(request.Payload);
                        if (finishingPassiveFrame && !passiveWindows.HasPendingFrame) Pulse();
                        routed = router?.Route(request.Payload, windowsToController: true) ?? new([request.Payload], []);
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
        ObserveWindowsLink();
        if (bytes.Length == 6 && bytes[0] == 0x05 && bytes[1] == 4 && bytes[2] == 0)
        {
            ushort handle = BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]);
            credits?.Disconnect(handle);
            if (router?.OwnsHandle(handle) == true)
            {
                router.End();
                router = null;
                windowsReads.Clear();
            }
        }
        if (bytes.Length == 6 && bytes[0] == 0x0e &&
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]) == 0x0c03 && bytes[5] == 0)
        {
            router?.End();
            router = null;
            credits = null;
            aclPacketLength = 0;
            untrackedWrites = false;
            windowsReads.Clear();
        }
        if (credits is null && !untrackedWrites && bytes.Length == 13 && bytes[0] == 0x0e &&
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..]) == 0x1005 && bytes[5] == 0)
        {
            var measured = HciAclCredits.ReadClassicBufferSize(bytes);
            credits = new HciAclCredits(measured.PacketCount);
            aclPacketLength = measured.PacketLength;
        }
        return credits is null ? bytes.ToArray() : credits.FilterControllerEvent(bytes);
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
                    if (router is null)
                    {
                        bool finishingPassiveFrame = passivePeer.HasPendingFrame;
                        ObserveWindowsLink();
                        ObservePeerResponse(result.Input.AsSpan(0, result.ActualLength));
                        if (finishingPassiveFrame && !passivePeer.HasPendingFrame) Pulse();
                        return result;
                    }
                    routed = router.Route(result.Input.AsSpan(0, result.ActualLength), windowsToController: false);
                    foreach (byte[] packet in routed.Forward) windowsReads.Enqueue(packet);
                    sendingControlReply = routed.ToController.Count != 0;
                }
                if (routed.ToController.Count != 0 && lease is { } selected)
                    await SendControlAsync(selected, routed.ToController, cancellation);
                lock (gate)
                {
                    sendingControlReply = false;
                    Pulse();
                }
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
                    if (credits is null && sender == AclSender.Control)
                        throw new IOException("Controller credit pool is unavailable");
                    if (credits is null || credits.TryReserve(handle, sender)) break;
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
            router?.End();
            Pulse();
        }
    }

    // The import owner drains USB requests before disposing the backend.
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Fault();
        if (physical is IDisposable disposable) disposable.Dispose();
    }

    void Pulse()
    {
        var previous = progress;
        progress = Signal();
        previous.TrySetResult();
    }

    static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
