using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Win32;
using AirPodsBuddy.Transport;

[SupportedOSPlatform("windows")]
sealed class InstalledUsbIpClient : IDisposable
{
    // CLI binary in the pinned, signed x64 0.9.8.1 installer.
    const string CliHash = "817DA219FA153B4B37C3BC1AA8FCC63F33E046188C57CC3DD2C60A6EF0883C56";
    readonly FileStream executable;
    readonly string path;

    InstalledUsbIpClient(string path, FileStream executable)
    {
        this.path = path;
        this.executable = executable;
    }

    public static InstalledUsbIpClient Open()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (root is not null)
            foreach (string key in root.GetSubKeyNames())
            {
                using var entry = root.OpenSubKey(key);
                if (entry?.GetValue("DisplayName") as string != "USBip 0.9.8.1" ||
                    entry.GetValue("DisplayVersion") as string != "0.9.8.1" ||
                    entry.GetValue("InstallLocation") is not string directory ||
                    !Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal))
                    continue;
                paths.Add(Path.Combine(directory, "usbip.exe"));
            }
        if (paths.Count != 1) throw new IOException("Exactly one pinned USB/IP installation is required");
        string path = paths.Single();
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(file)) != CliHash)
                throw new IOException("Installed USB/IP client hash does not match the pinned x64 release");
            return new InstalledUsbIpClient(path, file);
        }
        catch { file.Dispose(); throw; }
    }

    public async Task<int> AttachAsync(int tcpPort, CancellationToken cancellation, UsbIpExportKind kind = UsbIpExportKind.Radio)
    {
        string output = await RunAsync(cancellation, "--tcp-port", Decimal(tcpPort), "attach",
            "--remote", "127.0.0.1", "--bus-id", UsbIpPortListing.BusId(kind), "--once", "--terse");
        if (!int.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < 1 or > 255)
            throw new IOException("USB/IP did not return an exact virtual port");
        return port;
    }

    public async Task DetachAsync(int port, CancellationToken cancellation) =>
        _ = await RunAsync(cancellation, "detach", "--port", Decimal(port));

    public async Task DetachExportAsync(int tcpPort, UsbIpExportKind kind, CancellationToken cancellation)
    {
        string listing = await RunAsync(cancellation, "port");
        int? attached = UsbIpPortListing.FindLoopback(listing, tcpPort, kind);
        if (attached is int port) await DetachAsync(port, cancellation);
        if (UsbIpPortListing.FindLoopback(await RunAsync(cancellation, "port"), tcpPort, kind) is not null)
            throw new IOException("Expected USB/IP export is still attached");
    }

    public async Task CheckAsync(CancellationToken cancellation)
    {
        if ((await RunAsync(cancellation, "--version")).Trim() != "0.9.8.1")
            throw new IOException("USB/IP did not report the pinned version");
    }

    async Task<string> RunAsync(CancellationToken cancellation, params string[] arguments)
    {
        cancellation.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(path)
        {
            WorkingDirectory = Path.GetDirectoryName(path)!,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start USB/IP client");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(cancellation); }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            throw;
        }
        string result = await output;
        _ = await errors;
        if (process.ExitCode != 0) throw new IOException($"USB/IP client {arguments[0]} exited with code {process.ExitCode}");
        return result;
    }

    static string Decimal(int value) => value.ToString(CultureInfo.InvariantCulture);
    public void Dispose() => executable.Dispose();
}
