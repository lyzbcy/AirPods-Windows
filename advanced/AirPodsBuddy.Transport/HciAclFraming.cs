using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public sealed record L2capFrame(HciTargetLink.Lease Link, ushort Channel, byte[] Payload);

// Reassembles controller-to-host ACL fragments for one selected link. Each
// call receives one complete HCI ACL packet, including its four-byte header.
public sealed class HciAclFraming(HciTargetLink target, bool includeUnencrypted = false)
{
    const int HeaderLength = 4;
    const int MaxControlPayload = 4096;
    readonly object gate = new();
    HciTargetLink.Lease? lease;
    readonly byte[] pending = new byte[(includeUnencrypted ? ushort.MaxValue : MaxControlPayload) + HeaderLength];
    int received;

    internal bool HasPendingFrame
    {
        get { lock (gate) return received != 0 && lease == ReadLink(); }
    }

    public L2capFrame? Receive(ReadOnlySpan<byte> packet)
    {
        lock (gate)
        {
            var active = ReadLink();
            if (lease != active)
            {
                lease = active;
                received = 0;
            }
            if (active is null || packet.Length < HeaderLength) return null;

            ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(packet);
            if ((flags & 0x0fff) != active.Value.Handle) return null;
            int boundary = (flags >> 12) & 3;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(packet[2..]);
            if ((flags & 0xc000) != 0 || count != packet.Length - HeaderLength || boundary == 3)
            {
                received = 0;
                return null;
            }

            if (boundary != 1) received = 0;
            else if (received == 0) return null;
            if (count == 0 || count > pending.Length - received)
            {
                received = 0;
                return null;
            }
            packet[HeaderLength..].CopyTo(pending.AsSpan(received));
            received += count;
            if (received < HeaderLength) return null;

            int expected = BinaryPrimitives.ReadUInt16LittleEndian(pending) + HeaderLength;
            ushort channel = BinaryPrimitives.ReadUInt16LittleEndian(pending.AsSpan(2));
            if (channel == 0 || expected > pending.Length || received > expected)
            {
                received = 0;
                return null;
            }
            if (received < expected) return null;

            received = 0;
            return ReadLink() == active ? new L2capFrame(active.Value, channel, pending[HeaderLength..expected]) : null;
        }
    }

    HciTargetLink.Lease? ReadLink() => includeUnencrypted ? target.Connected : target.Current;

    // A complete L2CAP Basic frame is split at the controller's negotiated ACL
    // capacity. Credit accounting and submission are owned by the caller.
    public static IReadOnlyList<byte[]> Encode(HciTargetLink.Lease lease, ushort channel,
        ReadOnlySpan<byte> payload, int controllerAclCapacity)
    {
        if (lease.Handle > 0x0eff || channel == 0 || payload.Length > MaxControlPayload
            || controllerAclCapacity is < HeaderLength or > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(controllerAclCapacity), "Invalid ACL framing parameters");

        byte[] l2cap = new byte[payload.Length + HeaderLength];
        BinaryPrimitives.WriteUInt16LittleEndian(l2cap, (ushort)payload.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(l2cap.AsSpan(2), channel);
        payload.CopyTo(l2cap.AsSpan(HeaderLength));

        var fragments = new List<byte[]>();
        for (int offset = 0; offset < l2cap.Length;)
        {
            int count = Math.Min(controllerAclCapacity, l2cap.Length - offset);
            var packet = new byte[HeaderLength + count];
            ushort flags = offset == 0 ? lease.Handle : (ushort)(lease.Handle | 0x1000);
            BinaryPrimitives.WriteUInt16LittleEndian(packet, flags);
            BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), (ushort)count);
            l2cap.AsSpan(offset, count).CopyTo(packet.AsSpan(HeaderLength));
            fragments.Add(packet);
            offset += count;
        }
        return fragments;
    }
}
