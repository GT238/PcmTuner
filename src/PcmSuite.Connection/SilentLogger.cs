using PcmHacking;

namespace PcmSuite.Connection;

/// <summary>An <see cref="ILogger"/> that drops everything, for the device probes (the picker reports their results itself).</summary>
public sealed class SilentLogger : ILogger
{
    public static readonly SilentLogger Instance = new();

    public void AddUserMessage(string message) { }
    public void AddDebugMessage(string message) { }
    public void StatusUpdateActivity(string activity) { }
    public void StatusUpdateTimeRemaining(string remaining) { }
    public void StatusUpdatePercentDone(string percent) { }
    public void StatusUpdateRetryCount(string retries) { }
    public void StatusUpdateProgressBar(double completed, bool visible) { }
    public void StatusUpdateKbps(string Kbps) { }
    public void StatusUpdateTransferRate(double? kbps) { }
    public void StatusUpdateReset() { }
}
