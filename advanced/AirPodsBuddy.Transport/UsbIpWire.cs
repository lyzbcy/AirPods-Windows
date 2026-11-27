using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

// Wire layout follows docs.kernel.org/usb/usbip_protocol.html. This component
// exchanges URBs with the signed USB/IP client; it does not own a physical radio.
public sealed record UsbRequest(uint Sequence, uint Device, bool Input, byte Endpoint,
    uint Flags, int Length, int StartFrame, int Packets, uint Interval, byte[] Setup,
    byte[] Payload, IReadOnlyList<UsbIsoPacket> IsoPackets);
public readonly record struct UsbIsoPacket(int Offset, int Length);
public readonly record struct UsbIsoResult(int ActualLength, int Status);
public sealed record UsbUnlink(uint Sequence, uint TargetSequence);

public static class UsbIpWire
{
    public const int HeaderSize = 48;
    public const int MaxTransfer = 1024 * 1024;
    public const int MaxIsoPackets = 1024;
    const int IsoDescriptorSize = 16;

    public static uint U32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
    static int I32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadInt32BigEndian(bytes[offset..]);
    static void Put(Span<byte> bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(bytes[offset..], value);

    // TCP can split any field at any byte. A clean EOF is permitted only between
    // URBs; truncation anywhere inside a message terminates this connection.
    public static async Task<object?> ReadAsync(Stream stream, uint device, CancellationToken token)
    {
        var header = new byte[HeaderSize];
        int first = await stream.ReadAsync(header.AsMemory(0, 1), token);
        if (first == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), token);
        uint command = U32(header, 0), sequence = U32(header, 4);
        if (command == 2)
        {
            if (U32(header, 8) != device || U32(header, 12) != 0 || U32(header, 16) != 0)
                throw new InvalidDataException("Invalid unlink header");
            return new UsbUnlink(sequence, U32(header, 20));
        }
        if (command != 1 || U32(header, 8) != device || U32(header, 12) > 1 || U32(header, 16) > 15)
            throw new InvalidDataException("Invalid submission header");
        int length = I32(header, 24), packets = I32(header, 32);
        if (length < 0 || length > MaxTransfer || packets < -1 || packets > MaxIsoPackets)
            throw new InvalidDataException("Transfer exceeds supported bounds");
        bool input = U32(header, 12) == 1;
        byte endpoint = (byte)U32(header, 16);
        if (packets > 0 && (!input || endpoint == 0))
            throw new InvalidDataException("Only ISO input on non-control endpoints is supported");
        byte[] payload = input ? [] : new byte[length];
        if (payload.Length != 0) await stream.ReadExactlyAsync(payload, token);
        UsbIsoPacket[] iso = packets > 0 ? new UsbIsoPacket[packets] : [];
        if (iso.Length > 0)
        {
            var descriptors = new byte[packets * IsoDescriptorSize];
            await stream.ReadExactlyAsync(descriptors, token);
            int previousEnd = 0;
            for (int i = 0; i < packets; i++)
            {
                int entry = i * IsoDescriptorSize;
                int offset = I32(descriptors, entry), size = I32(descriptors, entry + 4);
                if (offset < previousEnd || offset > length || size < 0 || size > length - offset)
                    throw new InvalidDataException("ISO input packet exceeds the buffer or overlaps another packet");
                iso[i] = new(offset, size);
                previousEnd = offset + size;
            }
        }
        return new UsbRequest(sequence, device, input, endpoint, U32(header, 20),
            length, I32(header, 28), packets, U32(header, 36), header[40..48], payload, iso);
    }

    public static byte[] SubmitReply(UsbRequest request, UsbCompletion completion)
    {
        var (status, input, actualLength, packetResults, startFrame) = completion;
        if (actualLength < 0 || actualLength > request.Length || (request.Input && input.Length != actualLength))
            throw new InvalidDataException("Invalid completion length");
        if (!request.Input && input.Length != 0)
            throw new InvalidDataException("OUT completion cannot contain input data");
        int packets = request.IsoPackets.Count;
        if (packets != Math.Max(0, request.Packets) ||
            (packets == 0 && (packetResults is not null || startFrame is not null)) ||
            (packets > 0 && (packetResults is null ? status >= 0 || actualLength != 0 : packetResults.Count != packets)))
            throw new InvalidDataException("Invalid ISO completion metadata");
        var reply = new byte[HeaderSize + input.Length + packets * IsoDescriptorSize];
        Put(reply, 0, 3); Put(reply, 4, request.Sequence);
        Put(reply, 20, unchecked((uint)status)); Put(reply, 24, (uint)actualLength);
        Put(reply, 28, unchecked((uint)(startFrame ?? request.StartFrame)));
        Put(reply, 32, unchecked((uint)request.Packets));
        input.CopyTo(reply, HeaderSize);
        int sum = 0, errors = 0;
        for (int i = 0; i < packets; i++)
        {
            var packet = request.IsoPackets[i];
            var result = packetResults?[i] ?? new UsbIsoResult(0, status);
            if (result.ActualLength < 0 || result.ActualLength > packet.Length || result.Status > 0)
                throw new InvalidDataException("Invalid ISO packet completion");
            sum += result.ActualLength;
            if (result.Status != 0) errors++;
            int offset = HeaderSize + input.Length + i * IsoDescriptorSize;
            Put(reply, offset, (uint)packet.Offset); Put(reply, offset + 4, (uint)packet.Length);
            Put(reply, offset + 8, (uint)result.ActualLength);
            Put(reply, offset + 12, unchecked((uint)result.Status));
        }
        if (packets > 0 && sum != actualLength)
            throw new InvalidDataException("ISO completions must contain exactly the packed packet data");
        Put(reply, 36, (uint)errors);
        return reply;
    }

    public static byte[] UnlinkReply(uint sequence, bool cancelled)
    {
        var reply = new byte[HeaderSize];
        Put(reply, 0, 4); Put(reply, 4, sequence);
        Put(reply, 20, cancelled ? unchecked((uint)-104) : 0);
        return reply;
    }
}
