using PcmHacking;
using PcmSuite.Tune.Live;
using Xunit;
using PcmSuite.Tune;

namespace PcmSuite.Tests
{
    /// <summary>
    /// The Live session against PCM Hammer's simulated PCM: no adapter and no vehicle. It checks the connecting, the list of values the PCM
    /// can report, the profile and the refusals; reading real values from a car is tested by hand (TESTING_PROCEDURE.md).
    /// </summary>
    public class LiveSessionTests
    {
        private static readonly LiveInterface Simulated = new(LiveInterfaceKind.Serial, "Mock Port", "Simulated PCM");

        private static LiveSession NewSession(List<string>? messages = null)
        {
            LiveSession session = new(null, (_, logger) => Task.FromResult<Device?>(new MockDevice(new MockPort(logger), logger)));
            if (messages != null)
            {
                session.Status += messages.Add;
            }

            return session;
        }

        [Fact]
        public async Task Connects_to_the_simulated_PCM_and_lists_what_it_can_report()
        {
            List<string> messages = new();
            using LiveSession session = NewSession(messages);

            bool connected = await session.ConnectAsync(Simulated);

            Assert.True(connected, string.Join(" | ", messages));
            Assert.True(session.IsConnected);
            Assert.NotEqual(0u, session.OsId);
            Assert.NotEmpty(session.Parameters);
            Assert.All(session.Parameters, p => Assert.NotEmpty(p.UnitOptions));
        }

        [Fact]
        public async Task The_starting_profile_switches_some_values_on()
        {
            using LiveSession session = NewSession();
            await session.ConnectAsync(Simulated);

            Assert.Contains(session.Parameters, p => p.Enabled);
        }

        [Fact]
        public async Task Start_refuses_when_no_value_is_chosen_or_nothing_is_connected()
        {
            List<string> messages = new();
            using LiveSession idle = NewSession(messages);
            Assert.False(idle.Start());

            using LiveSession session = NewSession(messages);
            await session.ConnectAsync(Simulated);
            foreach (LiveParameter p in session.Parameters)
            {
                p.Enabled = false;
            }

            Assert.False(session.Start());
            Assert.False(session.IsLogging);
            Assert.Contains(messages, m => m.Contains("at least one value"));
        }

        [Fact]
        public async Task Disconnect_lets_go_and_clears_the_list()
        {
            using LiveSession session = NewSession();
            await session.ConnectAsync(Simulated);

            await session.DisconnectAsync();

            Assert.False(session.IsConnected);
            Assert.False(session.IsLogging);
            Assert.Empty(session.Parameters);
        }

        [Fact]
        public async Task A_device_that_will_not_open_is_reported_not_thrown()
        {
            List<string> messages = new();
            using LiveSession session = new(null, (_, _) => Task.FromResult<Device?>(null));
            session.Status += messages.Add;

            bool connected = await session.ConnectAsync(Simulated);

            Assert.False(connected);
            Assert.Contains(messages, m => m.StartsWith("Could not open"));
        }
    }

    /// <summary>The Live page's view model over the same simulated PCM.</summary>
    public class LiveViewModelTests
    {
        private static LiveViewModel NewViewModel()
        {
            LiveSession session = new(null, (_, logger) => Task.FromResult<Device?>(new MockDevice(new MockPort(logger), logger)));
            return new LiveViewModel(session);
        }

        [Fact]
        public async Task Connecting_fills_the_list_and_disconnecting_empties_it()
        {
            using LiveViewModel vm = NewViewModel();
            vm.SelectedInterface = new LiveInterface(LiveInterfaceKind.Serial, "Mock Port", "Simulated PCM");

            await vm.ConnectAsync();

            Assert.True(vm.IsConnected);
            Assert.NotEmpty(vm.Rows);
            Assert.NotEmpty(vm.Connection);

            await vm.DisconnectAsync();

            Assert.False(vm.IsConnected);
            Assert.Empty(vm.Rows);
        }

        [Fact]
        public async Task The_search_box_and_the_chosen_filter_narrow_the_list()
        {
            using LiveViewModel vm = NewViewModel();
            vm.SelectedInterface = new LiveInterface(LiveInterfaceKind.Serial, "Mock Port", "Simulated PCM");
            await vm.ConnectAsync();
            int all = vm.Rows.Count;
            string word = vm.Rows[0].Name.Split(' ')[0];

            vm.Filter = word;
            Assert.All(vm.Rows, r => Assert.Contains(word, r.Name, StringComparison.OrdinalIgnoreCase));
            Assert.True(vm.Rows.Count <= all);

            vm.Filter = string.Empty;
            vm.OnlyChosen = true;
            Assert.All(vm.Rows, r => Assert.True(r.Enabled));

            vm.Filter = "no value is called this";
            Assert.Empty(vm.Rows);
        }

        [Fact]
        public async Task Recording_before_reading_is_refused_with_a_message()
        {
            using LiveViewModel vm = NewViewModel();
            vm.SelectedInterface = new LiveInterface(LiveInterfaceKind.Serial, "Mock Port", "Simulated PCM");
            await vm.ConnectAsync();
            vm.LogFolderProvider = () => Path.Combine(Path.GetTempPath(), "pcmtuner-live-test-" + Guid.NewGuid().ToString("N"));

            await vm.StartRecordingAsync();

            Assert.False(vm.IsRecording);
            Assert.Contains("Start reading", vm.Status);
        }
    }
}
