using System.Text.Json;

namespace AirPodsBuddy.Transport;

public interface IAdapterBindingBackend
{
    AdapterDriverBinding.Snapshot Read(string instance);
    AdapterDriverBinding.Compatibility CheckWinUsbCompatibility(string instance);
    bool Bind(AdapterDriverBinding.Snapshot expected, string inf, Guid targetClass,
        string? description, ulong? version);
}

// The owner supplies an administrator-only local directory. The journal contains
// private device identifiers and must never be copied into product diagnostics.
public sealed class AdapterBindingTransaction(string directory, IAdapterBindingBackend backend)
{
    public static readonly Guid UsbDeviceClass = new("88bae032-5a81-49f0-bc3d-a4ff138216d6");
    public sealed record Journal(int Schema, string Phase, AdapterDriverBinding.Snapshot Original);
    public sealed record RecoveryStatus(bool Pending, string? Phase, string State, string? Service,
        bool? Started, uint? Problem);
    string JournalPath => Path.Combine(directory, "adapter-recovery.json");

    FileStream Lock()
    {
        Directory.CreateDirectory(directory);
        return new FileStream(Path.Combine(directory, "adapter-recovery.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    void Save(Journal journal)
    {
        string temporary = JournalPath + ".new";
        using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None,
            4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(file, journal);
            file.Flush(true);
        }
        File.Move(temporary, JournalPath, true);
    }

    public bool TakeOver(string instance)
    {
        using var lease = Lock();
        if (File.Exists(JournalPath)) throw new InvalidOperationException("Recover the previous adapter transaction first");
        var original = backend.Read(instance);
        AdapterDriverBinding.Validate(original.Instance, original.Inf);
        if (!string.Equals(original.Instance, instance, StringComparison.OrdinalIgnoreCase)
            || !original.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase)
            || !original.Started || original.Problem != 0
            || string.IsNullOrWhiteSpace(original.Description))
            throw new InvalidOperationException("Only the exact Bluetooth USB radio can be taken over");
        if (backend.CheckWinUsbCompatibility(instance) != AdapterDriverBinding.Compatibility.Compatible)
            throw new InvalidOperationException("The selected radio has no confirmed compatible in-box WinUSB driver");
        var journal = new Journal(1, "prepared", original);
        Save(journal); // durable baseline precedes the first device mutation
        try
        {
            bool reboot = backend.Bind(original, "winusb.inf", UsbDeviceClass, null, null);
            var current = backend.Read(instance);
            if (!current.Service.Equals("WinUSB", StringComparison.OrdinalIgnoreCase)
                || !current.Started || current.Problem != 0
                || current.Class != UsbDeviceClass || !SameInstance(current, original))
                throw new InvalidOperationException("WinUSB binding was not confirmed");
            Save(journal with { Phase = reboot ? "restart-required" : "bound" });
            return reboot;
        }
        catch (Exception operation)
        {
            try { Restore(journal); }
            catch (Exception recovery) { throw new AggregateException("Binding and recovery failed; keep the recovery journal", operation, recovery); }
            throw;
        }
    }

    public bool Recover()
    {
        using var lease = Lock();
        return ReadJournal() is { } journal && Restore(journal);
    }

    // Status is a read-only snapshot. The atomic journal replacement yields
    // either version of the journal while another process is binding.
    public RecoveryStatus Inspect() => Inspect(ReadJournal());

    public RecoveryStatus ConfirmRestored()
    {
        using var lease = Lock();
        var status = Inspect(ReadJournal());
        if (status.State != "original-driver-started") return status;
        File.Delete(JournalPath);
        return status with { Pending = false, Phase = null };
    }

    RecoveryStatus Inspect(Journal? journal)
    {
        if (journal is null) return new(false, null, "no-journal", null, null, null);
        try
        {
            var current = backend.Read(journal.Original.Instance);
            if (!SameInstance(current, journal.Original))
                return new(true, journal.Phase, "device-mismatch", null, null, null);
            string state = current == journal.Original ? "original-driver-started"
                : (current with { Started = journal.Original.Started, Problem = journal.Original.Problem }) == journal.Original
                    ? "original-driver-not-healthy"
                : current.Service.Equals("WinUSB", StringComparison.OrdinalIgnoreCase) ? "winusb-bound"
                : "original-driver-not-confirmed";
            return new(true, journal.Phase, state, current.Service, current.Started, current.Problem);
        }
        catch (AdapterDriverBinding.RadioNotPresentException)
        {
            return new(true, journal.Phase, "radio-not-present", null, null, null);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or FormatException)
        {
            return new(true, journal.Phase, "radio-state-unavailable", null, null, null);
        }
    }

    Journal? ReadJournal()
    {
        using var file = OpenJournal();
        if (file is null) return null;
        if (file.Length > 16384) throw new InvalidDataException("Recovery journal is too large");
        var journal = JsonSerializer.Deserialize<Journal>(file)
            ?? throw new InvalidDataException("Recovery journal is empty");
        if (journal.Schema != 1 || journal.Original is null
            || journal.Phase is not ("prepared" or "bound" or "restart-required" or "restoring"))
            throw new InvalidDataException("Recovery journal schema is unsupported");
        AdapterDriverBinding.Validate(journal.Original.Instance, journal.Original.Inf);
        if (!journal.Original.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase)
            || !journal.Original.Started || journal.Original.Problem != 0
            || string.IsNullOrWhiteSpace(journal.Original.Description))
            throw new InvalidDataException("Recovery baseline is not a Bluetooth USB radio");
        return journal;
    }

