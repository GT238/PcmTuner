using PcmHacking;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Connection;

/// <summary>What opening a device gave: the device, ready to use, or in <see cref="Problem"/> why not (in words for the person). Nothing is left open when it failed.</summary>
public sealed record OpenResult(Device? Device, string? Problem);

/// <summary>
/// Opens and initializes the interface a person chose, the one way for the Logger, the flasher and the picker's Test. Every wait is bounded (a defunct or busy port can make
/// the open or the probe hang), and a device that opened but could not be used is closed again, so the port is free for the next try.
/// </summary>
public static class DeviceOpener
{
    private static readonly TimeSpan DetectTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan InitializeTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Creates the device for <paramref name="choice"/> (opens it, but does not initialize it). A serial choice with no device type means Auto Detect. Null when none could be made
    /// or the scan timed out (what a late scan opened is closed when it finishes). A serial choice needs a port name.
    /// </summary>
    public static async Task<Device?> CreateAsync(DeviceChoice choice, ILogger logger) => (await CreateCoreAsync(choice, logger)).Device;

    /// <summary>Like <see cref="CreateAsync"/>, and says whether a null came from the scan timing out (as opposed to nothing being there).</summary>
    internal static async Task<(Device? Device, bool TimedOut)> CreateCoreAsync(DeviceChoice choice, ILogger logger)
    {
        if (choice.UseJ2534)
        {
#if !LINUX_CLI
            return (DeviceFactory.CreateJ2534Device(choice.J2534Device, logger), false);
#else
            return (null, false);
#endif
        }

        if (choice.SerialDeviceType != null) return (DeviceFactory.CreateSerialDevice(choice.PortName, choice.SerialDeviceType, logger), false);

        Task<Device?> detect = DeviceFactory.AutoDetectSerialDevice(choice.PortName!, logger);
        if (await detect.AwaitWithTimeout(DetectTimeout)) return (detect.Result, false);

        DisposeWhenFinished(detect);
        return (null, true);
    }

    /// <summary>
    /// Creates the device for <paramref name="choice"/> and initializes it. <paramref name="status"/> is told what is happening ("Opening ...", "Detecting ...") for a status line.
    /// </summary>
    public static async Task<OpenResult> OpenAsync(DeviceChoice choice, ILogger logger, Action<string>? status = null)
    {
        if (choice.NoInterface) return new OpenResult(null, "No interface selected - use Select OBD2 Device.");

        Device? device = null;
        try
        {
            if (choice.UseJ2534)
            {
                string? driverProblem = DriverCheck.Problem(choice.J2534Device, logger);
                if (driverProblem != null) return new OpenResult(null, driverProblem);

                status?.Invoke($"Opening J2534 device {choice.J2534Device}...");
                device = await CreateAsync(choice, logger);
                if (device == null) return new OpenResult(null, "Could not open the selected J2534 device.");
            }
            else
            {
                if (string.IsNullOrEmpty(choice.PortName)) return new OpenResult(null, "No serial port is chosen - use Select OBD2 Device.");

                status?.Invoke(choice.SerialDeviceType == null ? $"Detecting device on {choice.PortName}..." : $"Opening {choice.SerialDeviceType} on {choice.PortName}...");
                device = await CreateAsync(choice, logger);
                if (device == null) return new OpenResult(null, $"No supported interface found on {choice.PortName}.");
            }

            Task<bool> initialize = device.Initialize();
            if (!await initialize.AwaitWithTimeout(InitializeTimeout))
            {
                Dispose(device);
                return new OpenResult(null, $"{device.GetDeviceType()} did not respond.");
            }

            if (!initialize.Result)
            {
                Dispose(device);
                return new OpenResult(null, $"Could not initialize {device.GetDeviceType()}.");
            }

            return new OpenResult(device, null);
        }
        catch (Exception exception)
        {
            Dispose(device);
            return new OpenResult(null, "Could not open the device: " + exception.Message);
        }
    }

    internal static void Dispose(Device? device)
    {
        try { device?.Dispose(); }
        catch (Exception) { /* the port is being given up regardless */ }
    }

    // If a scan finishes after we gave up on it, close what it opened so the port is not left held.
    private static void DisposeWhenFinished(Task<Device?> detect)
    {
        _ = detect.ContinueWith(
            t =>
            {
                try
                {
                    if (t.IsFaulted) _ = t.Exception;
                    else if (t.Status == TaskStatus.RanToCompletion) t.Result?.Dispose();
                }
                catch (Exception)
                {
                    // Nothing is waiting on this any more.
                }
            },
            TaskScheduler.Default);
    }
}
