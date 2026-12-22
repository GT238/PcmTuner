using PcmHacking;

namespace PcmSuite.Tests;

/// <summary>A PCM Hammer logger that drops everything, for asking its FileValidator questions in tests.</summary>
internal sealed class NullLogger : ILogger
{
    public void AddUserMessage(string message) { }
    public void AddDebugMessage(string message) { }
    public void StatusUpdateActivity(string activity) { }
    public void StatusUpdateTimeRemaining(string remaining) { }
    public void StatusUpdatePercentDone(string percent) { }
    public void StatusUpdateRetryCount(string retries) { }
    public void StatusUpdateProgressBar(double completed, bool visible) { }
    public void StatusUpdateKbps(string kbps) { }
    public void StatusUpdateTransferRate(double? kbps) { }
    public void StatusUpdateReset() { }
    public void StatusUpdateReset(string unused) { }
}
