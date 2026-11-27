using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public sealed record RoutedAcl(IReadOnlyList<byte[]> Forward, IReadOnlyList<byte[]> ToController);

// Routes complete L2CAP PDUs carried in HCI ACL packets. Calls are serialized
// by the USB owner. Separate fragment state prevents cross-direction mixing.
public sealed class HciAclRouter
{
    const int HeaderLength = 4;
    readonly HciTargetLink target;
    readonly L2capBasicChannel control;
    readonly L2capIdentifierRouter signaling;
    readonly int controllerAclCapacity;
    readonly FragmentBatch fromWindows = new();
    readonly FragmentBatch fromPeer = new();
    AapControlChannel? aap;

    public HciAclRouter(HciTargetLink target, L2capBasicChannel control, int controllerAclCapacity,
        IReadOnlyDictionary<byte, byte>? outstandingWindows = null)
    {
        if (controllerAclCapacity is < HeaderLength or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(controllerAclCapacity));
        this.target = target;
        this.control = control;
        this.controllerAclCapacity = controllerAclCapacity;
        signaling = new L2capIdentifierRouter(control, outstandingWindows);
    }

    public void AttachApplication(AapControlChannel application)
    {
        if (!application.IsFor(control) || aap is not null)
            throw new InvalidOperationException("AAP application must own this L2CAP channel");
        aap = application;
    }

    internal void End() => aap?.End();
    internal bool OwnsHandle(ushort handle) => control.Link.Handle == handle;

    public RoutedAcl Route(ReadOnlySpan<byte> packet, bool windowsToController)
    {
        if (packet.Length < HeaderLength || Word(packet[2..]) != packet.Length - HeaderLength)
            throw new InvalidDataException("Incomplete HCI ACL packet");
        ushort flags = Word(packet);
        if (target.Current != control.Link)
        {
            aap?.End();
            throw new IOException("Selected Bluetooth connection changed");
        }
        if ((flags & 0x0fff) != control.Link.Handle || (flags & 0xc000) != 0)
            return new([packet.ToArray()], []);

        var batch = windowsToController ? fromWindows : fromPeer;
        int boundary = (flags >> 12) & 3;
        if (batch.PassThrough(packet, boundary, windowsToController ? null : control.LocalChannel))
            return new([packet.ToArray()], []);
        if (!batch.Add(packet, boundary)) return new([], []);

        var pdu = batch.Payload;
        ushort cid = Word(pdu[2..]);
        byte[]? replacement = null;
        IReadOnlyList<byte[]> controlPackets = [];
        if (cid == L2capSignaling.Channel)
        {
            if (windowsToController)
                replacement = signaling.FromWindows(pdu[HeaderLength..].ToArray());
            else
            {
                var frame = new L2capFrame(control.Link, cid, pdu[HeaderLength..].ToArray());
                var routed = signaling.FromPeer(frame);
                replacement = routed.Windows;
                controlPackets = routed.ControlReplies.SelectMany(reply =>
                    HciAclFraming.Encode(control.Link, L2capSignaling.Channel, reply, controllerAclCapacity)).ToArray();
                if (control.State is L2capChannelState.Closing or L2capChannelState.Closed) aap?.End();
            }
        }
        else if (!windowsToController && cid == control.LocalChannel)
        {
            aap?.TryReceive(new L2capFrame(control.Link, cid, pdu[HeaderLength..].ToArray()));
            replacement = [];
        }

        return new(batch.Finish(replacement), controlPackets);
    }

    sealed class FragmentBatch
    {
        // L2CAP Length is sixteen bits and excludes its four-byte header.
        readonly byte[] payload = new byte[ushort.MaxValue + HeaderLength];
        readonly List<byte[]> packets = [];
        int received;
        int remainingPassThrough;

        public ReadOnlySpan<byte> Payload => payload.AsSpan(0, received);

        public bool PassThrough(ReadOnlySpan<byte> packet, int boundary, ushort? applicationCid)
        {
            var data = packet[HeaderLength..];
            if (remainingPassThrough > 0)
            {
                if (boundary != 1 || data.IsEmpty || data.Length > remainingPassThrough)
                    throw new InvalidDataException("Invalid continuation of forwarded L2CAP data");
                remainingPassThrough -= data.Length;
                return true;
            }
            if (received != 0 || boundary is 1 or 3 || data.Length < HeaderLength) return false;
            ushort channel = Word(data[2..]);
            if (channel == 0 || channel == L2capSignaling.Channel || channel == applicationCid) return false;
            remainingPassThrough = Word(data) + HeaderLength - data.Length;
            if (remainingPassThrough < 0) throw new InvalidDataException("Invalid forwarded L2CAP length");
            return true;
        }

        public bool Add(ReadOnlySpan<byte> packet, int boundary)
        {
            var data = packet[HeaderLength..];
            if ((packets.Count > 0) != (boundary == 1) || boundary == 3 ||
                data.IsEmpty || data.Length > payload.Length - received)
                throw new InvalidDataException("Invalid ACL fragment sequence");
            data.CopyTo(payload.AsSpan(received));
            received += data.Length;
            packets.Add(packet.ToArray());
            if (received < HeaderLength) return false;
            int expected = Word(payload) + HeaderLength;
            if (received > expected || Word(payload.AsSpan(2)) == 0)
                throw new InvalidDataException("Invalid L2CAP packet length or channel");
            return received == expected;
        }

        // Keep the original ACL boundaries for rewrites of equal length. When
        // stripping commands shortens a frame, truncate only its trailing packets.
        public IReadOnlyList<byte[]> Finish(byte[]? replacement)
        {
            var output = new List<byte[]>(packets.Count);
            if (replacement is null) output.AddRange(packets);
            else if (replacement.Length > 0)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)replacement.Length);
                replacement.CopyTo(payload, HeaderLength);
                int newLength = replacement.Length + HeaderLength;
                int offset = 0;
                foreach (byte[] original in packets)
                {
                    int count = Math.Min(original.Length - HeaderLength, newLength - offset);
                    var rewritten = original.AsSpan(0, HeaderLength + count).ToArray();
                    BinaryPrimitives.WriteUInt16LittleEndian(rewritten.AsSpan(2), (ushort)count);
                    payload.AsSpan(offset, count).CopyTo(rewritten.AsSpan(HeaderLength));
                    output.Add(rewritten);
                    offset += count;
                    if (offset == newLength) break;
                }
                if (offset != newLength) throw new InvalidDataException("ACL rewrite grew beyond original frame");
            }
            packets.Clear();
            received = 0;
            return output;
        }
    }

    static ushort Word(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
