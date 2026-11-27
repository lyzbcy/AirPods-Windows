using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AirPodsBuddy.Transport;

// Opens only a caller-selected, already WinUSB-bound Bluetooth HCI interface.
// Binding/restoring the physical adapter is owned by the setup transaction.
public sealed class WinUsbRadio : IUsbTransferDevice, IDisposable
{
    readonly SafeFileHandle file;
    readonly IntPtr usb;
    readonly HashSet<byte> pipes = [];
    readonly List<byte> bulkPipes = [];
    readonly List<byte> interruptInputs = [];
    readonly byte? eventPipe;
    readonly HciTargetLink? targetLink;
    readonly object gate = new();
    readonly CancellationTokenSource lifetime = new();
    int active;
    bool disposed;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct InterfaceDescriptor
    {
        public byte Length, Type, Number, Alternate, Endpoints, Class, Subclass, Protocol, String;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PipeInfo { public int Type; public byte Id; public ushort PacketSize; public byte Interval; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct Setup { public byte Type, Request; public ushort Value, Index, Length; }
    [StructLayout(LayoutKind.Sequential)]
    struct Overlap { public IntPtr Internal, InternalHigh; public uint Offset, OffsetHigh; public IntPtr Event; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_Initialize(SafeFileHandle file, out IntPtr handle);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_QueryInterfaceSettings(IntPtr usb, byte alternate, out InterfaceDescriptor descriptor);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_QueryPipe(IntPtr usb, byte alternate, byte index, out PipeInfo pipe);
    [DllImport("winusb.dll")] static extern bool WinUsb_Free(IntPtr usb);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_GetDescriptor(IntPtr usb, byte type, byte index, ushort language, [Out] byte[] buffer, uint length, out uint transferred);
    [DllImport("winusb.dll", SetLastError = true)]
    static extern bool WinUsb_QueryDeviceInformation(IntPtr usb, uint type, ref uint length, out byte speed);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_ReadPipe(IntPtr usb, byte pipe, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_WritePipe(IntPtr usb, byte pipe, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_ControlTransfer(IntPtr usb, Setup setup, IntPtr buffer, uint length, out uint transferred, IntPtr overlapped);
    [DllImport("winusb.dll", SetLastError = true)] static extern bool WinUsb_GetOverlappedResult(IntPtr usb, IntPtr overlapped, out uint transferred, bool wait);

    public WinUsbRadio(string interfacePath, HciTargetLink? targetLink = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!interfacePath.StartsWith(@"\\?\usb#", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Expected an exact USB device interface path");
        this.targetLink = targetLink;
        file = CreateFileW(interfacePath, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
        if (file.IsInvalid) { file.Dispose(); throw new Win32Exception(); }
        try
        {
            if (!WinUsb_Initialize(file, out usb)) throw new Win32Exception();
            if (!WinUsb_QueryInterfaceSettings(usb, 0, out var descriptor)) throw new Win32Exception();
            if (descriptor.Class != 0xe0 || descriptor.Subclass != 1 || descriptor.Protocol != 1)
                throw new InvalidDataException("Selected interface is not Bluetooth HCI");
            for (byte i = 0; i < descriptor.Endpoints; i++)
            {
                if (!WinUsb_QueryPipe(usb, 0, i, out var pipe)) throw new Win32Exception();
                if (pipe.Type is 2 or 3) pipes.Add(pipe.Id);
                if (pipe.Type == 2) bulkPipes.Add(pipe.Id);
                if (pipe.Type == 3 && (pipe.Id & 0x80) != 0) interruptInputs.Add(pipe.Id);
                if (targetLink is not null && pipe.Type == 3 && (pipe.Id & 0x80) != 0)
                {
                    if (eventPipe is not null) throw new InvalidDataException("Ambiguous Bluetooth event pipe");
                    eventPipe = pipe.Id;
                }
            }
            if (targetLink is not null && eventPipe is null)
                throw new InvalidDataException("Bluetooth event pipe is missing");
        }
        catch { if (usb != IntPtr.Zero) WinUsb_Free(usb); file.Dispose(); throw; }
    }

    internal void InvalidateTargetLink() => targetLink?.Invalidate();

    public HciUsbEndpoints ReadHciEndpoints()
    {
        byte[] output = bulkPipes.Where(pipe => (pipe & 0x80) == 0).ToArray();
        byte[] input = bulkPipes.Where(pipe => (pipe & 0x80) != 0).ToArray();
        if (output.Length != 1 || input.Length != 1 || interruptInputs.Count != 1)
            throw new InvalidDataException("Expected one bulk endpoint in each direction and one interrupt input");
        return new HciUsbEndpoints((byte)(output[0] & 0x0f), (byte)(input[0] & 0x0f),
            (byte)(interruptInputs[0] & 0x0f));
    }

    public (byte[] Device, byte[] Interfaces) ReadExportDescription()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            byte[] device = ReadDescriptor(1, 18);
            // wTotalLength is 16-bit. WinUSB may reject buffers that cannot
            // hold the whole configuration, so read it once at its upper bound.
            byte[] configuration = ReadDescriptor(2, ushort.MaxValue);
            uint speedLength = 1;
            if (!WinUsb_QueryDeviceInformation(usb, 1, ref speedLength, out byte speed))
                throw new Win32Exception();
            if (speedLength != 1) throw new InvalidDataException("Invalid WinUSB speed response");
            return UsbIpRadioDescription.Create(device, configuration, speed);
        }
    }

    byte[] ReadDescriptor(byte type, int length)
    {
        byte[] buffer = new byte[length];
        if (!WinUsb_GetDescriptor(usb, type, 0, 0, buffer, (uint)length, out uint actual))
            throw new Win32Exception();
        if (actual > length) throw new InvalidDataException("Invalid USB descriptor length");
        return buffer[..(int)actual];
    }

    public Task<UsbCompletion> TransferAsync(UsbRequest request, CancellationToken cancellation)
    {
        Validate(request);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            active++;
        }
        // The handle stays alive until this task has drained its exact overlapped IO.
        return Task.Run(() =>
        {
            try
            {
                using var combined = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
                return Transfer(request, combined.Token);
            }
            finally { lock (gate) { active--; Monitor.PulseAll(gate); } }
        });
    }

    public static void Validate(UsbRequest request)
    {
        if (request.Length < 0 || request.Length > UsbIpWire.MaxTransfer || request.Endpoint > 15 || request.Packets > 0)
            throw new InvalidDataException("Unsupported USB request");
        if (request.Setup.Length != 8 || (!request.Input && request.Payload.Length != request.Length))
            throw new InvalidDataException("Incomplete USB transfer buffers");
        if (request.Endpoint == 0 && (request.Length > 4096 ||
            BinaryPrimitives.ReadUInt16LittleEndian(request.Setup.AsSpan(6)) != request.Length ||
            request.Length > 0 && ((request.Setup[0] & 0x80) != 0) != request.Input))
            throw new InvalidDataException("Control setup does not match the transfer");
    }

    UsbCompletion Transfer(UsbRequest request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        byte pipe = (byte)(request.Endpoint | (request.Input ? 0x80 : 0));
        if (request.Endpoint != 0 && !pipes.Contains(pipe)) return new(-32, [], 0);
        byte[] buffer = request.Input ? new byte[request.Length] : request.Payload;
        var pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        using var done = new EventWaitHandle(false, EventResetMode.ManualReset);
        IntPtr overlap = Marshal.AllocHGlobal(Marshal.SizeOf<Overlap>());
        try
        {
            Marshal.StructureToPtr(new Overlap { Event = done.SafeWaitHandle.DangerousGetHandle() }, overlap, false);
            uint count;
            bool success;
            if (request.Endpoint == 0)
            {
                var setup = new Setup { Type = request.Setup[0], Request = request.Setup[1],
                    Value = BinaryPrimitives.ReadUInt16LittleEndian(request.Setup.AsSpan(2)),
                    Index = BinaryPrimitives.ReadUInt16LittleEndian(request.Setup.AsSpan(4)), Length = (ushort)request.Length };
                success = WinUsb_ControlTransfer(usb, setup, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out count, overlap);
            }
            else success = request.Input
                ? WinUsb_ReadPipe(usb, pipe, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out count, overlap)
                : WinUsb_WritePipe(usb, pipe, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out count, overlap);
            int error = success ? 0 : Marshal.GetLastWin32Error();
            if (success || error == 997)
            {
                // Register after issuing IO. An already-cancelled token immediately
                // cancels this operation, including cancellation during submission.
                using var registration = cancellation.Register(() => CancelIoEx(file, overlap));
                success = WinUsb_GetOverlappedResult(usb, overlap, out count, true);
                error = success ? 0 : Marshal.GetLastWin32Error();
            }
            if (!success)
            {
                // Idle event reads can time out or be unlinked while the
                // radio link is healthy. Discard the lease on device errors.
                if (pipe == eventPipe && error is not (121 or 995))
                    InvalidateTargetLink();
                cancellation.ThrowIfCancellationRequested();
                return new(error == 121 ? -110 : error == 995 ? -104 : -5, [], 0);
            }
            if (count > buffer.Length) throw new InvalidDataException("WinUSB returned an invalid transfer length");
            if (pipe == eventPipe && count > 0)
                targetLink?.Observe(buffer.AsSpan(0, (int)count));
            cancellation.ThrowIfCancellationRequested();
            return new(0, request.Input ? buffer[..(int)count] : [], (int)count);
        }
        finally { Marshal.FreeHGlobal(overlap); pinned.Free(); }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            CancelIoEx(file, IntPtr.Zero);
            while (active != 0) Monitor.Wait(gate);
            InvalidateTargetLink();
            WinUsb_Free(usb);
            file.Dispose();
            lifetime.Dispose();
        }
    }
}
