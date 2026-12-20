using System.Globalization;
using System.Net;

namespace PracticeHud.ServerPlugin;

internal static class PracticeAddress
{
    // Launch flags are a prerequisite. The live local-player check still applies on each tick and shot.
    public static bool CanActivate(string processName, string[] args) =>
        processName.Equals("cs2", StringComparison.OrdinalIgnoreCase) &&
        args.Contains("-insecure", StringComparer.OrdinalIgnoreCase) &&
        !args.Contains("-secure", StringComparer.OrdinalIgnoreCase) &&
        !args.Contains("-dedicated", StringComparer.OrdinalIgnoreCase);

    public static bool IsLoopback(string? address, out string state)
    {
        state = "address-empty";
        if (string.IsNullOrWhiteSpace(address)) return false;
        const string prefix = "loopback:";
        if (address.Equals("loopback", StringComparison.OrdinalIgnoreCase) ||
            (address.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
             ushort.TryParse(address.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            state = "sampling-loopback";
            return true;
        }
        if (!IPAddress.TryParse(address, out var ip))
        {
            if (!IPEndPoint.TryParse(address, out var ep))
            {
                state = "address-unknown";
                return false;
            }
            ip = ep.Address;
        }
        if (IPAddress.IsLoopback(ip)) { state = "sampling-local-ip"; return true; }
        state = ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) ? "address-unspecified" : "address-not-loopback";
        return false;
    }
}
