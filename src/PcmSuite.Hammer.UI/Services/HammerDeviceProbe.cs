using PcmHacking;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>
/// The flasher's side of the device picker (which lives in the Base UI): the device types it can talk to, and opening a port for Auto Detect and Test through
/// PCM Hammer's device layer. It owns the open device, so it is always released again here. The same checks the Logger's probe makes; the two will share
/// one when the device layer gets a library of its own.
/// </summary>
public sealed class HammerDeviceProbe : IDeviceProbe
{
    private readonly ILogger _logger;

    public HammerDeviceProbe(ILogger logger) => _logger = logger;

    public IReadOnlyList<string> SerialDeviceTypes { get; } =
        new[] { ElmDevice.DeviceType, AvtDevice.DeviceType, OBDXProDevice.DeviceType };

    public IReadOnlyList<string> AuxiliaryDeviceTypes { get; } = Array.Empty<string>();

    public string? PurchaseUrl => DeviceCatalog.Recommended?.PurchaseUrl;

    public async Task<ProbeResult> AutoDetectAsync(string portName)
    {
        Device? device = null;
        try
        {
            Task<Device?> detect = DeviceFactory.AutoDetectSerialDevice(portName, _logger);
            if (!await detect.AwaitWithTimeout(TimeSpan.FromSeconds(30)))
            {
                DisposeWhenFinished(detect);
                return new ProbeResult(ProbeStatus.TimedOut);
            }

            device = detect.Result;
            return device == null ? new ProbeResult(ProbeStatus.NotFound) : new ProbeResult(ProbeStatus.Ok, device.GetDeviceType());
        }
        catch (Exception exception)
        {
            return new ProbeResult(ProbeStatus.Error, Message: exception.Message);
        }
        finally
        {
            try { device?.Dispose(); }
            catch (Exception) { /* nothing can catch this later, and the scan is already over */ }
        }
    }

    public async Task<ProbeResult> TestAsync(DeviceProbeTarget target, Action<string> status)
    {
        Device? device = null;
        try
        {
            device = await HammerDevices.OpenAsync(target.Serial, target.PortName, target.SerialType, target.J2534Device, _logger);
            if (device == null) return new ProbeResult(ProbeStatus.CouldNotCreate);

            string deviceType = device.GetDeviceType();
            status("Testing " + deviceType + "...");
            Task<bool> initialize = device.Initialize();
            if (!await initialize.AwaitWithTimeout(TimeSpan.FromSeconds(20)))
                return new ProbeResult(ProbeStatus.TestTimedOut, deviceType);

            return new ProbeResult(initialize.Result ? ProbeStatus.Ok : ProbeStatus.Failed, deviceType);
        }
        catch (Exception exception)
        {
            return new ProbeResult(ProbeStatus.Error, Message: exception.Message);
        }
        finally
        {
            try { device?.Dispose(); }
            catch (Exception) { /* nothing can catch this later, and the test is already over */ }
        }
    }

    // If a scan finishes after we gave up on it, close what it opened so the port is not left held.
    private static void DisposeWhenFinished(Task<Device?> detect) =>
        _ = detect.ContinueWith(
            t =>
            {
                try
                {
                    if (t.IsFaulted) _ = t.Exception;
                    else if (t.Status == TaskStatus.RanToCompletion) t.Result?.Dispose();
                }
                catch (Exception) { /* nothing is waiting on this any more */ }
            },
            TaskScheduler.Default);
}
