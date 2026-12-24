#if HAMMER_UI
using PcmSuite.Hammer.UI.Services;
using Xunit;

namespace PcmSuite.Tests;

public class FlasherBridgeTests
{
    // The bridge reaches three private members of PCM Hammer's flasher view-model. If an update to PCM Hammer renames or changes one, this fails at the pin bump,
    // not at the bench. When the two projects share a repository the members become public and the bridge, and this test, go away.
    [Fact]
    public void EveryMemberTheBridgeNeedsStillExistsInPcmHammer()
    {
        FlasherBridge.Verify();
    }
}
#endif
