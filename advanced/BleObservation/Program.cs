using System.Globalization;
using System.Text.Json;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

// One-shot, passive, public WinRT BLE observation. Do not collect unrelated
// identities/payloads, guess randomized addresses, or interpret encrypted data.
static bool IsExactPublicTarget(ulong target, ulong address, BluetoothAddressType type, bool anonymous)
    => target != 0 && target <= 0xFFFFFFFFFFFF && !anonymous && address == target && type == BluetoothAddressType.Public;

static bool TryAddress(string? value, out ulong address)
{
    address = 0;
    return value is { Length: 12 } && value.All(Uri.IsHexDigit) && ulong.TryParse(value, NumberStyles.HexNumber,
        CultureInfo.InvariantCulture, out address) && address != 0;
}

static string Normalize(string value) => value.Replace(":", "").Replace("-", "");

if (args is ["--self-test"])
{
    void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
    const ulong selected = 0xAABBCCDDEEFF;
    Check(IsExactPublicTarget(selected, selected, BluetoothAddressType.Public, false), "exact_public_address_matches");
    Check(!IsExactPublicTarget(selected, selected - 1, BluetoothAddressType.Public, false), "other_public_address_rejected");
    Check(!IsExactPublicTarget(selected, selected, BluetoothAddressType.Random, false), "random_address_rejected_even_if_equal");
    Check(!IsExactPublicTarget(selected, selected, BluetoothAddressType.Unspecified, false), "unspecified_address_rejected");
    Check(!IsExactPublicTarget(selected, selected, BluetoothAddressType.Public, true), "anonymous_advertisement_rejected");
    Check(!IsExactPublicTarget(0, 0, BluetoothAddressType.Public, false), "zero_identity_rejected");
    Check(TryAddress("AABBCCDDEEFF", out ulong parsed) && parsed == selected, "strict_explicit_target_format");
    Check(!TryAddress("not-a-target", out _), "invalid_target_rejected");
    Check(!TryAddress(" AABBCCDDEEF", out _), "padded_address_rejected");
    Console.WriteLine("RESULT checks=9 hardware=false");
    return 0;
}

if ((args is not ["--probe"] && args is not ["--paired-check"]) || !TryAddress(Environment.GetEnvironmentVariable("AIRPODS_BUDDY_TARGET"), out ulong target))
{
    Console.WriteLine("{\"status\":\"explicit_target_required\"}");
    return 2;
}

try
{
    const string addressKey = "System.Devices.Aep.DeviceAddress";
    const string containerKey = "System.Devices.Aep.ContainerId";
    // Enumerate local paired classic devices only, not nearby BLE devices.
    var paired = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),
        new[] { addressKey, containerKey }, DeviceInformationKind.AssociationEndpoint);
    var matches = paired.Where(row => row.Pairing.IsPaired &&
        row.Properties.TryGetValue(addressKey, out object? value) && value is string text &&
        TryAddress(Normalize(text), out ulong address) && address == target).ToArray();
    if (matches.Length != 1)
    {
        Console.WriteLine("{\"status\":\"paired_target_not_unique\",\"started\":false}");
        return 3;
    }

    if (args is ["--paired-check"])
    {
        // Ask Windows for its already established pairing/container relation.
        // Never attempt to resolve arbitrary/random broadcast identities.
        if (!matches[0].Properties.TryGetValue(containerKey, out object? rawContainer) ||
            rawContainer is not Guid container || container == Guid.Empty)
        {
            Console.WriteLine("{\"status\":\"target_container_unavailable\",\"started\":false}");
            return 3;
        }
        var pairedLe = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            new[] { containerKey }, DeviceInformationKind.AssociationEndpoint);
        int linked = pairedLe.Count(row => row.Pairing.IsPaired &&
            row.Properties.TryGetValue(containerKey, out object? value) && value is Guid id && id == container);
        Console.WriteLine(JsonSerializer.Serialize(new { status = linked == 1 ? "paired_le_container_match" :
            linked == 0 ? "no_paired_le_container_match" : "ambiguous_paired_le_container_match",
            targetClassicPaired = true, targetContainerKnown = true, linkedPairedLeEndpoints = linked, started = false, settingsChanged = false }));
        return linked == 1 ? 0 : 3;
    }

    var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
    var gate = new object();
    bool accepting = true;
    int exactReports = 0, standardBatteryAdvertisements = 0, manufacturerReports = 0;
    var batteryUuid = new Guid("0000180f-0000-1000-8000-00805f9b34fb");
    void Receive(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs report)
    {
        // Filter before accessing any payload. Never persist or print any address.
        if (!IsExactPublicTarget(target, report.BluetoothAddress, report.BluetoothAddressType, report.IsAnonymous)) return;
        lock (gate)
        {
            if (!accepting) return;
            exactReports++;
            if (report.Advertisement.ServiceUuids.Contains(batteryUuid)) standardBatteryAdvertisements++;
            if (report.Advertisement.ManufacturerData.Count > 0) manufacturerReports++;
        }
    }
    watcher.Received += Receive;
    BluetoothLEAdvertisementWatcherStatus finalStatus;
    try
    {
        watcher.Start();
        await Task.Delay(TimeSpan.FromSeconds(8));
        finalStatus = watcher.Status;
    }
    finally
    {
        lock (gate) accepting = false;
        watcher.Stop();
        watcher.Received -= Receive;
    }
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        status = finalStatus != BluetoothLEAdvertisementWatcherStatus.Started ? "probe_aborted" :
            exactReports > 0 ? "exact_public_observation" : "no_exact_public_observation",
        watcherStatus = finalStatus.ToString(),
        exactReports, standardBatteryAdvertisements, manufacturerReports,
        batteryPercent = (int?)null, leftBatteryPercent = (int?)null, rightBatteryPercent = (int?)null,
        leftEarState = (string?)null, rightEarState = (string?)null, caseBatteryPercent = (int?)null,
        passive = true, settingsChanged = false, payloadsRetained = false, durationSeconds = 8
    }));
    return finalStatus != BluetoothLEAdvertisementWatcherStatus.Started ? 4 : exactReports > 0 ? 0 : 3;
}
catch (Exception ex)
{
    // No raw messages or device names/identities.
    Console.WriteLine(JsonSerializer.Serialize(new { status = "probe_unavailable", errorType = ex.GetType().Name, code = ex.HResult }));
    return 4;
}
