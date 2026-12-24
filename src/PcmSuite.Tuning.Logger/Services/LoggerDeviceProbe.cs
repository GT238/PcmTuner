using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using PcmHacking;
using PcmSuite.Base.UI.Services;

namespace PCMLoggerAvalonia.Services;

/// <summary>
/// The Logger's side of the device picker (which lives in the Base UI): the device types it can talk to, and opening a port for
/// Auto Detect and Test through PCM Hammer's device layer. It owns the open device, so it is always released again here.
/// </summary>
public sealed class LoggerDeviceProbe : IDeviceProbe
{
    // The probes log through this; the picker reports results itself, so the messages are dropped.
    private readonly ILogger _logger = new StatusLogger(_ => { }, _ => { });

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
            // Bound the scan: a defunct or busy port can make the open / probe sequence hang.
            Task<Device?> detectTask = DeviceFactory.AutoDetectSerialDevice(portName, _logger);
            if (!await detectTask.AwaitWithTimeout(TimeSpan.FromSeconds(30)))
            {
                DisposeWhenFinished(detectTask);
                return new ProbeResult(ProbeStatus.TimedOut);
            }

            device = detectTask.Result;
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
            try { device?.Dispose(); }
            catch (Exception) { /* nothing can catch this later, and the scan is already over */ }
        }
    }

    public async Task<ProbeResult> TestAsync(DeviceProbeTarget target, Action<string> status)
    {
        Device? device = null;
        try
        {
            // Opening can fail or hang just as testing can, so it is inside the try and timed like Auto Detect.
            if (target.Serial)
            {
                if (target.SerialType == null)
                {
                    Task<Device?> detectTask = DeviceFactory.AutoDetectSerialDevice(target.PortName!, _logger);
                    if (!await detectTask.AwaitWithTimeout(TimeSpan.FromSeconds(30)))
                    {
                        DisposeWhenFinished(detectTask);
                        return new ProbeResult(ProbeStatus.TimedOut);
                    }

                    device = detectTask.Result;
                }
                else
                {
                    device = DeviceFactory.CreateSerialDevice(target.PortName, target.SerialType, _logger);
                }
            }
            else
            {
#if !LINUX_CLI
                device = DeviceFactory.CreateJ2534Device(target.J2534Device, _logger);
#endif
            }

            if (device == null)
            {
                return new ProbeResult(ProbeStatus.CouldNotCreate);
            }

            string deviceType = device.GetDeviceType();
            status("Testing " + deviceType + "...");

            // Guard with a timeout: a defunct port (a stale Bluetooth COM port, say) can make
            // Initialize() hang, which would otherwise freeze the dialog.
            Task<bool> initializeTask = device.Initialize();
            if (!await initializeTask.AwaitWithTimeout(TimeSpan.FromSeconds(20)))
            {
                return new ProbeResult(ProbeStatus.TestTimedOut, deviceType);
            }

            return new ProbeResult(initializeTask.Result ? ProbeStatus.Ok : ProbeStatus.Failed, deviceType);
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
    private static void DisposeWhenFinished(Task<Device?> detectTask)
    {
        _ = detectTask.ContinueWith(
            t =>
            {
                try
                {
                    if (t.IsFaulted)
                    {
                        _ = t.Exception;
                    }
                    else if (t.Status == TaskStatus.RanToCompletion)
                    {
                        t.Result?.Dispose();
                    }
                }
                catch (Exception)
                {
                    // Nothing is waiting on this any more.
                }
            },
            TaskScheduler.Default);
    }
}
