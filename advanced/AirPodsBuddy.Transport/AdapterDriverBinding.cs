using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AirPodsBuddy.Transport;

// Exact-instance SetupAPI operations. The higher-level transaction must persist
// the original INF/class before calling Install, and use them for recovery.
public static class AdapterDriverBinding
{
    public sealed record Snapshot(string Instance, string Inf, Guid Class, string Description, string Service, ulong Version,
        bool Started = true, uint Problem = 0);
    public sealed class RadioNotPresentException() : IOException("Exact physical radio is not present in the device tree");
    public enum Compatibility { Compatible, NoMatch, Unavailable }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);

    // Read the exact device's currently installed driver, never a display-name match.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static Snapshot Read(string instance)
    {
        Validate(instance, "winusb.inf");
        uint located = CM_Locate_DevNodeW(out uint node, instance, 0);
        if (located == 0x0d) throw new RadioNotPresentException(); // CR_NO_SUCH_DEVNODE
        if (located != 0 || CM_Get_DevNode_Status(out uint status, out uint problem, node, 0) != 0)
            throw new IOException("Failed to read the exact radio's PnP status");
        using var device = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + instance)
            ?? throw new InvalidOperationException("Device instance is missing");
        string Required(RegistryKey key, string name) => key.GetValue(name) as string
            ?? throw new InvalidDataException("Required driver property is missing: " + name);
        string? installedSlot = device.GetValue("Driver") as string;
        Guid currentClass = Guid.Parse(Required(device, "ClassGUID"));
        bool started = (status & 8) != 0;
        uint currentProblem = (status & 0x400) != 0 ? problem : 0;
        if (string.IsNullOrEmpty(installedSlot))
        {
            // Removal/reinstallation can leave the live node without a Driver
            // registry reference. Preserve that incomplete current state so the
            // journal can reinstall its exact ORIGINAL driver. It can never pass
            // TakeOver's healthy original-INF validation.
            return new Snapshot(instance, "", currentClass, "", device.GetValue("Service") as string ?? "",
                0, started, currentProblem);
        }
        using var driver = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\" + installedSlot)
            ?? throw new InvalidOperationException("Installed driver registry entry is missing");
        var version = new Version(Required(driver, "DriverVersion"));
        ulong packed = ((ulong)(ushort)version.Major << 48) | ((ulong)(ushort)version.Minor << 32)
            | ((ulong)(ushort)version.Build << 16) | (ushort)version.Revision;
        var snapshot = new Snapshot(instance, Required(driver, "InfPath"), currentClass,
            Required(driver, "DriverDesc"), Required(device, "Service"), packed,
            started, currentProblem);
        Validate(instance, snapshot.Inf);
        return snapshot;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceData { public uint Size; public Guid Class; public uint Instance; public UIntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct InstallParameters
    {
        public uint Size, Flags, FlagsEx;
        public IntPtr Window, Callback, Context, Queue;
        public UIntPtr ClassReserved;
        public uint Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DriverData
    {
        public uint Size, Type;
        public UIntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Manufacturer;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Provider;
        public long Date;
        public ulong Version;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DriverDetail
    {
        public uint Size;
        public System.Runtime.InteropServices.ComTypes.FILETIME Date;
        public uint CompatibleOffset, CompatibleLength;
        public UIntPtr Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Section;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string InfPath;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public char HardwareId;
    }
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr guid, IntPtr window);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instance, IntPtr window, uint flags, ref DeviceData device);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref DeviceData device, ref InstallParameters parameters);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceInstallParamsW(IntPtr set, ref DeviceData device, ref InstallParameters parameters);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref DeviceData device, uint type);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref DeviceData device, uint type, uint index, ref DriverData driver);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetSelectedDriverW(IntPtr set, ref DeviceData device, ref DriverData driver);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDriverInfoDetailW(IntPtr set, ref DeviceData device, ref DriverData driver, IntPtr detail, uint size, out uint required);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr set, ref DeviceData device, uint property, byte[] data, uint size);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDriverInfoList(IntPtr set, ref DeviceData device, uint type);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("newdev.dll", SetLastError = true)] static extern bool DiInstallDevice(IntPtr window, IntPtr set, ref DeviceData device, ref DriverData driver, uint flags, out bool reboot);

    public static void Validate(string instance, string inf)
    {
        if (instance.IndexOfAny(['*', '?']) >= 0 || !Regex.IsMatch(instance, @"^USB\\VID_[0-9A-F]{4}&PID_[0-9A-F]{4}[^\\]*\\[^\\\x00-\x1f]+$", RegexOptions.IgnoreCase))
            throw new ArgumentException("An exact USB device instance is required");
        if (!Regex.IsMatch(inf, @"^(winusb|bth|oem[0-9]+)\.inf$", RegexOptions.IgnoreCase))
            throw new ArgumentException("Only an existing system driver INF is permitted");
    }

    static void Check(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }

    // A compatible-driver list is local to this device information set.
    // Do not change the setup class or select/install a driver during preflight.
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static Compatibility ProbeInBoxWinUsb(string instance)
    {
        Validate(instance, "winusb.inf");
        try
        {
            var baseline = Read(instance);
            if (!baseline.Started || baseline.Problem != 0 ||
                !baseline.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase))
                return Compatibility.Unavailable;
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", "winusb.inf");
            if (!File.Exists(path)) return Compatibility.Unavailable;
            var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == new IntPtr(-1)) throw new Win32Exception();
            var dev = new DeviceData { Size = (uint)Marshal.SizeOf<DeviceData>() };
            bool listBuilt = false;
            try
            {
                Check(SetupDiOpenDeviceInfoW(set, instance, IntPtr.Zero, 0, ref dev));
                var parameters = new InstallParameters { Size = (uint)Marshal.SizeOf<InstallParameters>(), DriverPath = "" };
                Check(SetupDiGetDeviceInstallParamsW(set, ref dev, ref parameters));
                parameters.Flags |= 0x10000; // DI_ENUMSINGLEINF
                parameters.DriverPath = path;
                Check(SetupDiSetDeviceInstallParamsW(set, ref dev, ref parameters));
                Check(SetupDiBuildDriverInfoList(set, ref dev, 2)); // SPDIT_COMPATDRIVER
                listBuilt = true;
                int genericMatches = 0;
                for (uint index = 0; ; index++)
                {
                    var driver = new DriverData { Size = (uint)Marshal.SizeOf<DriverData>(), Description = "", Manufacturer = "", Provider = "" };
                    if (!SetupDiEnumDriverInfoW(set, ref dev, 2, index, ref driver))
                    {
                        if (Marshal.GetLastWin32Error() == 259) break;
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                    if (GetSection(set, ref dev, ref driver).Equals("WINUSB", StringComparison.OrdinalIgnoreCase))
                        genericMatches++;
                }
                if (Read(instance) != baseline) return Compatibility.Unavailable;
                return genericMatches switch { 0 => Compatibility.NoMatch, 1 => Compatibility.Compatible, _ => Compatibility.Unavailable };
            }
            finally
            {
                if (listBuilt) SetupDiDestroyDriverInfoList(set, ref dev, 2);
                SetupDiDestroyDeviceInfoList(set);
            }
        }
        catch (Exception failure) when (failure is Win32Exception or IOException or UnauthorizedAccessException
            or InvalidOperationException or FormatException)
        { return Compatibility.Unavailable; }
    }

    public static bool Install(string instance, string inf, Guid targetClass, Guid originalClass, string? expectedDescription = null, ulong? expectedVersion = null)
    {
        Validate(instance, inf);
        if (!inf.Equals("winusb.inf", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(expectedDescription) || expectedVersion is null))
            throw new ArgumentException("Restoration requires the snapshotted driver description and version");
        if (inf.Equals("winusb.inf", StringComparison.OrdinalIgnoreCase)
            && targetClass != AdapterBindingTransaction.UsbDeviceClass)
            throw new ArgumentException("WinUSB requires the USB device setup class");
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) throw new PlatformNotSupportedException();
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", inf);
        if (!File.Exists(path)) throw new FileNotFoundException("Required system INF is missing");
        var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == new IntPtr(-1)) throw new Win32Exception();
        var dev = new DeviceData { Size = (uint)Marshal.SizeOf<DeviceData>() };
        bool classChanged = false, installed = false;
        try
        {
            Check(SetupDiOpenDeviceInfoW(set, instance, IntPtr.Zero, 0, ref dev));
            if (dev.Class != originalClass) throw new InvalidOperationException("Device class changed since the recovery snapshot");
            // Enumerate only the supplied in-box/previously-installed INF, allowing
            // its setup class to differ from Bluetooth for an explicit WinUSB bind.
            SetClass(set, ref dev, targetClass); classChanged = true;
            var parameters = new InstallParameters { Size = (uint)Marshal.SizeOf<InstallParameters>(), DriverPath = "" };
            Check(SetupDiGetDeviceInstallParamsW(set, ref dev, ref parameters));
            parameters.Flags |= 0x10000; // DI_ENUMSINGLEINF
            parameters.FlagsEx |= 0x800; // DI_FLAGSEX_ALLOWEXCLUDEDDRVS
            parameters.DriverPath = path;
            Check(SetupDiSetDeviceInstallParamsW(set, ref dev, ref parameters));
            Check(SetupDiBuildDriverInfoList(set, ref dev, 1)); // SPDIT_CLASSDRIVER
            var matches = new List<DriverData>();
            for (uint index = 0; ; index++)
            {
                var candidate = new DriverData { Size = (uint)Marshal.SizeOf<DriverData>(), Description = "", Manufacturer = "", Provider = "" };
                if (!SetupDiEnumDriverInfoW(set, ref dev, 1, index, ref candidate))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 259) break;
                    throw new Win32Exception(error);
                }
                // winusb.inf also contains Billboard and ADB models. Select the
                // generic WINUSB section explicitly, never the first list entry.
                if (inf.Equals("winusb.inf", StringComparison.OrdinalIgnoreCase)
                    && !GetSection(set, ref dev, ref candidate).Equals("WINUSB", StringComparison.OrdinalIgnoreCase)) continue;
                if ((expectedDescription is null || candidate.Description == expectedDescription)
                    && (expectedVersion is null || candidate.Version == expectedVersion)) matches.Add(candidate);
            }
            if (matches.Count != 1) throw new InvalidOperationException("Driver selection is missing or ambiguous");
            var selected = matches[0];
            Check(SetupDiSetSelectedDriverW(set, ref dev, ref selected));
            Check(DiInstallDevice(IntPtr.Zero, set, ref dev, ref selected, 0, out bool reboot));
            installed = true;
            return reboot;
        }
        finally
        {
            // Preserve the original exception. The recovery journal remains until
            // the caller has verified restoration, even if this property write fails.
            if (classChanged && !installed)
            {
                try { SetClass(set, ref dev, originalClass); } catch (Win32Exception) { }
            }
            SetupDiDestroyDriverInfoList(set, ref dev, 1);
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    static string GetSection(IntPtr set, ref DeviceData device, ref DriverData driver)
    {
        const int capacity = 65536;
        IntPtr buffer = Marshal.AllocHGlobal(capacity);
        try
        {
            Marshal.WriteInt32(buffer, Marshal.SizeOf<DriverDetail>());
            Check(SetupDiGetDriverInfoDetailW(set, ref device, ref driver, buffer, capacity, out _));
            return Marshal.PtrToStructure<DriverDetail>(buffer).Section;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static void SetClass(IntPtr set, ref DeviceData device, Guid value)
    {
        byte[] bytes = System.Text.Encoding.Unicode.GetBytes(value.ToString("B") + "\0");
        Check(SetupDiSetDeviceRegistryPropertyW(set, ref device, 8, bytes, (uint)bytes.Length));
        device.Class = value;
    }
}
