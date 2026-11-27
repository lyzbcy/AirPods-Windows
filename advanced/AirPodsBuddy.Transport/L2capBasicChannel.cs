using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public enum L2capChannelState { Idle, Connecting, Configuring, Open, Closing, Closed }

// One outbound BR/EDR Basic-mode channel. The owner serializes calls and
// reserves the local CID and signaling IDs against Windows' own traffic.
// The owner also owns deadlines, sends returned replies before exposing
// readiness, and retires the reservation after shutdown.
public sealed class L2capBasicChannel
{
    const ushort DefaultMtu = 672;
    readonly HciTargetLink target;
    readonly HciTargetLink.Lease link;
    readonly ushort localChannel;
    readonly ushort receiveMtu;
    readonly byte connectId;
    readonly byte configureId;
    readonly byte disconnectId;
    volatile L2capChannelState state;
    ushort peerChannel;
    ushort peerMtu = DefaultMtu;
    bool localConfigured;
    bool peerConfigured;
    ushort effectiveReceiveMtu;

    public L2capBasicChannel(HciTargetLink target, HciTargetLink.Lease link, ushort localChannel,
        byte connectId, byte configureId, byte disconnectId, ushort receiveMtu = DefaultMtu)
    {
        if (localChannel < 0x0040) throw new ArgumentOutOfRangeException(nameof(localChannel));
        if (receiveMtu is < 48 or > 4096) throw new ArgumentOutOfRangeException(nameof(receiveMtu));
        if (connectId == 0 || configureId == 0 || disconnectId == 0 ||
            connectId == configureId || connectId == disconnectId || configureId == disconnectId)
            throw new ArgumentException("Three distinct, nonzero signaling IDs are required");
        this.target = target;
        this.link = link;
        this.localChannel = localChannel;
        this.connectId = connectId;
        this.configureId = configureId;
        this.disconnectId = disconnectId;
        this.receiveMtu = effectiveReceiveMtu = receiveMtu;
    }

    public L2capChannelState State => target.Current == link ? state : L2capChannelState.Closed;

    public byte[] Start(ushort psm)
    {
        if (State != L2capChannelState.Idle) throw new InvalidOperationException("Channel cannot start");
        var command = L2capSignaling.Connect(connectId, psm, localChannel);
        state = L2capChannelState.Connecting;
        return command;
    }

    public bool TryHandle(L2capFrame frame, L2capSignal signal, out byte[]? reply)
    {
        reply = null;
        if (frame.Link != link || frame.Channel != L2capSignaling.Channel) return false;
        var body = signal.Body.Span;
        switch (State)
        {
            case L2capChannelState.Connecting:
                if (signal.Code == 0x01 && signal.Identifier == connectId && body.Length >= 2)
                {
                    state = L2capChannelState.Closed;
                    return true;
                }
                if (signal.Code != 0x03 || signal.Identifier != connectId ||
                    body.Length != 8 || Word(body[2..]) != localChannel) return false;
                ushort result = Word(body[4..]);
                if (result == 1) return true; // Pending. The caller owns the deadline.
                if (result != 0 || Word(body) < 0x0040 || Word(body[6..]) != 0)
                {
                    state = L2capChannelState.Closed;
                    return true;
                }
                peerChannel = Word(body);
                state = L2capChannelState.Configuring;
                reply = L2capSignaling.Configure(configureId, peerChannel, receiveMtu);
                return true;
            case L2capChannelState.Configuring:
            case L2capChannelState.Open:
            case L2capChannelState.Closing:
                return HandleEstablished(signal, body, out reply);
            default:
                return false;
        }
    }

