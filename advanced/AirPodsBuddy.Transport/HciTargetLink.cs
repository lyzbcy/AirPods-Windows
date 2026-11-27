using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

// Consumes complete controller events from the Bluetooth USB interrupt pipe.
// This type owns no controller commands and never records a Bluetooth address.
public sealed class HciTargetLink
{
    public readonly record struct Lease(ushort Handle, long Generation);

    readonly object gate = new();
    readonly byte[] targetAddress;
    ushort? handle;
    bool encrypted;
    long generation;
    long connectionGeneration;

    // Connection Complete carries BD_ADDR in HCI wire byte order.
    public HciTargetLink(ReadOnlySpan<byte> targetAddress)
    {
        if (targetAddress.Length != 6 || targetAddress.IndexOfAnyExcept((byte)0) < 0)
            throw new ArgumentException("An exact target Bluetooth address is required", nameof(targetAddress));
        this.targetAddress = targetAddress.ToArray();
    }

    public Lease? Current
    {
        get { lock (gate) return encrypted && handle is ushort current ? new Lease(current, generation) : null; }
    }

    // For passive Windows channel observation only. Control sends still require Current.
    internal Lease? Connected
    {
        get { lock (gate) return handle is ushort current ? new Lease(current, connectionGeneration) : null; }
    }

    public void Invalidate()
    {
        lock (gate) SetLink(null, false);
    }

    public void Observe(ReadOnlySpan<byte> packet)
    {
        lock (gate)
        {
            if (packet.Length < 2 || packet[1] != packet.Length - 2)
            {
                SetLink(null, false);
                return;
            }

            var data = packet[2..];
            switch (packet[0])
            {
                case 0x03 when data.Length == 11 && data[0] == 0:
                    ushort newHandle = ReadWord(data[1..]);
                    if (newHandle > 0x0eff) break;
                    if (data[9] == 1 && data.Slice(3, 6).SequenceEqual(targetAddress))
                        SetLink(newHandle, data[10] == 1);
                    else if (handle == newHandle)
                        SetLink(null, false);
                    break;
                case 0x05 when data.Length == 4 && data[0] == 0 && handle == ReadWord(data[1..]):
                    SetLink(null, false);
                    break;
                case 0x08 when data.Length == 4:
                case 0x59 when data.Length == 5:
                    if (handle == ReadWord(data[1..]))
                    {
                        bool enabled = data[0] == 0 && data[3] is 1 or 2;
                        if (encrypted != enabled)
                        {
                            encrypted = enabled;
                            generation++;
                        }
                    }
                    break;
                case 0x0e when data.Length == 4 && ReadWord(data[1..]) == 0x0c03:
                case 0x10 when data.Length == 1:
                    SetLink(null, false);
                    break;
            }
        }
    }

    void SetLink(ushort? newHandle, bool isEncrypted)
    {
        handle = newHandle;
        encrypted = isEncrypted;
        generation++;
        connectionGeneration++;
    }

    static ushort ReadWord(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
}
