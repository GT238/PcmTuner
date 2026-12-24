namespace PcmSuite.Base.UI.Services;

/// <summary>A program part that can hold the one adapter: the Logger while it is connected, the flasher while it has a device.</summary>
public interface IDeviceUser
{
    /// <summary>What to call it in a message ("The Logger", "The flasher").</summary>
    string Name { get; }

    /// <summary>True while it has the adapter open.</summary>
    bool HoldsDevice { get; }

    /// <summary>
    /// Lets go of the adapter so another part can open it. Returns false, and keeps it, when it cannot be let go of safely (the flasher in the middle of a read or write).
    /// <paramref name="reason"/> says why when it returns false.
    /// </summary>
    Task<bool> ReleaseDeviceAsync(Action<string> reason);
}

/// <summary>
/// One adapter, several users. Only one part of the program may have it open, so a part asks here before it opens the adapter: whoever holds it is asked to let go,
/// and if the holder cannot (a flash is running), the new one is refused. Nothing is opened or closed here; the parts do that themselves.
/// </summary>
public static class DeviceArbiter
{
    private static IDeviceUser? _owner;

    /// <summary>The part that last got the adapter (it may have let go since; see <see cref="IDeviceUser.HoldsDevice"/>).</summary>
    public static IDeviceUser? Owner => _owner;

    /// <summary>Why the last request was refused, in words for the person.</summary>
    public static string? Refusal { get; private set; }

    /// <summary>True when a part other than <paramref name="user"/> has the adapter open right now.</summary>
    public static bool HeldByAnother(IDeviceUser user) => _owner is { } owner && owner != user && owner.HoldsDevice;

    /// <summary>Asks for the adapter. The holder, if it is another part, is asked to let go first. Returns false (and sets <see cref="Refusal"/>) when it will not.</summary>
    public static async Task<bool> AcquireAsync(IDeviceUser user)
    {
        Refusal = null;
        if (_owner is { } owner && owner != user && owner.HoldsDevice)
        {
            string? why = null;
            if (!await owner.ReleaseDeviceAsync(text => why = text))
            {
                Refusal = why ?? owner.Name + " is using the adapter.";
                return false;
            }
        }

        _owner = user;
        return true;
    }

    /// <summary>Forgets the owner (for tests, and for a program that starts over).</summary>
    public static void Reset()
    {
        _owner = null;
        Refusal = null;
    }
}
