using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AirPodsBuddy.Transport;

// Resolve the radio from the selected classic Bluetooth device's live PnP
// ancestry. A system-wide default or the first attached radio is not evidence
// that the selected device belongs to it.
public static class PairedUsbRadio
{
    public enum State { Ready, TargetAbsent, AmbiguousTarget, UnsupportedRadio }
    public sealed record Resolution(State Status, string? Instance = null);

    const uint PresentEnumerator = 0x101;
    static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");

    [SupportedOSPlatform("windows")]
    public static Resolution Resolve(string address) => Resolve(address, PresentBluetoothNodes,
        Ancestors, AdapterDriverBinding.Read, IsUsbIpController);

    public static Resolution Resolve(string address, Func<IEnumerable<string>> getPresentNodes,
        Func<string, IReadOnlyList<string>> getAncestors, Func<string, AdapterDriverBinding.Snapshot> getRadio,
        Func<string, bool> isVirtualController)
    {
        ValidateAddress(address);

        string device = $@"BTHENUM\DEV_{address}\";
        string[] matches = getPresentNodes().Where(id => id.StartsWith(device, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        if (matches.Length == 0) return new(State.TargetAbsent);
        if (matches.Length > 1) return new(State.AmbiguousTarget);
        IReadOnlyList<string> parents = getAncestors(matches[0]);
        string? radio = parents.FirstOrDefault(id => id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase));
        if (radio is null || parents.Any(isVirtualController)) return new(State.UnsupportedRadio);
        AdapterDriverBinding.Snapshot current;
        try { current = getRadio(radio); }
        catch (AdapterDriverBinding.RadioNotPresentException) { return new(State.UnsupportedRadio); }
        if (!string.Equals(current.Instance, radio, StringComparison.OrdinalIgnoreCase) ||
            current.Class != BluetoothClass || !current.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase) ||
            !current.Started || current.Problem != 0 || string.IsNullOrWhiteSpace(current.Description))
            return new(State.UnsupportedRadio);
        return new(State.Ready, radio);
    }

    internal static void ValidateAddress(string address)
    {
        if (address.Length != 12 || !address.All(Uri.IsHexDigit) || address.All(digit => digit == '0') ||
            address.All(digit => digit is 'f' or 'F'))
            throw new ArgumentException("An exact selected Bluetooth address is required", nameof(address));
    }

    static string[] PresentBluetoothNodes()
    {
        const string enumerator = "BTHENUM";
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, PresentEnumerator) != 0 || length is 0 or > 1_048_576)
                throw new IOException("Could not size the live Bluetooth device list");
            var buffer = new char[length];
            uint result = CM_Get_Device_ID_ListW(enumerator, buffer, length, PresentEnumerator);
            if (result == 0x1a) continue; // CR_BUFFER_SMALL
            if (result != 0) throw new IOException("Could not read the live Bluetooth device list");
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        throw new IOException("The live Bluetooth device list kept changing");
    }

    static string[] Ancestors(string instance)
    {
        if (CM_Locate_DevNodeW(out uint node, instance, 0) != 0)
            throw new IOException("The selected Bluetooth node is no longer present");
        var parents = new List<string>();
        for (int depth = 0; depth < 32; depth++)
        {
            uint result = CM_Get_Parent(out uint parent, node, 0);
            if (result == 0x0d) return parents.ToArray(); // CR_NO_SUCH_DEVNODE at root
            if (result != 0) throw new IOException("Could not read the Bluetooth node ancestry");
            var buffer = new char[512];
            if (CM_Get_Device_IDW(parent, buffer, (uint)buffer.Length, 0) != 0)
                throw new IOException("Could not identify the parent Bluetooth node");
            parents.Add(new string(buffer).TrimEnd('\0'));
            node = parent;
        }
        throw new IOException("The Bluetooth node ancestry was too deep");
    }

    [SupportedOSPlatform("windows")]
    static bool IsUsbIpController(string instance)
    {
        using var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance);
        return string.Equals(device?.GetValue("Service") as string, "usbip2_ude", StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_IDW(uint node, [Out] char[] buffer, uint length, uint flags);
}
