using System.Runtime.InteropServices;
using PcmHacking;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Connection;

/// <summary>What the device picker offers to choose from: the serial ports that are present and the installed J2534 drivers.</summary>
public static class DeviceLists
{
    /// <summary>J2534 pass-through drivers only exist on Windows.</summary>
    public static bool IsJ2534Supported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>The serial ports present now, in the picker's own form.</summary>
    public static IReadOnlyList<DevicePort> Ports(ILogger logger) =>
        PortDiscovery.GetPorts(logger).Select(p => new DevicePort(p.PortName, p.Name)).ToList();

    /// <summary>The installed J2534 drivers (Windows only; empty elsewhere, and when they cannot be listed).</summary>
    public static IReadOnlyList<string> J2534Names(ILogger logger)
    {
        if (!IsJ2534Supported) return Array.Empty<string>();
        try { return J2534DeviceFinder.FindInstalledJ2534DLLs(logger).Select(d => d.Name).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    /// <summary>The serial port to use when none was chosen: a USB or ACM one (an OBDX and similar) before a legacy port. Null when no serial port is present.</summary>
    public static string? PreferredPort()
    {
        List<SerialPortInfo> ports = PortDiscovery.GetPorts(new SilentLogger()).ToList();
        if (ports.Count == 0) return null;

        SerialPortInfo? preferred = ports.FirstOrDefault(p =>
            (p.PortName ?? string.Empty).IndexOf("ACM", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (p.PortName ?? string.Empty).IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0);

        return (preferred ?? ports[0]).PortName;
    }
}