    bool HandleEstablished(L2capSignal signal, ReadOnlySpan<byte> body, out byte[]? reply)
    {
        reply = null;
        if (signal.Code == 0x06 && body.Length == 4 &&
            Word(body) == localChannel && Word(body[2..]) == peerChannel)
        {
            reply = L2capSignaling.AcknowledgeDisconnect(signal.Identifier, localChannel, peerChannel);
            // In a simultaneous disconnect keep our own request outstanding
            // until its response arrives so that response is still claimed.
            if (state != L2capChannelState.Closing) state = L2capChannelState.Closed;
            return true;
        }
        if (state == L2capChannelState.Closing)
        {
            bool matches = signal.Identifier == disconnectId &&
                ((signal.Code == 0x07 && body.Length == 4 && Word(body) == peerChannel && Word(body[2..]) == localChannel)
                || (signal.Code == 0x01 && body.Length >= 2));
            if (matches) state = L2capChannelState.Closed;
            return matches;
        }
        if (signal.Code == 0x04 && body.Length >= 4 && Word(body) == localChannel)
        {
            if (Word(body[2..]) != 0 || !ReadBasicMtu(body[4..], out ushort? mtu))
            {
                reply = Close();
                return true;
            }
            peerMtu = mtu ?? DefaultMtu;
            peerConfigured = true;
            reply = L2capSignaling.AcknowledgeConfiguration(signal.Identifier, peerChannel);
            OpenIfConfigured();
            return true;
        }
        if (state != L2capChannelState.Configuring || signal.Identifier != configureId) return false;
        if (signal.Code == 0x01 && body.Length >= 2)
        {
            reply = Close();
            return true;
        }
        if (signal.Code != 0x05 || body.Length < 6 || Word(body) != localChannel) return false;
        ushort configResult = Word(body[4..]);
        if (configResult == 4 && Word(body[2..]) == 0) return true;
        if (Word(body[2..]) != 0 || configResult != 0 ||
            !ReadBasicMtu(body[6..], out ushort? adjusted) || adjusted > receiveMtu)
        {
            reply = Close();
            return true;
        }
        effectiveReceiveMtu = adjusted ?? receiveMtu;
        localConfigured = true;
        OpenIfConfigured();
        return true;
    }

    internal HciTargetLink.Lease Link => link;
    internal ushort LocalChannel => localChannel;
    internal byte[] SignalingIdentifiers => [connectId, configureId, disconnectId];
    internal bool Owns(L2capFrame frame) => frame.Link == link && frame.Channel == localChannel;

    public bool Accepts(L2capFrame frame) =>
        State == L2capChannelState.Open && Owns(frame) && frame.Payload.Length <= effectiveReceiveMtu;

    public IReadOnlyList<byte[]> EncodeData(ReadOnlySpan<byte> payload, int controllerAclCapacity)
    {
        if (State != L2capChannelState.Open) throw new InvalidOperationException("Channel is not open");
        if (payload.Length > Math.Min(4096, (int)peerMtu)) throw new ArgumentOutOfRangeException(nameof(payload));
        return HciAclFraming.Encode(link, peerChannel, payload, controllerAclCapacity);
    }

    public byte[]? Close()
    {
        if (State is L2capChannelState.Configuring or L2capChannelState.Open)
        {
            state = L2capChannelState.Closing;
            return L2capSignaling.Disconnect(disconnectId, peerChannel, localChannel);
        }
        if (State != L2capChannelState.Closing) state = L2capChannelState.Closed;
        return null;
    }

    void OpenIfConfigured()
    {
        if (localConfigured && peerConfigured) state = L2capChannelState.Open;
    }

    static bool ReadBasicMtu(ReadOnlySpan<byte> options, out ushort? mtu)
    {
        mtu = null;
        while (!options.IsEmpty)
        {
            if (options.Length < 2 || options[1] > options.Length - 2) return false;
            int length = options[1];
            switch (options[0] & 0x7f)
            {
                case 0x01: // MTU
                    if (length != 2 || mtu is not null) return false;
                    mtu = Word(options[2..]);
                    if (mtu < 48) return false;
                    break;
                case 0x04: // Retransmission and flow control
                    if (length != 9 || options[2] != 0) return false;
                    break;
                default:
                    if ((options[0] & 0x80) == 0) return false;
                    break;
            }
            options = options[(2 + length)..];
        }
        return true;
    }

    static ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
