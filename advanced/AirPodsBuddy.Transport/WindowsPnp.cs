using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AirPodsBuddy.Transport;

[SupportedOSPlatform("windows")]
public static class WindowsPnp
{
    const uint PresentEnumerator = 0x101;

    public enum InstallQueueState { Idle, Pending, Unavailable }

    public static InstallQueueState ReadInstallQueue() => CMP_WaitNoPendingInstallEvents(0) switch
    {
        0 => InstallQueueState.Idle,
        258 => InstallQueueState.Pending,
        _ => InstallQueueState.Unavailable
    };

    public static int CountVirtualUsbDevices(ushort vendor, ushort product)
    {
        string prefix = $@"USB\VID_{vendor:X4}&PID_{product:X4}\";
        return PresentNodes("USB").Count(instance =>
            instance.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Ancestors(instance).Any(IsUsbIpController));
    }

    internal static string[] PresentNodes(string enumerator)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_ID_List_SizeW(out uint length, enumerator, PresentEnumerator) != 0 || length is 0 or > 1_048_576)
                throw new IOException("Could not size the live device list");
            var buffer = new char[length];
            uint result = CM_Get_Device_ID_ListW(enumerator, buffer, length, PresentEnumerator);
            if (result == 0x1a) continue; // CR_BUFFER_SMALL
            if (result != 0) throw new IOException("Could not read the live device list");
            return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        }
        throw new IOException("The live device list kept changing");
    }

    internal static string[] Ancestors(string instance)
    {
        if (CM_Locate_DevNodeW(out uint node, instance, 0) != 0)
            throw new IOException("The selected device node is no longer present");
        var parents = new List<string>();
        for (int depth = 0; depth < 32; depth++)
        {
            uint result = CM_Get_Parent(out uint parent, node, 0);
            if (result == 0x0d) return parents.ToArray(); // CR_NO_SUCH_DEVNODE at root
            if (result != 0) throw new IOException("Could not read the device node ancestry");
            var buffer = new char[512];
            if (CM_Get_Device_IDW(parent, buffer, (uint)buffer.Length, 0) != 0)
                throw new IOException("Could not identify the parent device node");
            parents.Add(new string(buffer).TrimEnd('\0'));
            node = parent;
        }
        throw new IOException("The device node ancestry was too deep");
    }

    internal static bool IsUsbIpController(string instance)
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
    [DllImport("setupapi.dll")]
    static extern uint CMP_WaitNoPendingInstallEvents(uint timeout);
}
