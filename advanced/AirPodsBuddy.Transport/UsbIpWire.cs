using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

// Wire layout follows docs.kernel.org/usb/usbip_protocol.html. This component
// exchanges URBs with the signed USB/IP client; it does not own a physical radio.
public sealed record UsbRequest(uint Sequence, uint Device, bool Input, byte Endpoint,
    uint Flags, int Length, int StartFrame, int Packets, uint Interval, byte[] Setup,
    byte[] Payload, byte[] IsoDescriptors);
public sealed record UsbUnlink(uint Sequence, uint TargetSequence);

public static class UsbIpWire
{
    public const int HeaderSize = 48;
    public const int MaxTransfer = 1024 * 1024;
    public const int MaxIsoPackets = 1024;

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
        if (packets > 0)
            throw new InvalidDataException("ISO transport backend is not connected");
        bool input = U32(header, 12) == 1;
        byte[] payload = input ? [] : new byte[length];
        if (payload.Length != 0) await stream.ReadExactlyAsync(payload, token);
        byte[] iso = [];
        return new UsbRequest(sequence, device, input, (byte)U32(header, 16), U32(header, 20),
            length, I32(header, 28), packets, U32(header, 36), header[40..48], payload, iso);
    }

    public static byte[] SubmitReply(UsbRequest request, int status, byte[] input, int actualLength)
    {
        if (actualLength < 0 || actualLength > request.Length || (request.Input && input.Length != actualLength))
            throw new InvalidDataException("Invalid completion length");
        if (!request.Input && input.Length != 0)
            throw new InvalidDataException("OUT completion cannot contain input data");
        // ISO execution requires per-packet completions. Until that backend is
        // connected, report EOPNOTSUPP for every packet rather than claim audio.
        if (request.Packets > 0 && (status == 0 || actualLength != 0))
            throw new InvalidDataException("ISO backend not connected");
        var reply = new byte[HeaderSize + input.Length + request.IsoDescriptors.Length];
        Put(reply, 0, 3); Put(reply, 4, request.Sequence);
        Put(reply, 20, unchecked((uint)status)); Put(reply, 24, (uint)actualLength);
        Put(reply, 28, unchecked((uint)request.StartFrame));
        Put(reply, 32, unchecked((uint)request.Packets));
        Put(reply, 36, request.Packets > 0 ? (uint)request.Packets : 0);
        input.CopyTo(reply, HeaderSize);
        for (int i = 0; i < request.IsoDescriptors.Length; i += 16)
        {
            int offset = HeaderSize + input.Length + i;
            request.IsoDescriptors.AsSpan(i, 8).CopyTo(reply.AsSpan(offset));
            Put(reply, offset + 8, 0);
            Put(reply, offset + 12, unchecked((uint)status));
        }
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
