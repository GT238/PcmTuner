using PcmHacking;

namespace PcmSuite.Tune.Live
{
    /// <summary>Passes the library's messages on: plain ones to the status line, technical ones to the debug list.</summary>
    internal sealed class LiveLogger : ILogger
    {
        private readonly Action<string> user;
        private readonly Action<string> debug;

        public LiveLogger(Action<string> user, Action<string> debug)
        {
            this.user = user;
            this.debug = debug;
        }

        public void AddUserMessage(string message) => this.user(message);

        public void AddDebugMessage(string message) => this.debug(message);

        // The progress readouts belong to flashing; reading values has none.
        public void StatusUpdateActivity(string activity) { }

        public void StatusUpdateTimeRemaining(string remaining) { }

        public void StatusUpdatePercentDone(string percent) { }

        public void StatusUpdateRetryCount(string retries) { }

        public void StatusUpdateProgressBar(double completed, bool visible) { }

        public void StatusUpdateKbps(string Kbps) { }

        public void StatusUpdateReset() { }
    }
}
