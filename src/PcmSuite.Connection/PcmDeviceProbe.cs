using PcmHacking;
using PcmSuite.Base.UI.Services;

namespace PcmSuite.Connection;

/// <summary>
/// The device picker's engine (the picker itself is in the Base UI): the device types a program can talk to, and opening a port for Auto Detect and Test through PCM Hammer's device
/// layer. It owns the device it opens, so it is always released again here. The Logger and the flasher use this one probe.
/// </summary>
public sealed class PcmDeviceProbe : IDeviceProbe
{
    private readonly ILogger _logger;

    /// <param name="logger">Where the device layer's messages go. The picker reports results itself, so null drops them.</param>
    public PcmDeviceProbe(ILogger? logger = null) => _logger = logger ?? SilentLogger.Instance;

    public IReadOnlyList<string> SerialDeviceTypes { get; } =
        new[] { ElmDevice.DeviceType, AvtDevice.DeviceType, OBDXProDevice.DeviceType };

    public IReadOnlyList<string> AuxiliaryDeviceTypes { get; } =
        new[] { UsbCanAnalyzerDevice.DeviceType, ElmDevice.DeviceType, AvtDevice.DeviceType, OBDXProDevice.DeviceType };

    public string? PurchaseUrl => DeviceCatalog.Recommended?.PurchaseUrl;

    public async Task<ProbeResult> AutoDetectAsync(string portName)
    {
        Device? device = null;
        try
        {
            (device, bool timedOut) = await DeviceOpener.CreateCoreAsync(new DeviceChoice(false, false, portName, null, null, false), _logger);
            if (timedOut) return new ProbeResult(ProbeStatus.TimedOut);
            return device == null
                ? new ProbeResult(ProbeStatus.NotFound)
                : new ProbeResult(ProbeStatus.Ok, device.GetDeviceType());
        }
        catch (Exception exception)
        {
            return new ProbeResult(ProbeStatus.Error, Message: exception.Message);
        }
        finally
        {
            // AutoDetectSerialDevice opens the port; dispose it so OK / Test / Connect can reopen it.
            DeviceOpener.Dispose(device);
        }
    }

    public async Task<ProbeResult> TestAsync(DeviceProbeTarget target, Action<string> status)
    {
        Device? device = null;
        try
        {
            // Opening can fail or hang just as testing can, so it is inside the try and timed like Auto Detect.
            (device, bool timedOut) = await DeviceOpener.CreateCoreAsync(new DeviceChoice(false, !target.Serial, target.PortName, target.SerialType, target.J2534Device, false), _logger);
            if (timedOut) return new ProbeResult(ProbeStatus.TimedOut);
            if (device == null) return new ProbeResult(ProbeStatus.CouldNotCreate);

            string deviceType = device.GetDeviceType();
            status("Testing " + deviceType + "...");

            // Guard with a timeout: a defunct port (a stale Bluetooth COM port, say) can make Initialize() hang, which would otherwise freeze the dialog.
            Task<bool> initialize = device.Initialize();
            if (!await initialize.AwaitWithTimeout(TimeSpan.FromSeconds(20))) return new ProbeResult(ProbeStatus.TestTimedOut, deviceType);

            return new ProbeResult(initialize.Result ? ProbeStatus.Ok : ProbeStatus.Failed, deviceType);
        }
        catch (Exception exception)
        {
            return new ProbeResult(ProbeStatus.Error, Message: exception.Message);
        }
        finally
        {
            DeviceOpener.Dispose(device);
        }
    }
}
