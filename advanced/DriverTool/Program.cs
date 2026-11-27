using System.Text.Json;
using AirPodsBuddy.Transport;

// No device identifier is printed or put in a process command line. No automatic
// radio discovery occurs. Recovery uses only the fixed administrator-owned journal.
if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
    throw new PlatformNotSupportedException("Windows x64 is required");
if (args.Length == 1 && args[0] == "usbip-client-check")
{
    using var client = InstalledUsbIpClient.Open();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    await client.CheckAsync(timeout.Token);
    Console.WriteLine(JsonSerializer.Serialize(new { operation = "usbip-client-check", version = "0.9.8.1", ready = true }));
    return;
}
if (args.Length == 1 && args[0] == "recover-status")
{
    if (!Directory.Exists(RecoveryOwner.DirectoryPath))
    {
        Console.WriteLine("{\"operation\":\"recover-status\",\"pending\":false,\"state\":\"no-journal\"}");
        return;
    }
    RecoveryOwner.RequireProtectedDirectory(create: false);
    var status = new AdapterBindingTransaction(RecoveryOwner.DirectoryPath, new WindowsAdapterBindingBackend()).Inspect();
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        operation = "recover-status", status.Pending, status.Phase, status.State,
        status.Service, status.Started, status.Problem, virtualCleanupPending = RecoveryOwner.HasVirtualJournal
    }));
    return;
}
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
if ((args.Length == 1 && args[0] is "binding-roundtrip" or "radio-probe" or "radio-session") ||
    (args.Length is >= 1 and <= 3 && args[0] is "radio-export" or "radio-auto"))
{
    string radio = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_RADIO")
        ?? throw new ArgumentException("An exact owner-selected USB radio is required");
    AdapterDriverBinding.Validate(radio, "winusb.inf");
    byte[]? target = null;
    RadioNoiseCommand? requestedCommand = null;
    bool interactive = args[0] == "radio-session";
    if (args[0] is "radio-export" or "radio-auto" or "radio-session")
    {
        string address = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_TARGET")
            ?? throw new ArgumentException("The exact target Bluetooth address is required");
        target = Convert.FromHexString(address);
        Array.Reverse(target); // Windows displays the address in reverse HCI wire order.
        _ = new HciTargetLink(target);
        if (args.Length >= 2)
            requestedCommand = (args[1] == "level" ? null :
                RadioNoiseCommand.Parse(args[1], args.Length == 3 ? args[2] : null))
                ?? throw new ArgumentException("Expected anc, transparency, adaptive [level] or off");
    }
    RecoveryOwner.RequireProtectedDirectory();
    if (File.Exists(Path.Combine(RecoveryOwner.DirectoryPath, "adapter-recovery.json")) || RecoveryOwner.HasVirtualJournal)
        throw new InvalidOperationException("Recover the previous adapter transaction first");
    using var client = args[0] is "radio-auto" or "radio-session" ? InstalledUsbIpClient.Open() : null;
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
            var firstImport = new TaskCompletionSource<HciUsbBridge>(TaskCreationOptions.RunContinuationsAsynchronously);
            var export = new UsbIpExportServer(description.Device, description.Interfaces, () =>
            {
                var usb = new WinUsbRadio(path);
                try
                {
                    var bridge = new HciUsbBridge(usb, usb.ReadHciEndpoints(), new HciTargetLink(target));
                    firstImport.TrySetResult(bridge);
                    return bridge;
                }
                catch { usb.Dispose(); throw; }
            });
            using var duration = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var serving = export.RunAsync(duration.Token);
            if (serving.IsCompleted) await serving;
            Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-export", port = export.Port, busId = "1-1" }));
            bool virtualCleanupRecorded = false;
            try
            {
                if (client is not null)
                {
                    RecoveryOwner.RecordVirtualExport(export.Port);
                    virtualCleanupRecorded = true;
                    using var attachDeadline = CancellationTokenSource.CreateLinkedTokenSource(duration.Token);
                    attachDeadline.CancelAfter(TimeSpan.FromSeconds(10));
                    int virtualPort = await client.AttachAsync(export.Port, attachDeadline.Token);
                    Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-attach", virtualPort }));
                }
                if (requestedCommand is not null || interactive)
                {
                    var bridge = await firstImport.Task.WaitAsync(duration.Token);
                    await bridge.WaitForControlReadyAsync(duration.Token);
                    await using var aap = await bridge.OpenAapAsync(0x1001, 0, 0, 0, 0,
                        TimeSpan.FromSeconds(8), duration.Token);
                    if (requestedCommand is not null)
                        ReportControl(await requestedCommand.ApplyAsync(aap, TimeSpan.FromSeconds(5)));
                    else
                    {
                        var sessionEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        aap.Ended += _ => sessionEnded.TrySetResult();
                        Console.WriteLine("{\"operation\":\"radio-session\",\"state\":\"channel-open\"}");
                        while (aap.IsOpen && !duration.IsCancellationRequested)
                        {
                            // Console reads can block on Windows even when the USB export expires.
                            var input = Task.Run(Console.ReadLine);
                            Task ready;
                            try { ready = await Task.WhenAny(input, sessionEnded.Task).WaitAsync(duration.Token); }
                            catch (OperationCanceledException) when (duration.IsCancellationRequested) { break; }
                            if (ready != input || !aap.IsOpen) break;
                            string? line = await input;
                            if (line is null || line == "quit") break;
                            if (line == "status")
                            {
                                var state = aap.ReadNoiseState();
                                Console.WriteLine(JsonSerializer.Serialize(new
                                {
                                    operation = "radio-state", channelOpen = state.ChannelOpen,
                                    observedMode = state.Mode?.ToString(), observedLevel = state.AdaptiveLevel
                                }));
                                continue;
                            }
                            var words = line.Length <= 24 ? line.Split(' ', 3) : [];
                            RadioNoiseCommand? command = words.Length is 1 or 2
                                ? RadioNoiseCommand.Parse(words[0], words.Length == 2 ? words[1] : null) : null;
                            if (command is null)
                            {
                                Console.WriteLine("{\"operation\":\"radio-control\",\"state\":\"invalid-command\"}");
                                continue;
                            }
                            duration.Token.ThrowIfCancellationRequested();
                            ReportControl(await command.ApplyAsync(aap, TimeSpan.FromSeconds(5)));
                        }
                    }
                }
                else await serving;
            }
            finally
            {
                try
                {
                    if (virtualCleanupRecorded)
                    {
                        using var detachDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                        await RecoveryOwner.RecoverVirtualAsync(detachDeadline.Token, client);
                    }
                }
                finally
                {
                    duration.Cancel();
                    await serving;
                }
            }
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
    throw new ArgumentException("Usage: DriverTool inspect | recover-status | recover | usbip-client-check | binding-roundtrip | radio-probe | radio-export [mode [level]] | radio-auto [mode [level]] | radio-session | watch <owner-pid> <owner-start-ticks>");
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

static void ReportControl(RadioNoiseResult result) => Console.WriteLine(JsonSerializer.Serialize(new
{
    operation = "radio-control", requestedMode = result.RequestedMode?.ToString(),
    observedMode = result.ObservedMode?.ToString(), requestedLevel = result.RequestedLevel,
    observedLevel = result.ObservedLevel, matched = result.Matched
}));
