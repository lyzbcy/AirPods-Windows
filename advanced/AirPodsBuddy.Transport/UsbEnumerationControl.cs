using System.Buffers.Binary;
using System.Text;

namespace AirPodsBuddy.Transport;

// Control-only comparison device for native PnP enumeration tests. The USB
// function has no data endpoints and no applicable audio or HID class driver.
public sealed class UsbEnumerationControl : IUsbTransferDevice
{
    readonly byte[] device = [18, 1, 0, 2, 0, 0, 0, 64, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1];
    static readonly byte[] Configuration = [9, 2, 18, 0, 1, 1, 0, 0x80, 50,
        9, 4, 0, 0, 0, 0xff, 0, 0, 0];
    const string ProductName = "AirPods Buddy USB Enumeration Test";
    static readonly byte[] Product = [(byte)(2 + ProductName.Length * 2), 3, .. Encoding.Unicode.GetBytes(ProductName)];
    byte configured;

    public UsbEnumerationControl(ushort vendor, ushort product)
    {
        if (vendor is 0 or ushort.MaxValue || product == 0)
            throw new ArgumentException("Authorized test device IDs are required");
        BinaryPrimitives.WriteUInt16LittleEndian(device.AsSpan(8), vendor);
        BinaryPrimitives.WriteUInt16LittleEndian(device.AsSpan(10), product);
    }

    public (byte[] Device, byte[] Interfaces) DescribeExport() =>
        UsbIpRadioDescription.CreateEnumerationControl(device, Configuration);

    public Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        return Task.FromResult(Control(request));
    }

    UsbCompletion Control(UsbRequest request)
    {
        const int Stall = -32;
        if (request.Endpoint != 0 || request.Packets > 0 || request.Setup.Length != 8)
            return new(Stall, [], 0);
        var setup = request.Setup.AsSpan();
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]);
        ushort index = BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]);
        ushort length = BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]);
        if (request.Input != ((setup[0] & 0x80) != 0) || length != request.Length)
            return new(Stall, [], 0);
        byte[]? data = (setup[0], setup[1], value, index) switch
        {
            (0x80, 6, 0x0100, 0) => device,
            (0x80, 6, 0x0200, 0) => Configuration,
            (0x80, 6, 0x0300, 0) => [4, 3, 9, 4],
            (0x80, 6, 0x0301, 0x0409) => Product,
            (0x80, 0, 0, 0) when length == 2 => [0, 0],
            (0x00, 5, <= 127, 0) when length == 0 => [],
            (0x80, 8, 0, 0) when length == 1 => [configured],
            (0x00, 9, <= 1, 0) when length == 0 => SetConfiguration((byte)value),
            _ => null
        };
        if (data is null) return new(Stall, [], 0);
        var input = data[..Math.Min(length, data.Length)];
        return new(0, input, input.Length);
    }

    byte[] SetConfiguration(byte value)
    {
        configured = value;
        return [];
    }
}
