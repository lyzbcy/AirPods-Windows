using System.Diagnostics;
using System.Text.Json;
using AirPodsBuddy.Transport;

// No device identifier is printed or put in a process command line. Recovery
// uses only the fixed administrator-owned journal.
if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
    throw new PlatformNotSupportedException("Windows x64 is required");
if (args.Length == 3 && args[0] == "radio-client" && uint.TryParse(args[2], out uint serverPid))
{
    try { await RadioControlClient.RunAsync(args[1], serverPid); }
    catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
        or System.ComponentModel.Win32Exception or OperationCanceledException)
    {
        Console.Error.WriteLine("The radio control client could not continue");
        Environment.ExitCode = 1;
    }
    return;
}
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
if (args.Length == 1 && args[0] == "confirm-recovered")
{
    Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-recovery", state = ConfirmRecoveryState() }));
    return;
}
if (args.Length == 4 && args[0] == "confirm-recovered" && args[1] == "--desktop" &&
    int.TryParse(args[3], out int recoveryOwnerPid) && recoveryOwnerPid > 0)
{
    using var owner = Process.GetProcessById(recoveryOwnerPid);
    _ = owner.SafeHandle;
    if (owner.HasExited) return;
    using var pipe = LocalRadioControl.CreatePipe(args[2]);
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await LocalRadioControl.AuthenticateDesktopAsync(pipe, (uint)recoveryOwnerPid, timeout.Token);
    if (!owner.HasExited)
        await LocalRadioControl.ReportDesktopRecoveryAsync(pipe, ConfirmRecoveryState(), timeout.Token);
    return;
}
if (args.Length == 3 && args[0] is "watch" or "watch-microphone" && int.TryParse(args[1], out int parentId)
    && long.TryParse(args[2], out long startTicks) && parentId > 0)
{
    await RecoveryOwner.WatchAsync(parentId, startTicks, microphoneOnly: args[0] == "watch-microphone");
    return;
}
if ((args.Length == 3 || (args.Length == 4 && args[3] is "--vendor-control" or "--audio-class2")) && args[0] == "mic-enumerate-test")
{
    var profile = args.Length == 3 ? MicrophoneDiagnostic.EnumerationProfile.Audio1 : args[3] == "--audio-class2"
        ? MicrophoneDiagnostic.EnumerationProfile.Audio2 : MicrophoneDiagnostic.EnumerationProfile.VendorControl;
    await MicrophoneDiagnostic.EnumerateTestAsync(args[1], args[2], profile);
    return;
}
if (args.Length == 1 && args[0] == "radio-preflight")
{
    string state = ReadRecoveryBlock() ?? PairedUsbRadio.Resolve(SelectedAddress()).Status.ToString();
    Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-preflight", state }));
    return;
}
bool selectedSession = args.Length == 4 && args[0] == "radio-session" && args[1] == "--selected" && args[2] == "--pipe";
bool microphoneCommand = args.Length >= 3 && args[0] == "radio-mic";
bool selectedMicrophone = microphoneCommand && args[1] == "--selected";
string? microphonePipe = microphoneCommand && args.Length >= 5 && args[^2] == "--pipe" ? args[^1] : null;
int microphoneArgumentsEnd = args.Length - (microphonePipe is null ? 0 : 2);
bool class2Microphone = microphoneCommand && args[microphoneArgumentsEnd - 1] == "--audio-class2";
int microphoneIds = selectedMicrophone ? 2 : 1;
int desktopPid = 0;
bool desktopSession = args.Length == 4 && args[0] == "radio-session" && args[1] == "--desktop" &&
    int.TryParse(args[3], out desktopPid) && desktopPid > 0;
bool selected = selectedSession || selectedMicrophone || desktopSession;
bool interactive = args.Length > 0 && args[0] == "radio-session" &&
    (desktopSession || selectedSession || args.Length == 1 || (args.Length == 3 && args[1] == "--pipe"));
