using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AirPodsBuddy.Transport;

// USB/IP operation headers and device layout follow the Linux kernel protocol.
// A caller supplies the selected radio's descriptor and transfer backend. The
// listener is local-only; no discovery or automatic adapter selection happens here.
public sealed class UsbIpExportServer
{
    readonly byte[] descriptor;
    readonly byte[] interfaces;
    readonly string busId;
    readonly uint deviceId;
    readonly IUsbTransferDevice? device;
    readonly Func<IUsbTransferDevice>? openImport;
    readonly Action<int>? onIsoInputSent;
    readonly TcpListener listener = new(IPAddress.Loopback, 0);
    int imported;
    bool started;
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

    public UsbIpExportServer(byte[] descriptor, byte[] interfaces, IUsbTransferDevice device, Action<int>? onIsoInputSent = null)
        : this(descriptor, interfaces, onIsoInputSent) => this.device = device;

    public UsbIpExportServer(byte[] descriptor, byte[] interfaces, Func<IUsbTransferDevice> openImport, Action<int>? onIsoInputSent = null)
        : this(descriptor, interfaces, onIsoInputSent) => this.openImport = openImport;

    UsbIpExportServer(byte[] descriptor, byte[] interfaces, Action<int>? onIsoInputSent)
    {
        if (descriptor.Length != 312 || interfaces.Length != descriptor[311] * 4)
            throw new ArgumentException("Invalid USB/IP device description");
        var bus = descriptor.AsSpan(256, 32);
        int end = bus.IndexOf((byte)0);
        if (end <= 0 || bus[..end].ToArray().Any(b => b < 33 || b > 126))
            throw new ArgumentException("Invalid USB/IP bus identifier");
        uint number = UsbIpWire.U32(descriptor, 288), address = UsbIpWire.U32(descriptor, 292);
        if (number > 65535 || address > 65535 || number == 0 || address == 0)
            throw new ArgumentException("Invalid USB/IP device identifier");
        this.descriptor = (byte[])descriptor.Clone();
        this.interfaces = (byte[])interfaces.Clone();
        this.onIsoInputSent = onIsoInputSent;
        deviceId = number << 16 | address;
        busId = Encoding.ASCII.GetString(bus[..end]);
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        if (started) throw new InvalidOperationException("Server cannot be reused");
        started = true;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        listener.Start();
        var clients = new List<Task>();
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(cancellation);
                clients.RemoveAll(task => task.IsCompletedSuccessfully);
                if (clients.Count >= 8) { client.Dispose(); continue; }
                clients.Add(ServeAsync(client, lifetime.Token));
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            listener.Stop();
            lifetime.Cancel();
            await Task.WhenAll(clients);
        }
    }

    async Task ServeAsync(TcpClient client, CancellationToken cancellation)
    {
        using (client)
        using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
        {
            handshake.CancelAfter(TimeSpan.FromSeconds(5));
            var stream = client.GetStream();
            bool ownsDevice = false;
            IUsbTransferDevice? backend = null;
            try
            {
                var header = new byte[8];
                await stream.ReadExactlyAsync(header, handshake.Token);
                ushort version = BinaryPrimitives.ReadUInt16BigEndian(header);
                ushort operation = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
                if (version != 0x0111 || UsbIpWire.U32(header, 4) != 0) return;
                if (operation == 0x8005)
                {
                    byte[] response = new byte[12 + descriptor.Length + interfaces.Length];
                    ReplyHeader(response, 5, 0);
                    BinaryPrimitives.WriteUInt32BigEndian(response.AsSpan(8), 1);
                    descriptor.CopyTo(response, 12);
                    interfaces.CopyTo(response, 12 + descriptor.Length);
                    await stream.WriteAsync(response, handshake.Token);
                    return;
                }
                if (operation != 0x8003) return;
                byte[] requestedBus = new byte[32];
                await stream.ReadExactlyAsync(requestedBus, handshake.Token);
                int end = Array.IndexOf(requestedBus, (byte)0);
                bool matches = end > 0 && Encoding.ASCII.GetString(requestedBus, 0, end) == busId;
                ownsDevice = matches && Interlocked.CompareExchange(ref imported, 1, 0) == 0;
                if (ownsDevice)
                {
                    try { backend = openImport is null ? device : openImport(); }
                    catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
                }
                byte[] reply = new byte[backend is not null ? 320 : 8];
                ReplyHeader(reply, 3, backend is not null ? 0u : 1u);
                if (backend is not null) descriptor.CopyTo(reply, 8);
                await stream.WriteAsync(reply, handshake.Token);
                if (backend is not null)
                {
                    var session = new UsbIpTransferSession(backend, deviceId, onIsoInputSent: onIsoInputSent);
                    await session.RunAsync(stream, cancellation);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
            finally
            {
                if (ownsDevice)
                {
                    try
                    {
                        if (openImport is not null && backend is IDisposable owned) owned.Dispose();
                        else if (backend is WinUsbRadio radio) radio.InvalidateTargetLink();
                    }
                    finally { Volatile.Write(ref imported, 0); }
                }
            }
        }
    }

    static void ReplyHeader(Span<byte> buffer, ushort operation, uint status)
    {
        BinaryPrimitives.WriteUInt16BigEndian(buffer, 0x0111);
        BinaryPrimitives.WriteUInt16BigEndian(buffer[2..], operation);
        BinaryPrimitives.WriteUInt32BigEndian(buffer[4..], status);
    }
}
