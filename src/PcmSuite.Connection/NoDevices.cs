#if !PCM_DEVICES
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PcmHacking
{
    // Stand-ins for PCM Hammer's Windows-only device layer (PcmLibraryWindowsApi and J2534DotNet), so the logger pages build on every system.
    // They find no devices, so on other systems the pages open but cannot connect.

    public class SerialPortInfo
    {
        public string? PortName { get; set; }

        public string? Name { get; set; }
    }

    public static class PortDiscovery
    {
        public static IEnumerable<SerialPortInfo> GetPorts(ILogger logger) => Array.Empty<SerialPortInfo>();
    }

    public sealed class J2534Driver
    {
        public string Name { get; set; } = string.Empty;

        public string FunctionLibrary { get; set; } = string.Empty;
    }

    public static class J2534DeviceFinder
    {
        public static List<J2534Driver> FindInstalledJ2534DLLs(ILogger logger) => new();
    }

    public static class DeviceFactory
    {
        public static Device? CreateJ2534Device(string? deviceType, ILogger logger) => null;

        public static Task<Device?> AutoDetectSerialDevice(string serialPortName, ILogger logger) => Task.FromResult<Device?>(null);

        public static Device? CreateSerialDevice(string? serialPortName, string? serialPortDeviceType, ILogger logger) => null;
    }
}
#endif
