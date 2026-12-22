using PcmHacking;

namespace PcmSuite.Tune;

/// <summary>An <see cref="ILogger"/> that keeps nothing: for checks that must not write to the screen or a log.</summary>
internal sealed class SilentLogger : ILogger
{
    public void AddUserMessage(string message)
    {
    }

    public void AddDebugMessage(string message)
    {
    }

    public void StatusUpdateActivity(string activity)
    {
    }

    public void StatusUpdateTimeRemaining(string remaining)
    {
    }

    public void StatusUpdatePercentDone(string percent)
    {
    }

    public void StatusUpdateRetryCount(string retries)
    {
    }

    public void StatusUpdateProgressBar(double completed, bool visible)
    {
    }

    public void StatusUpdateKbps(string kbps)
    {
    }

    public void StatusUpdateTransferRate(double? kbps)
    {
    }

    public void StatusUpdateReset()
    {
    }

    public void StatusUpdateReset(string unused)
    {
    }
}
