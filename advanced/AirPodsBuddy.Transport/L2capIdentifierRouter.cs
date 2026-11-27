using System.Buffers.Binary;

namespace AirPodsBuddy.Transport;

// One BR/EDR signaling channel, scoped to one ACL generation. The wire owner
// calls this in packet order and creates a new router when the link is replaced.
public sealed class L2capIdentifierRouter
{
    sealed record Request(byte OriginalId, byte ExpectedResponse);

    readonly HashSet<byte> controlIds;
    readonly L2capBasicChannel control;
    readonly Dictionary<byte, Request> pending = [];
    readonly Dictionary<byte, byte> windowsToWire = [];
    byte lastWireId;

    public L2capIdentifierRouter(L2capBasicChannel control,
        IReadOnlyDictionary<byte, byte>? outstandingWindows = null)
    {
        this.control = control;
        controlIds = new HashSet<byte>(control.SignalingIdentifiers);
        if (outstandingWindows is null) return;
        // Requests forwarded before activation already use Windows' own IDs on the wire.
        foreach (var (id, response) in outstandingWindows)
        {
            if (controlIds.Contains(id))
                throw new ArgumentException("Control identifier overlaps an outstanding Windows request");
            windowsToWire.Add(id, id);
            pending.Add(id, new Request(id, response));
        }
    }

    public byte[] FromWindows(ReadOnlyMemory<byte> payload)
    {
        var commands = L2capSignaling.Decode(payload);
        foreach (var command in commands) VerifyWindowsCid(command);
        var output = payload.ToArray();
        int offset = 0;
        foreach (var command in commands)
        {
            if (ResponseCode(command.Code) is byte response)
            {
                if (!windowsToWire.TryGetValue(command.Identifier, out byte wireId))
                {
                    wireId = AllocateWireId();
                    windowsToWire.Add(command.Identifier, wireId);
                    pending.Add(wireId, new Request(command.Identifier, response));
                }
                else if (pending[wireId].ExpectedResponse != response)
                    throw new InvalidDataException("Windows reused an outstanding signaling identifier");
                output[offset + 1] = wireId;
            }
            else if (command.Code == 0x16)
                output[offset + 1] = AllocateWireId();
            offset += 4 + command.Body.Length;
        }
        return output;
    }

    // Translate only responses matched to outstanding Windows requests. The
    // control channel gets unsolicited requests by CID and reserved replies by ID.
    public (byte[] Windows, byte[][] ControlReplies) FromPeer(L2capFrame frame)
    {
        if (frame.Channel != L2capSignaling.Channel || frame.Link != control.Link)
            throw new ArgumentException("Unexpected signaling link", nameof(frame));
        var commands = L2capSignaling.Decode(frame.Payload);
        var controlReplies = new List<byte[]>();
        var output = new byte[frame.Payload.Length];
        int read = 0, write = 0;
        foreach (var command in commands)
        {
            int length = 4 + command.Body.Length;
            byte id = command.Identifier;
            if (IsResponse(command.Code) && pending.TryGetValue(id, out var request))
            {
                if (command.Code != 0x01 && command.Code != request.ExpectedResponse)
                    throw new InvalidDataException("Unexpected response for a mapped signaling identifier");
                if (!Continues(command))
                {
                    pending.Remove(id);
                    windowsToWire.Remove(request.OriginalId);
                }
                id = request.OriginalId;
            }
            else if (control.TryHandle(frame, command, out var reply))
            {
                if (reply is not null) controlReplies.Add(reply);
                read += length;
                continue;
            }
            else if (IsResponse(command.Code))
            {
                // Unmatched replies cannot become acknowledgments for Windows.
                read += length;
                continue;
            }
            frame.Payload.AsSpan(read, length).CopyTo(output.AsSpan(write));
            output[write + 1] = id;
            write += length;
            read += length;
        }
        return (output[..write], controlReplies.ToArray());
    }

    void VerifyWindowsCid(L2capSignal command)
    {
        var cids = WindowsAllocatedCids(command);
        for (int offset = 0; offset + 1 < cids.Length; offset += 2)
            if (BinaryPrimitives.ReadUInt16LittleEndian(cids[offset..]) == control.LocalChannel)
                throw new InvalidDataException("Windows selected the reserved L2CAP CID");
    }

    internal static ReadOnlySpan<byte> WindowsAllocatedCids(L2capSignal command)
    {
        var body = command.Body.Span;
        return command.Code switch
        {
            0x02 when body.Length >= 4 => body[^2..],
            0x03 when body.Length == 8 => body[..2],
            0x17 or 0x18 when body.Length >= 10 => body[8..],
            _ => ReadOnlySpan<byte>.Empty
        };
    }

    byte AllocateWireId()
    {
        for (int attempts = 0; attempts < byte.MaxValue; attempts++)
        {
            lastWireId = lastWireId == byte.MaxValue ? (byte)1 : (byte)(lastWireId + 1);
            if (!controlIds.Contains(lastWireId) && !pending.ContainsKey(lastWireId))
                return lastWireId;
        }
        throw new InvalidOperationException("No L2CAP signaling identifiers are available");
    }

    internal static byte? ResponseCode(byte code) => code switch
    {
        0x02 or 0x04 or 0x06 or 0x08 or 0x0a or 0x17 or 0x19 => (byte)(code + 1),
        _ => null
    };

    static bool IsResponse(byte code) => code is 0x01 or 0x03 or 0x05 or 0x07 or 0x09 or 0x0b
        or 0x18 or 0x1a;

    internal static bool Continues(L2capSignal signal)
    {
        var body = signal.Body.Span;
        return signal.Code switch
        {
            0x03 when body.Length == 8 => BinaryPrimitives.ReadUInt16LittleEndian(body[4..]) == 1,
            0x05 when body.Length >= 6 => (body[2] & 1) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(body[4..]) == 4,
            _ => false
        };
    }
}
