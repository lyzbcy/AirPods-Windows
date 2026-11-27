using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

public sealed record L2capSignal(byte Code, byte Identifier, ReadOnlyMemory<byte> Body);

public static class L2capSignaling
{
    public const ushort Channel = 0x0001;

    // A BR/EDR signaling frame can contain multiple commands. Validate the
    // whole frame before returning any of them so a truncated tail has no effect.
    public static IReadOnlyList<L2capSignal> Decode(ReadOnlyMemory<byte> payload)
    {
        if (payload.IsEmpty || payload.Length > 4096)
            throw new InvalidDataException("Invalid L2CAP signaling frame length");
        var commands = new List<L2capSignal>();
        while (!payload.IsEmpty)
        {
            var bytes = payload.Span;
            if (bytes.Length < 4 || bytes[1] == 0)
                throw new InvalidDataException("Invalid L2CAP command header or identifier");
            int length = BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]);
            if (length > bytes.Length - 4)
                throw new InvalidDataException("Truncated L2CAP signaling command");
            commands.Add(new L2capSignal(bytes[0], bytes[1], payload.Slice(4, length)));
            payload = payload[(4 + length)..];
        }
        return commands;
    }

    public static byte[] Connect(byte identifier, ushort psm, ushort localChannel)
    {
        // BR/EDR PSMs have an odd low octet and an even high octet.
        if ((psm & 0x0101) != 1) throw new ArgumentOutOfRangeException(nameof(psm));
        DemandDynamicChannel(localChannel);
        byte[] command = Allocate(0x02, identifier, 4);
        WriteWord(command.AsSpan(4), psm);
        WriteWord(command.AsSpan(6), localChannel);
        return command;
    }

    public static byte[] Configure(byte identifier, ushort peerChannel, ushort receiveMtu)
    {
        DemandDynamicChannel(peerChannel);
        if (receiveMtu is < 48 or > 4096) throw new ArgumentOutOfRangeException(nameof(receiveMtu));
        byte[] command = Allocate(0x04, identifier, 8);
        WriteWord(command.AsSpan(4), peerChannel);
        // Flags are zero. Option 1 advertises our receive MTU in Basic mode.
        command[8] = 1;
        command[9] = 2;
        WriteWord(command.AsSpan(10), receiveMtu);
        return command;
    }

    public static byte[] Disconnect(byte identifier, ushort peerChannel, ushort localChannel)
    {
        DemandDynamicChannel(peerChannel);
        DemandDynamicChannel(localChannel);
        byte[] command = Allocate(0x06, identifier, 4);
        WriteWord(command.AsSpan(4), peerChannel);
        WriteWord(command.AsSpan(6), localChannel);
        return command;
    }

    internal static byte[] AcknowledgeConfiguration(byte identifier, ushort peerChannel)
    {
        DemandDynamicChannel(peerChannel);
        byte[] command = Allocate(0x05, identifier, 6);
        WriteWord(command.AsSpan(4), peerChannel);
        return command;
    }

    internal static byte[] AcknowledgeDisconnect(byte identifier, ushort localChannel, ushort peerChannel)
    {
        byte[] command = Disconnect(identifier, localChannel, peerChannel);
        command[0] = 0x07;
        return command;
    }

    static byte[] Allocate(byte code, byte identifier, ushort bodyLength)
    {
        if (identifier == 0) throw new ArgumentOutOfRangeException(nameof(identifier));
        var command = new byte[4 + bodyLength];
        command[0] = code;
        command[1] = identifier;
        WriteWord(command.AsSpan(2), bodyLength);
        return command;
    }

    static void DemandDynamicChannel(ushort channel)
    {
        if (channel < 0x0040) throw new ArgumentOutOfRangeException(nameof(channel));
    }

    static void WriteWord(Span<byte> buffer, ushort value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
}
