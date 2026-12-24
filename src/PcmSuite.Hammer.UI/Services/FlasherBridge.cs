using System.Reflection;
using PcmHacking;
using PCMHammerAvalonia.ViewModels;

namespace PcmSuite.Hammer.UI.Services;

/// <summary>
/// The one place that reaches into PCM Hammer's flasher view-model for what it does not offer publicly: giving it a device to use, letting go of the
/// current one, and reconnecting the saved one. PCM Hammer's own device picker is the only thing that calls these today, and our picker (in the Base)
/// has to do the same. This is a stop-gap that goes away when the two projects share a repository and the methods can simply be made public.
/// A test (<c>FlasherBridgeTests</c>) fails when a PCM Hammer update renames any of them, so the break shows up at the pin bump and not at the bench.
/// </summary>
public sealed class FlasherBridge
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly MainWindowViewModel _flasher;
    private readonly MethodInfo _use = Find(nameof(Use), "InitializeDeviceAndVehicle", typeof(Device), typeof(bool));
    private readonly MethodInfo _release = Find(nameof(Release), "ReleaseVehicle");
    private readonly MethodInfo _reconnect = Find(nameof(ReconnectSavedAsync), "ReconnectSavedDeviceAsync", typeof(bool));
    private readonly FieldInfo _log = typeof(MainWindowViewModel).GetField("_logger", Private)
        ?? throw new MissingMemberException("PCM Hammer's flasher view-model no longer has _logger (needed by FlasherBridge).");

    public FlasherBridge(MainWindowViewModel flasher) => _flasher = flasher;

    /// <summary>The flasher's own logger, so what the device layer says shows in its Results and Debug logs.</summary>
    public ILogger Logger => (ILogger)_log.GetValue(_flasher)!;

    /// <summary>Makes the flasher use this device. The device must already be opened and initialized.</summary>
    public void Use(Device device, bool enable4x) => _use.Invoke(_flasher, new object[] { device, enable4x });

    /// <summary>Lets go of the current device, so a picker can open its port.</summary>
    public void Release() => _release.Invoke(_flasher, null);

    /// <summary>Opens the device saved in PCM Hammer's settings again.</summary>
    public Task ReconnectSavedAsync(bool enable4x) => (Task)_reconnect.Invoke(_flasher, new object[] { enable4x })!;

    /// <summary>Whether every member the bridge needs still exists (what the test checks).</summary>
    public static void Verify() => _ = new FlasherBridge(null!);

    private static MethodInfo Find(string ours, string name, params Type[] args) =>
        typeof(MainWindowViewModel).GetMethod(name, Private, null, args, null)
            ?? throw new MissingMethodException("PCM Hammer's flasher view-model no longer has " + name + " (needed by FlasherBridge." + ours + ").");
}
