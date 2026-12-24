using PcmSuite.Base.UI.Services;
using Xunit;

namespace PcmSuite.Tests;

public class DeviceArbiterTests
{
    private sealed class User : IDeviceUser
    {
        public User(string name) => Name = name;
        public string Name { get; }
        public bool HoldsDevice { get; set; }
        public bool CanRelease { get; set; } = true;
        public int Releases { get; private set; }

        public Task<bool> ReleaseDeviceAsync(Action<string> reason)
        {
            Releases++;
            if (!CanRelease) { reason(Name + " is busy."); return Task.FromResult(false); }
            HoldsDevice = false;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task AFreeAdapterIsGivenToTheFirstToAsk()
    {
        DeviceArbiter.Reset();
        var logger = new User("The Logger");
        Assert.True(await DeviceArbiter.AcquireAsync(logger));
        Assert.Same(logger, DeviceArbiter.Owner);
        Assert.Equal(0, logger.Releases);
    }

    [Fact]
    public async Task TheHolderIsAskedToLetGoBeforeAnotherGetsIt()
    {
        DeviceArbiter.Reset();
        var logger = new User("The Logger");
        var flasher = new User("The flasher");
        await DeviceArbiter.AcquireAsync(logger);
        logger.HoldsDevice = true;

        Assert.True(await DeviceArbiter.AcquireAsync(flasher));
        Assert.Equal(1, logger.Releases);
        Assert.False(logger.HoldsDevice);
        Assert.Same(flasher, DeviceArbiter.Owner);
    }

    [Fact]
    public async Task ABusyHolderKeepsTheAdapter_AndTheNewOneIsToldWhy()
    {
        DeviceArbiter.Reset();
        var flasher = new User("The flasher") { CanRelease = false };
        var logger = new User("The Logger");
        await DeviceArbiter.AcquireAsync(flasher);
        flasher.HoldsDevice = true;

        Assert.False(await DeviceArbiter.AcquireAsync(logger));
        Assert.Same(flasher, DeviceArbiter.Owner);
        Assert.True(flasher.HoldsDevice);
        Assert.Equal("The flasher is busy.", DeviceArbiter.Refusal);
    }

    [Fact]
    public async Task AHolderThatHasLetGoIsNotAskedAgain_AndAskingTwiceIsHarmless()
    {
        DeviceArbiter.Reset();
        var logger = new User("The Logger");
        var flasher = new User("The flasher");
        await DeviceArbiter.AcquireAsync(logger);      // owner, but never connected

        Assert.True(await DeviceArbiter.AcquireAsync(flasher));
        Assert.Equal(0, logger.Releases);
        Assert.True(await DeviceArbiter.AcquireAsync(flasher));
        Assert.False(DeviceArbiter.HeldByAnother(flasher));
        Assert.False(DeviceArbiter.HeldByAnother(logger));
    }
}