bool captureMicrophone = microphoneCommand && microphoneArgumentsEnd == microphoneIds + 2 + (class2Microphone ? 1 : 0);
if (interactive || captureMicrophone || (args.Length == 1 && args[0] is "binding-roundtrip" or "radio-probe") ||
    (args.Length is >= 1 and <= 3 && args[0] is "radio-export" or "radio-auto"))
{
    string? pipeNonce = interactive && args.Length >= 3 ? (desktopSession ? args[2] : args[^1]) : microphonePipe;
    using var pipe = pipeNonce is null ? null : LocalRadioControl.CreatePipe(pipeNonce);
    using var desktop = desktopSession ? Process.GetProcessById(desktopPid) : null;
    string? address = null;
    string? desktopRadio = null;
    if (desktop is not null && pipe is not null)
    {
        _ = desktop.SafeHandle; // Keep the original process object alive while checking the peer PID.
        if (desktop.HasExited) return;
        using var invitation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        address = await LocalRadioControl.ReadDesktopSelectionAsync(pipe, (uint)desktopPid, invitation.Token);
        if (desktop.HasExited) return;
        string? block = ReadRecoveryBlock();
        if (block is null)
        {
            var route = PairedUsbRadio.Resolve(address);
            desktopRadio = route.Instance;
            if (desktopRadio is null) block = route.Status.ToString();
        }
        if (block is not null)
        {
            await LocalRadioControl.ReportDesktopStartupFailureAsync(pipe, block, invitation.Token);
            return;
        }
    }
    if (selected && RecoveryPending())
    {
        if (!captureMicrophone)
            throw new InvalidOperationException("Recover the previous adapter transaction first");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            operation = "microphone-preflight", state = "recovery-required", profile = class2Microphone ? "Audio2" : "Audio1",
            controlPipe = pipe is not null
        }));
        Environment.ExitCode = 2;
        return;
    }
    string radio = (desktopRadio ?? (selected ? PairedUsbRadio.Resolve(SelectedAddress()).Instance
        : Environment.GetEnvironmentVariable("AIRPODS_BUDDY_RADIO")))
        ?? throw new ArgumentException("A healthy USB Bluetooth radio for the selected device is required");
    AdapterDriverBinding.Validate(radio, "winusb.inf");
    byte[]? target = null;
    RadioNoiseCommand? requestedCommand = null;
    if (args[0] is "radio-export" or "radio-auto" or "radio-session" or "radio-mic")
    {
        target = Convert.FromHexString(address ?? SelectedAddress());
        Array.Reverse(target); // Windows displays the address in reverse HCI wire order.
        _ = new HciTargetLink(target);
        if (!interactive && !captureMicrophone && args.Length >= 2)
            requestedCommand = (args[1] == "level" ? null :
                RadioNoiseCommand.Parse(args[1], args.Length == 3 ? args[2] : null))
                ?? throw new ArgumentException("Expected anc, transparency, adaptive [level] or off");
    }
    RecoveryOwner.RequireProtectedDirectory();
    using var sessionLease = RecoveryOwner.AcquireRadioLease();
    if (RecoveryPending())
        throw new InvalidOperationException("Recover the previous adapter transaction first");
    using var client = args[0] is "radio-auto" or "radio-session" or "radio-mic" ? InstalledUsbIpClient.Open() : null;
    using var microphone = captureMicrophone
        ? MicrophoneDiagnostic.Open(args[microphoneIds], args[microphoneIds + 1], class2Microphone) : null;
    using var watcher = await RecoveryOwner.StartWatcherAsync();
    if (desktop?.HasExited == true) return;
    using var lifetime = new CancellationTokenSource();
    using var startup = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
    if (desktopSession) startup.CancelAfter(TimeSpan.FromSeconds(45));
    using var monitorStop = new CancellationTokenSource();
    Task monitor = desktopSession
        ? LocalRadioControl.CancelStartupOnPipeLossAsync(pipe!, startup, monitorStop.Token) : Task.CompletedTask;
    var transaction = new AdapterBindingTransaction(RecoveryOwner.DirectoryPath, new WindowsAdapterBindingBackend());
    bool ownsTransaction = false, bindingAttempted = false;
    try
    {
        startup.Token.ThrowIfCancellationRequested();
        bindingAttempted = true;
        bool restartRequired = transaction.TakeOver(radio);
        ownsTransaction = true;
        startup.Token.ThrowIfCancellationRequested();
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
            if (!desktopSession) lifetime.CancelAfter(TimeSpan.FromSeconds(45));
            var serving = export.RunAsync(lifetime.Token);
            if (serving.IsCompleted) await serving;
            Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-export", port = export.Port, busId = "1-1" }));
            bool virtualCleanupRecorded = false;
            try
            {
                if (client is not null)
                {
                    RecoveryOwner.RecordVirtualExport(export.Port);
                    virtualCleanupRecorded = true;
                    using var attachDeadline = CancellationTokenSource.CreateLinkedTokenSource(startup.Token);
                    attachDeadline.CancelAfter(TimeSpan.FromSeconds(10));
                    int virtualPort = await client.AttachAsync(export.Port, attachDeadline.Token);
                    Console.WriteLine(JsonSerializer.Serialize(new { operation = "radio-attach", virtualPort }));
                }
                if (requestedCommand is not null || interactive || microphone is not null)
                {
                    var bridge = await firstImport.Task.WaitAsync(startup.Token);
                    await bridge.WaitForControlReadyAsync(startup.Token);
                    await using var aap = await bridge.OpenAapAsync(0x1001, 0, 0, 0, 0,
                        TimeSpan.FromSeconds(8), startup.Token, enableH2: microphone is not null);
                    monitorStop.Cancel();
                    await monitor;
                    startup.Token.ThrowIfCancellationRequested();
                    startup.CancelAfter(Timeout.InfiniteTimeSpan);
                    if (microphone is not null)
                    {
                        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
                        Task Capture(CancellationToken stop) => microphone.RunAsync(aap, bridge, client!, stop);
                        if (pipe is null) await Capture(lifetime.Token);
                        else await LocalRadioControl.ServeDuringMicrophoneAsync(pipe, aap, Capture, lifetime.Token);
                    }
                    else if (requestedCommand is not null)
                        Console.WriteLine(LocalRadioControl.FormatResult(await requestedCommand.ApplyAsync(aap, TimeSpan.FromSeconds(5))));
                    else if (pipe is not null)
                        await LocalRadioControl.ServeAsync(pipe, aap, lifetime.Token);
                    else
                    {
                        var sessionEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        aap.Ended += _ => sessionEnded.TrySetResult();
                        Console.WriteLine("{\"operation\":\"radio-session\",\"state\":\"channel-open\"}");
                        while (aap.IsOpen && !lifetime.IsCancellationRequested)
                        {
                            // Console reads can block on Windows even when the USB export expires.
                            var input = Task.Run(Console.ReadLine);
                            Task ready;
                            try { ready = await Task.WhenAny(input, sessionEnded.Task).WaitAsync(lifetime.Token); }
                            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { break; }
                            if (ready != input || !aap.IsOpen) break;
                            string? line = await input;
                            if (line is null || line == "quit") break;
                            lifetime.Token.ThrowIfCancellationRequested();
                            Console.WriteLine(await LocalRadioControl.ExecuteAsync(line, aap, TimeSpan.FromSeconds(5), lifetime.Token));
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
                        await RecoveryOwner.RecoverVirtualAsync(CancellationToken.None, client);
                    }
                }
                finally
                {
                    lifetime.Cancel();
                    await serving;
                }
            }
        }
    }
    catch (OperationCanceledException) when (desktopSession && startup.IsCancellationRequested) { }
    finally
    {
        monitorStop.Cancel();
        await monitor;
        bool restored = false;
        try
        {
            restored = ownsTransaction && transaction.Recover();
            Console.WriteLine(JsonSerializer.Serialize(new { operation = "binding-roundtrip", stage = "recovery-finished", restored }));
        }
        finally
        {
            if (desktopSession)
                await LocalRadioControl.ReportDesktopEndAsync(pipe!,
                    LocalRadioControl.DetermineEndState(bindingAttempted, restored, RecoveryPending()));
        }
    }
    return;
}
if (args.Length != 1 || args[0] != "inspect")
    throw new ArgumentException("Usage: DriverTool inspect | recover-status | confirm-recovered [--desktop <nonce> <owner-pid>] | recover | usbip-client-check | binding-roundtrip | radio-preflight | radio-probe | radio-export [mode [level]] | radio-auto [mode [level]] | radio-session [[--selected] --pipe <nonce> | --desktop <nonce> <owner-pid>] | radio-client <nonce> <worker-pid> | radio-mic [--selected] <vid> <pid> [--audio-class2] [--pipe <nonce>] | mic-enumerate-test <vid> <pid> [--vendor-control | --audio-class2] | watch <owner-pid> <owner-start-ticks>");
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

static string SelectedAddress() => Environment.GetEnvironmentVariable("AIRPODS_BUDDY_TARGET")
    ?? throw new ArgumentException("The exact target Bluetooth address is required");

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static bool RecoveryPending() =>
    File.Exists(Path.Combine(RecoveryOwner.DirectoryPath, "adapter-recovery.json")) || RecoveryOwner.HasVirtualJournal;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static string? ReadRecoveryBlock()
{
    try
    {
        _ = File.GetAttributes(RecoveryOwner.DirectoryPath);
        RecoveryOwner.RequireProtectedDirectory(create: false);
        if (RecoveryPending()) return "RecoveryRequired";
    }
    catch (FileNotFoundException) { }
    catch (DirectoryNotFoundException) { }
    catch (UnauthorizedAccessException) { return "RecoveryUnavailable"; }
    return null;
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static string ConfirmRecoveryState()
{
    try { return RecoveryOwner.ConfirmRestored(); }
    catch (IOException error) when ((error.HResult & 0xffff) is 32 or 33) { return "busy"; }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException
        or InvalidOperationException or ArgumentException or FormatException)
    { return "radio-state-unavailable"; }
}
