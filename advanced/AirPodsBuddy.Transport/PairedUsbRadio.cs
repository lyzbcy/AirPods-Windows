using System.Runtime.Versioning;

namespace AirPodsBuddy.Transport;

// Resolve the radio from the selected classic Bluetooth device's live PnP
// ancestry. A system-wide default or the first attached radio is not evidence
// that the selected device belongs to it.
public static class PairedUsbRadio
{
    public enum State { Ready, TargetAbsent, AmbiguousTarget, UnsupportedRadio, NoCompatibleWinUsb, WinUsbCompatibilityUnavailable }
    public sealed record Resolution(State Status, string? Instance = null);

    static readonly Guid BluetoothClass = new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");

    [SupportedOSPlatform("windows")]
    public static Resolution Resolve(string address) => Resolve(address, () => WindowsPnp.PresentNodes("BTHENUM"),
        WindowsPnp.Ancestors, AdapterDriverBinding.Read, WindowsPnp.IsUsbIpController);

    [SupportedOSPlatform("windows")]
    public static Resolution ResolveForInBoxWinUsb(string address) =>
        RequireInBoxWinUsb(Resolve(address), AdapterDriverBinding.ProbeInBoxWinUsb);

    public static Resolution RequireInBoxWinUsb(Resolution route, Func<string, AdapterDriverBinding.Compatibility> probe)
    {
        if (route.Status != State.Ready || route.Instance is null) return route;
        return probe(route.Instance) switch
        {
            AdapterDriverBinding.Compatibility.Compatible => route,
            AdapterDriverBinding.Compatibility.NoMatch => new(State.NoCompatibleWinUsb),
            _ => new(State.WinUsbCompatibilityUnavailable)
        };
    }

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
}
