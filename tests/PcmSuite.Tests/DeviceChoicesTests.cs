using PcmSuite.Base.UI.Services;
using Xunit;

namespace PcmSuite.Tests;

public class DeviceChoicesTests
{
    [Fact]
    public void AChoiceReachesEveryListenerWithItsSource()
    {
        object? seenSource = null;
        DeviceChoice? seen = null;
        void Listener(object source, DeviceChoice choice) { seenSource = source; seen = choice; }
        DeviceChoices.Chosen += Listener;
        try
        {
            object me = new();
            DeviceChoice sent = new(false, false, "COM3", "OBDX Pro", null, true);
            DeviceChoices.Publish(me, sent);
            Assert.Same(me, seenSource);
            Assert.Equal(sent, seen);
        }
        finally { DeviceChoices.Chosen -= Listener; }
    }

    [Fact]
    public void PublishingWithNobodyListeningDoesNothing() =>
        DeviceChoices.Publish(new object(), new DeviceChoice(true, false, null, null, null, false));
}
