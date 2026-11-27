using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using AirPodsBuddy.Transport;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static class RecoveryOwner
{
    // Fixed protected location; web content and command-line callers cannot
    // select a different journal or inject another device into this owner.
    public static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AirPodsBuddy-DriverRecovery");

    public static void RequireProtectedDirectory(bool create = true)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new UnauthorizedAccessException("Driver recovery requires an elevated administrator");
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var security = new DirectorySecurity();
        security.SetOwner(admins);
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { admins, system })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
        var directory = new DirectoryInfo(DirectoryPath);
        if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Recovery directory cannot be a reparse point");
        if (!directory.Exists)
        {
            if (!create) throw new DirectoryNotFoundException("Recovery directory is unavailable");
            directory.Create(security);
        }
        directory.Refresh();
        if ((directory.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Recovery directory cannot be a reparse point");
        var actual = directory.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var owner = actual.GetOwner(typeof(SecurityIdentifier));
        if (!admins.Equals(owner) && !system.Equals(owner))
            throw new UnauthorizedAccessException("Recovery directory has an untrusted owner");
        if (!actual.AreAccessRulesProtected)
            throw new UnauthorizedAccessException("Recovery directory must not inherit writable permissions");
        foreach (FileSystemAccessRule rule in actual.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow
                && !rule.IdentityReference.Equals(admins) && !rule.IdentityReference.Equals(system))
                throw new UnauthorizedAccessException("Recovery directory permits an untrusted principal");
        // Child entries must be ordinary objects with the same protected trust
        // boundary. Never follow a user-created journal link or lock-file link.
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is not FileInfo file || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Unexpected recovery directory entry");
            var acl = file.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            var fileOwner = acl.GetOwner(typeof(SecurityIdentifier));
            if (!admins.Equals(fileOwner) && !system.Equals(fileOwner))
                throw new UnauthorizedAccessException("Recovery file has an untrusted owner");
            foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow
                    && !rule.IdentityReference.Equals(admins) && !rule.IdentityReference.Equals(system))
                    throw new UnauthorizedAccessException("Recovery file permits an untrusted principal");
        }
    }

    public static FileStream AcquireRadioLease() => new(Path.Combine(DirectoryPath, "radio-session.lock"),
        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    public static string ConfirmRestored()
    {
        RequireProtectedDirectory();
        using var lease = AcquireRadioLease();
        if (HasVirtualJournal) return "virtual-cleanup-pending";
        return new AdapterBindingTransaction(DirectoryPath, new WindowsAdapterBindingBackend()).ConfirmRestored().State;
    }

    public static bool Recover()
    {
        RequireProtectedDirectory();
        using var lease = AcquireRadioLease();
        try
        {
            RecoverVirtualAsync(CancellationToken.None).GetAwaiter().GetResult();
        }
        catch
        {
            // The physical journal must still be processed when virtual cleanup fails.
            new AdapterBindingTransaction(DirectoryPath, new WindowsAdapterBindingBackend()).Recover();
            throw;
        }
        return new AdapterBindingTransaction(DirectoryPath, new WindowsAdapterBindingBackend()).Recover();
    }

    static UsbIpCleanupJournal VirtualJournal => new(DirectoryPath);

    public static bool HasVirtualJournal => VirtualJournal.Pending;

    public static void RecordVirtualExport(int tcpPort, UsbIpExportKind kind = UsbIpExportKind.Radio)
    {
        RequireProtectedDirectory();
        VirtualJournal.Record(tcpPort, kind);
    }

    public static async Task RecoverVirtualAsync(CancellationToken cancellation, InstalledUsbIpClient? existing = null)
    {
        if (!HasVirtualJournal) return;
        using var owned = existing is null ? InstalledUsbIpClient.Open() : null;
        await VirtualJournal.RecoverAsync((existing ?? owned!).DetachExportAsync, cancellation);
    }

    public static async Task RecoverMicrophoneOnlyAsync(InstalledUsbIpClient? existing = null)
    {
        RequireProtectedDirectory();
        if (!VirtualJournal.PendingFor(UsbIpExportKind.Microphone)) return;
        using var owned = existing is null ? InstalledUsbIpClient.Open() : null;
        await VirtualJournal.RecoverOneAsync(UsbIpExportKind.Microphone,
            (existing ?? owned!).DetachExportAsync, CancellationToken.None);
    }

    public static async Task<Process> StartWatcherAsync(bool microphoneOnly = false)
    {
        RequireProtectedDirectory();
        using var owner = Process.GetCurrentProcess();
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        start.ArgumentList.Add(microphoneOnly ? "watch-microphone" : "watch");
        start.ArgumentList.Add(owner.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add(owner.StartTime.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var watcher = Process.Start(start) ?? throw new IOException("Recovery watcher could not be started");
        try
        {
            string? ready = await watcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
            if (ready != "{\"operation\":\"watch\",\"ready\":true}" || watcher.HasExited)
                throw new IOException("Recovery watcher did not confirm readiness");
            return watcher;
        }
        catch
        {
            if (!watcher.HasExited) watcher.Kill();
            watcher.Dispose();
            throw;
        }
    }

    public static async Task WatchAsync(int parentId, long startTicks, bool microphoneOnly = false)
    {
        RequireProtectedDirectory();
        if (parentId == Environment.ProcessId) throw new ArgumentException("A recovery owner cannot watch itself");
        using var parent = Process.GetProcessById(parentId);
        // Open and retain the process handle before reporting readiness. PID reuse
        // cannot redirect this wait to another process after the parent exits.
        _ = parent.SafeHandle;
        if (parent.StartTime.ToUniversalTime().Ticks != startTicks
            || !string.Equals(parent.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Recovery parent identity changed");
        Console.WriteLine("{\"operation\":\"watch\",\"ready\":true}");
        await Console.Out.FlushAsync();
        await parent.WaitForExitAsync();
        // A crashing parent releases its transaction lock when Windows closes
        // its handles. A surviving normal owner restores before exiting.
        bool recovered;
        if (microphoneOnly)
        {
            await RecoverMicrophoneOnlyAsync();
            recovered = true;
        }
        else recovered = Recover();
        string result = System.Text.Json.JsonSerializer.Serialize(new { operation = "watch", recovered });
        // A real crashing owner closes its redirected pipe. Recovery must still
        // finish successfully rather than failing merely while printing a receipt.
        try { Console.WriteLine(result); } catch (IOException) { }
    }
}
