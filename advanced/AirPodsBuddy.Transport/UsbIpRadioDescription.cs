using System.Buffers.Binary;
using System.Text;

namespace AirPodsBuddy.Transport;

public static class UsbIpRadioDescription
{
    public static (byte[] Device, byte[] Interfaces) Create(
        ReadOnlySpan<byte> device, ReadOnlySpan<byte> configuration, byte winUsbSpeed) =>
        Create(device, configuration, winUsbSpeed, "bluetooth", 1, requireBluetooth: true);

    internal static (byte[] Device, byte[] Interfaces) CreateMicrophone(
        ReadOnlySpan<byte> device, ReadOnlySpan<byte> configuration, bool highSpeed = false) =>
        Create(device, configuration, highSpeed ? (byte)3 : (byte)1, "microphone", 2, requireBluetooth: false);

    internal static (byte[] Device, byte[] Interfaces) CreateEnumerationControl(
        ReadOnlySpan<byte> device, ReadOnlySpan<byte> configuration) =>
        Create(device, configuration, 1, "enumeration-control", 2, requireBluetooth: false);

    static (byte[] Device, byte[] Interfaces) Create(ReadOnlySpan<byte> device,
        ReadOnlySpan<byte> configuration, byte winUsbSpeed, string kind, byte address, bool requireBluetooth)
    {
        if (device.Length != 18 || device[0] != 18 || device[1] != 1 || device[17] != 1)
            throw new InvalidDataException("Expected a USB device with one configuration");
        if (configuration.Length < 9 || configuration[0] != 9 || configuration[1] != 2
            || U16(configuration[2..]) != configuration.Length || configuration[4] == 0
            || configuration[5] == 0)
            throw new InvalidDataException("Invalid USB configuration descriptor");

        // WinUSB groups full/low and high/super. Restrict this path to USB 2
        // Bluetooth devices so the USB/IP speed field can be mapped correctly.
        if (U16(device[2..]) > 0x0210 || winUsbSpeed is not (1 or 3))
            throw new InvalidDataException("Unsupported USB device speed");

        var interfaces = new SortedDictionary<byte, byte[]>();
        bool hasBluetoothHci = false;
        for (int offset = 9; offset < configuration.Length;)
        {
            var remaining = configuration[offset..];
            int length = remaining[0];
            if (length < 2 || length > remaining.Length)
                throw new InvalidDataException("Invalid nested USB descriptor length");
            if (remaining[1] == 4)
            {
                if (length < 9) throw new InvalidDataException("Truncated USB interface descriptor");
                if (remaining[3] == 0)
                {
                    byte[] entry = [remaining[5], remaining[6], remaining[7], 0];
                    if (!interfaces.TryAdd(remaining[2], entry))
                        throw new InvalidDataException("Duplicate default USB interface");
                    hasBluetoothHci |= entry[0] == 0xe0 && entry[1] == 1 && entry[2] == 1;
                }
            }
            offset += length;
        }
        if ((requireBluetooth && !hasBluetoothHci) || interfaces.Count != configuration[4])
            throw new InvalidDataException("Configuration does not describe the expected USB interfaces");

        byte[] export = new byte[312];
        // These are synthetic, server-local identifiers. Never export the
        // physical Windows instance path, which may contain a serial number.
        Encoding.ASCII.GetBytes($"/local/{kind}/1-{address}").CopyTo(export, 0);
        Encoding.ASCII.GetBytes($"1-{address}").CopyTo(export, 256);
        BinaryPrimitives.WriteUInt32BigEndian(export.AsSpan(288), 1);
        BinaryPrimitives.WriteUInt32BigEndian(export.AsSpan(292), address);
        BinaryPrimitives.WriteUInt32BigEndian(export.AsSpan(296), winUsbSpeed == 3 ? 3u : 2u);
        for (int i = 0; i < 3; i++)
            BinaryPrimitives.WriteUInt16BigEndian(export.AsSpan(300 + i * 2), U16(device[(8 + i * 2)..]));
        device.Slice(4, 3).CopyTo(export.AsSpan(306));
        export[309] = configuration[5];
        export[310] = device[17];
        export[311] = configuration[4];
        return (export, interfaces.Values.SelectMany(entry => entry).ToArray());
    }

    static ushort U16(ReadOnlySpan<byte> value) => BinaryPrimitives.ReadUInt16LittleEndian(value);
}
