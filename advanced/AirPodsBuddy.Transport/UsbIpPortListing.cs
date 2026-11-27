using System.Text.RegularExpressions;

namespace AirPodsBuddy.Transport;

public enum UsbIpExportKind { Radio, Microphone }

public static class UsbIpPortListing
{
    public static string BusId(UsbIpExportKind kind) => kind switch
    {
        UsbIpExportKind.Radio => "1-1",
        UsbIpExportKind.Microphone => "1-2",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    // Pinned usbip-win2 0.9.8.1 'port' output. Match complete endpoints,
    // never a substring or the virtual hub port alone.
    public static int? FindLoopback(string listing, int tcpPort, UsbIpExportKind kind = UsbIpExportKind.Radio)
    {
        if (tcpPort is < 1024 or > 65535) throw new ArgumentOutOfRangeException(nameof(tcpPort));
        string expected = FormattableString.Invariant($"-> usbip://127.0.0.1:{tcpPort}/{BusId(kind)}");
        int? current = null, match = null;
        foreach (string raw in listing.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Port ", StringComparison.Ordinal))
            {
                var header = Regex.Match(line, @"^Port ([0-9]{2,3}): device in use at ");
                current = header.Success && int.TryParse(header.Groups[1].Value, out int port) &&
                    port is >= 1 and <= 255 ? port : null;
            }
            if (line != expected) continue;
            if (current is null || match is not null)
                throw new InvalidDataException("USB/IP endpoint has a missing or ambiguous virtual port");
            match = current;
        }
        return match;
    }
}
