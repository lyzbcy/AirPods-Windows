using System.Text.Json;
using AirPodsBuddy.Transport;

// This first entry point is deliberately read-only. No device identifier is
// printed or put in a process command line. No automatic radio discovery occurs.
if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
    throw new PlatformNotSupportedException("Windows x64 is required");
if (args.Length != 1 || args[0] != "inspect")
    throw new ArgumentException("Usage: DriverTool inspect; pass the exact radio in AIRPODS_BUDDY_RADIO");
string instance = Environment.GetEnvironmentVariable("AIRPODS_BUDDY_RADIO")
    ?? throw new ArgumentException("An exact owner-selected USB radio is required");
var snapshot = AdapterDriverBinding.Read(instance);
Console.WriteLine(JsonSerializer.Serialize(new
{
    operation = "inspect", snapshot.Inf, snapshot.Class, snapshot.Service,
    snapshot.Version, bluetoothUsb = snapshot.Service.Equals("BTHUSB", StringComparison.OrdinalIgnoreCase),
    mutated = false
}));
