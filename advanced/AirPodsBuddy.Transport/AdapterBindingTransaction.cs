using System.Text.Json;

namespace AirPodsBuddy.Transport;

public interface IAdapterBindingBackend
{
    AdapterDriverBinding.Snapshot Read(string instance);
    bool Bind(AdapterDriverBinding.Snapshot expected, string inf, Guid targetClass,
        string? description, ulong? version);
}

// The owner supplies an administrator-only local directory. The journal contains
// private device identifiers and must never be copied into product diagnostics.
public sealed class AdapterBindingTransaction(string directory, IAdapterBindingBackend backend)
{
    public static readonly Guid UsbDeviceClass = new("88bae032-5a81-49f0-bc3d-a4ff138216d6");
    public sealed record Journal(int Schema, string Phase, AdapterDriverBinding.Snapshot Original);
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
        if (!File.Exists(JournalPath)) return false;
        if (new FileInfo(JournalPath).Length > 16384) throw new InvalidDataException("Recovery journal is too large");
        var journal = JsonSerializer.Deserialize<Journal>(File.ReadAllText(JournalPath))
            ?? throw new InvalidDataException("Recovery journal is empty");
        if (journal.Schema != 1 || journal.Original is null
            || journal.Phase is not ("prepared" or "bound" or "restart-required" or "restoring"))
            throw new InvalidDataException("Recovery journal schema is unsupported");
        AdapterDriverBinding.Validate(journal.Original.Instance, journal.Original.Inf);
        if (!journal.Original.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase)
            || !journal.Original.Started || journal.Original.Problem != 0
            || string.IsNullOrWhiteSpace(journal.Original.Description))
            throw new InvalidDataException("Recovery baseline is not a Bluetooth USB radio");
        return Restore(journal);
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
    public bool Bind(AdapterDriverBinding.Snapshot expected, string inf, Guid targetClass, string? description, ulong? version)
    {
        if (Read(expected.Instance) != expected) throw new InvalidOperationException("Driver changed since snapshot");
        return AdapterDriverBinding.Install(expected.Instance, inf, targetClass, expected.Class, description, version);
    }
}
