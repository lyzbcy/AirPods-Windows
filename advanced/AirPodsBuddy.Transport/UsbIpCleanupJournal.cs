using System.Globalization;
using System.Text;

namespace AirPodsBuddy.Transport;

// The owner supplies an administrator-protected directory. Keep the old
// radio record readable and use a separate record for the microphone.
public sealed class UsbIpCleanupJournal(string directory)
{
    static readonly UsbIpExportKind[] cleanupOrder = [UsbIpExportKind.Microphone, UsbIpExportKind.Radio];

    string Entry(UsbIpExportKind kind) => Path.Combine(directory, kind switch
    {
        UsbIpExportKind.Radio => "virtual-export.txt",
        UsbIpExportKind.Microphone => "virtual-microphone.txt",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    });

    public bool Pending => cleanupOrder.Any(PendingFor);
    public bool PendingFor(UsbIpExportKind kind) => File.Exists(Entry(kind));

    public void Record(int tcpPort, UsbIpExportKind kind)
    {
        if (tcpPort is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(tcpPort));
        using var file = new FileStream(Entry(kind), FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 4096, FileOptions.WriteThrough);
        file.Write(Encoding.ASCII.GetBytes(tcpPort.ToString(CultureInfo.InvariantCulture)));
        file.Flush(true);
    }

    public async Task RecoverAsync(Func<int, UsbIpExportKind, CancellationToken, Task> detach, CancellationToken cancellation)
    {
        Exception? failure = null;
        foreach (var kind in cleanupOrder)
        {
            try
            {
                await RecoverOneAsync(kind, detach, cancellation);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException)
            {
                failure ??= e;
            }
        }
        if (failure is not null) throw new IOException("USB/IP cleanup did not finish", failure);
    }

    public async Task RecoverOneAsync(UsbIpExportKind kind, Func<int, UsbIpExportKind, CancellationToken, Task> detach,
        CancellationToken cancellation)
    {
        string path = Entry(kind);
        if (!File.Exists(path)) return;
        if (new FileInfo(path).Length > 5 ||
            !int.TryParse(File.ReadAllText(path), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1024 or > 65535)
            throw new InvalidDataException("Invalid protected USB/IP cleanup record");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        await detach(port, kind, timeout.Token);
        File.Delete(path);
    }
}
