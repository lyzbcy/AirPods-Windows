using System.Runtime.InteropServices;

namespace AirPodsBuddy.Transport;

public static class UsbRadioInterface
{
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid guid, string instance, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Get_Device_Interface_ListW(ref Guid guid, string instance, [Out] char[] buffer, uint length, uint flags);

    public static string Find(string instance)
    {
        AdapterDriverBinding.Validate(instance, "winusb.inf");
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        // The hub's standard USB interface is already registered for the exact
        // physical device. Do not add or modify DeviceInterfaceGUIDs registry values.
        var guid = new Guid("a5dcbf10-6530-11d2-901f-00c04fb951ed");
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_Interface_List_SizeW(out uint length, ref guid, instance, 0) != 0
                || length == 0 || length > 65536)
                throw new IOException("Unable to size the exact radio interface list");
            char[] buffer = new char[length];
            uint result = CM_Get_Device_Interface_ListW(ref guid, instance, buffer, length, 0);
            if (result == 0x1a) continue; // CR_BUFFER_SMALL: retry changed size
            if (result != 0) throw new IOException("Unable to read the exact radio interface list");
            var paths = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (paths.Length != 1 || !paths[0].StartsWith(@"\\?\usb#", StringComparison.OrdinalIgnoreCase))
                throw new IOException("The exact radio USB interface is missing or ambiguous");
            return paths[0];
        }
        throw new IOException("The exact radio interface list kept changing");
    }
}
