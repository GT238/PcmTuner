using PcmHacking;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>Creating a device from what the picker reports, the one way for Test and for Connect.</summary>
internal static class HammerDevices
{
    /// <summary>Creates (opens, but does not initialize) the chosen device. A serial choice with no type means Auto Detect. Null when none could be made.</summary>
    public static async Task<Device?> OpenAsync(bool serial, string? port, string? serialType, string? j2534, ILogger logger)
    {
        if (serial)
        {
            if (serialType != null) return DeviceFactory.CreateSerialDevice(port, serialType, logger);

            Task<Device?> detect = DeviceFactory.AutoDetectSerialDevice(port!, logger);
            if (!await detect.AwaitWithTimeout(TimeSpan.FromSeconds(30)))
            {
                _ = detect.ContinueWith(t => { try { if (t.Status == TaskStatus.RanToCompletion) t.Result?.Dispose(); } catch (Exception) { } }, TaskScheduler.Default);
                return null;
            }

            return detect.Result;
        }

        return DeviceFactory.CreateJ2534Device(j2534, logger);
    }
}
