using System.Text.Json;
using AirPodsBuddy.Transport;

// No device identifier is printed or put in a process command line. No automatic
// radio discovery occurs. Recovery uses only the fixed administrator-owned journal.
if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
    throw new PlatformNotSupportedException("Windows x64 is required");
// Hardware-free watchdog acceptance mode. It deliberately does no driver work;
// the harness terminates this process to test the independently running watcher.
if (args.Length == 1 && args[0] == "watch-test-owner")
{
    RecoveryOwner.RequireProtectedDirectory();
    await Task.Delay(TimeSpan.FromSeconds(30));
    return;
}
if (args.Length == 1 && args[0] == "recover")
{
    Console.WriteLine(JsonSerializer.Serialize(new { operation = "recover", recovered = RecoveryOwner.Recover() }));
    return;
}
if (args.Length == 3 && args[0] == "watch" && int.TryParse(args[1], out int parentId)
    && long.TryParse(args[2], out long startTicks) && parentId > 0)
{
    await RecoveryOwner.WatchAsync(parentId, startTicks);
    return;
}
if (args.Length == 1 && args[0] is "binding-roundtrip" or "radio-probe" or "radio-export")
{
    string radio = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_RADIO")
        ?? throw new ArgumentException("An exact owner-selected USB radio is required");
    AdapterDriverBinding.Validate(radio, "winusb.inf");
    byte[]? target = null;
    if (args[0] == "radio-export")
    {
        string address = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_TARGET")
            ?? throw new ArgumentException("The exact target Bluetooth address is required");
        target = Convert.FromHexString(address);
        Array.Reverse(target); // Windows displays the address in reverse HCI wire order.
        _ = new HciTargetLink(target);
    }
    RecoveryOwner.RequireProtectedDirectory();
    if (File.Exists(Path.Combine(RecoveryOwner.DirectoryPath, "adapter-recovery.json")))
        throw new InvalidOperationException("Recover the previous adapter transaction first");
    using var watcher = await RecoveryOwner.StartWatcherAsync();
    var transaction = new AdapterBindingTransaction(RecoveryOwner.DirectoryPath, new WindowsAdapterBindingBackend());
    try
    {
        bool restartRequired = transaction.TakeOver(radio);
        Console.WriteLine(JsonSerializer.Serialize(new { operation = "binding-roundtrip", stage = "winusb-confirmed", restartRequired }));
        if (args[0] == "radio-probe")
        {
            if (restartRequired) throw new InvalidOperationException("Cannot probe a radio that requires restart");
            using var usb = new WinUsbRadio(UsbRadioInterface.Find(radio));
            var description = usb.ReadExportDescription();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                operation = "radio-probe", hciInterfaceOpen = true,
                exportDescriptionRead = true, interfaceCount = description.Interfaces.Length / 4
            }));
        }
        if (target is not null)
        {
            if (restartRequired) throw new InvalidOperationException("Cannot export a radio that requires restart");
            string path = UsbRadioInterface.Find(radio);
            (byte[] Device, byte[] Interfaces) description;
            using (var radioUsb = new WinUsbRadio(path))
            {
                description = radioUsb.ReadExportDescription();
                _ = radioUsb.ReadHciEndpoints();
            }
            var export = new UsbIpExportServer(description.Device, description.Interfaces, () =>
            {
                var usb = new WinUsbRadio(path);
                try { return new HciUsbBridge(usb, usb.ReadHciEndpoints(), new HciTargetLink(target)); }
                catch { usb.Dispose(); throw; }
            });
            using var duration = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var serving = export.RunAsync(duration.Token);
            if (serving.IsCompleted) await serving;
            Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-export", port = export.Port, busId = "1-1" }));
            await serving;
        }
    }
    finally
    {
        bool restored = transaction.Recover();
        Console.WriteLine(JsonSerializer.Serialize(new { operation = "binding-roundtrip", stage = "recovery-finished", restored }));
    }
    return;
}
if (args.Length != 1 || args[0] != "inspect")
    throw new ArgumentException("Usage: DriverTool inspect | recover | binding-roundtrip | radio-probe | radio-export | watch <owner-pid> <owner-start-ticks>");
string instance = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_RADIO")
    ?? throw new ArgumentException("An exact owner-selected USB radio is required");
var snapshot = AdapterDriverBinding.Read(instance);
Console.WriteLine(JsonSerializer.Serialize(new
{
    operation = "inspect", snapshot.Inf, snapshot.Class, snapshot.Service,
    snapshot.Version, bluetoothUsb = snapshot.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase),
    snapshot.Started, snapshot.Problem,
    mutated = false
}));
