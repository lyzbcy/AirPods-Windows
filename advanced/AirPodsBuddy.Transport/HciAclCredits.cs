using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public enum AclSender { Windows, Control }

// One physical ACL buffer pool. The caller classifies handles into this pool and
// records every accepted submission in wire order, from an empty controller.
// It must retire the session if a USB write leaves acceptance uncertain.
public sealed class HciAclCredits
{
    readonly object gate = new();
    readonly int capacity;
    readonly Dictionary<ushort, Queue<AclSender>> outstanding = [];
    int used;

    public HciAclCredits(int capacity)
    {
        if (capacity is < 1 or > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity;
    }

    public int Available
    {
        get { lock (gate) return capacity - used; }
    }

    public static (ushort PacketLength, ushort PacketCount) ReadClassicBufferSize(ReadOnlySpan<byte> packet)
    {
        if (packet.Length != 13 || packet[0] != 0x0e || packet[1] != 11 ||
            Word(packet[3..]) != 0x1005 || packet[5] != 0)
            throw new InvalidDataException("Expected successful HCI Read Buffer Size completion");
        ushort length = Word(packet[6..]);
        ushort count = Word(packet[9..]);
        if (length < 4 || count == 0) throw new InvalidDataException("Controller has no usable ACL buffer capacity");
        return (length, count);
    }

    // Call before issuing the USB write so an early physical completion can be
    // matched. Only the caller can distinguish this pool from SCO or LE pools.
    public bool TryReserve(ushort handle, AclSender sender)
    {
        if (handle > 0x0eff) throw new ArgumentOutOfRangeException(nameof(handle));
        if (sender is not (AclSender.Windows or AclSender.Control))
            throw new ArgumentOutOfRangeException(nameof(sender));
        lock (gate)
        {
            if (used == capacity) return false;
            if (!outstanding.TryGetValue(handle, out var queue))
                outstanding.Add(handle, queue = new Queue<AclSender>());
            queue.Enqueue(sender);
            used++;
            return true;
        }
    }

    // A successful Disconnection Complete flushes all queued packets for this
    // handle. Windows releases its pending packets from that same event.
    public void Disconnect(ushort handle)
    {
        lock (gate)
            if (outstanding.Remove(handle, out var queue)) used -= queue.Count;
    }

    // Non-completion events pass through. For 0x13, return counts that belong
    // to Windows, or null when the event only completed control packets.
    public byte[]? FilterControllerEvent(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty || packet[0] != 0x13) return packet.ToArray();
        if (packet.Length < 3 || packet[1] != packet.Length - 2 || packet.Length != 3 + packet[2] * 4)
            throw new InvalidDataException("Malformed HCI completed-packets event");

        lock (gate)
        {
            // Check all entries before consuming any credit. Events for other
            // pools can be forwarded unchanged.
            var handles = new HashSet<ushort>();
            for (int offset = 3; offset < packet.Length; offset += 4)
            {
                ushort handle = Word(packet[offset..]);
                ushort count = Word(packet[(offset + 2)..]);
                if (handle > 0x0eff || !handles.Add(handle))
                    throw new InvalidDataException("Invalid handle in HCI completed-packets event");
                if (outstanding.TryGetValue(handle, out var queue) && count > queue.Count)
                    throw new InvalidDataException("Controller completions exceed recorded ACL submissions");
            }

            var forwarded = new byte[packet.Length];
            int write = 3;
            for (int offset = 3; offset < packet.Length; offset += 4)
            {
                ushort handle = Word(packet[offset..]);
                ushort count = Word(packet[(offset + 2)..]);
                int windowsCount = count;
                if (outstanding.TryGetValue(handle, out var queue))
                {
                    for (int index = 0; index < count; index++)
                        if (queue.Dequeue() == AclSender.Control) windowsCount--;
                    used -= count;
                }
                if (windowsCount == 0) continue;
                packet.Slice(offset, 2).CopyTo(forwarded.AsSpan(write));
                BinaryPrimitives.WriteUInt16LittleEndian(forwarded.AsSpan(write + 2), (ushort)windowsCount);
                write += 4;
            }
            if (write == 3) return null;
            forwarded[0] = 0x13;
            forwarded[1] = (byte)(write - 2);
            forwarded[2] = (byte)((write - 3) / 4);
            return forwarded[..write];
        }
    }

    static ushort Word(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