    FileStream? OpenJournal()
    {
        try { return new FileStream(JournalPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    bool Restore(Journal journal)
    {
        var original = journal.Original;
        var current = backend.Read(original.Instance);
        if (!SameInstance(current, original)) throw new InvalidOperationException("Recovery instance changed");
        bool reboot = false;
        if (current != original)
        {
            Save(journal with { Phase = "restoring" });
            reboot = backend.Bind(current, original.Inf, original.Class, original.Description, original.Version);
        }
        if (backend.Read(original.Instance) != original)
            throw new InvalidOperationException("Original driver has not been restored; recovery journal retained");
        // A reboot-requesting installation is not yet a completed restoration.
        if (reboot) throw new InvalidOperationException("Restoration requires restart; recovery journal retained");
        File.Delete(JournalPath);
        return true;
    }

    static bool SameInstance(AdapterDriverBinding.Snapshot a, AdapterDriverBinding.Snapshot b) =>
        string.Equals(a.Instance, b.Instance, StringComparison.OrdinalIgnoreCase);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class WindowsAdapterBindingBackend : IAdapterBindingBackend
{
    public AdapterDriverBinding.Snapshot Read(string instance) => AdapterDriverBinding.Read(instance);
    public AdapterDriverBinding.Compatibility CheckWinUsbCompatibility(string instance) =>
        AdapterDriverBinding.ProbeInBoxWinUsb(instance);
    public bool Bind(AdapterDriverBinding.Snapshot expected, string inf, Guid targetClass, string? description, ulong? version)
    {
        if (Read(expected.Instance) != expected) throw new InvalidOperationException("Driver changed since snapshot");
        if (inf.Equals("winusb.inf", StringComparison.OrdinalIgnoreCase))
        {
            if (CheckWinUsbCompatibility(expected.Instance) != AdapterDriverBinding.Compatibility.Compatible)
                throw new InvalidOperationException("WinUSB compatibility is no longer confirmed");
            if (Read(expected.Instance) != expected) throw new InvalidOperationException("Driver changed during compatibility check");
        }
        return AdapterDriverBinding.Install(expected.Instance, inf, targetClass, expected.Class, description, version);
    }
}
