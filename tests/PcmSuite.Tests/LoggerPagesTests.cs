using PcmHacking;
using PcmSuite.Connection;
using PCMLoggerAvalonia.Services;
using PCMLoggerAvalonia.ViewModels;
using Xunit;

namespace PcmSuite.Tests
{
    /// <summary>
    /// The logger pages inside the Tuner (PCM Hammer's logger, taken in). Reading from a real PCM is tested by hand with an adapter
    /// (docs/TESTING.md); these check what can be checked without one.
    /// </summary>
    public class LoggerPagesTests
    {
        private static byte[] Pe(ushort machine)
        {
            byte[] image = new byte[0x100];
            image[0] = (byte)'M';
            image[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(image, 0x3C);
            image[0x80] = (byte)'P';
            image[0x81] = (byte)'E';
            BitConverter.GetBytes(machine).CopyTo(image, 0x84);
            return image;
        }

        [Fact]
        public void A_32_bit_driver_image_is_recognised_by_its_header()
        {
            Assert.True(DriverCheck.IsPe32(Pe(0x014C)));
            Assert.False(DriverCheck.IsPe32(Pe(0x8664)));
            Assert.False(DriverCheck.IsPe32(new byte[10]));
            Assert.False(DriverCheck.IsPe32(new byte[0x100]));
            Assert.False(DriverCheck.IsPe32(Path.Combine(Path.GetTempPath(), "no-such-driver-" + Guid.NewGuid().ToString("N") + ".dll")));
        }

        [Fact]
        public void The_data_files_the_pages_need_ship_with_the_program()
        {
            string folder = Path.Combine(AppContext.BaseDirectory, "LiveData");

            Assert.True(File.Exists(Path.Combine(folder, "Parameters.Standard.xml")));
            Assert.True(File.Exists(Path.Combine(folder, "DiagnosticCodes.txt")));
            Assert.True(File.Exists(Path.Combine(folder, "Overview.LogProfile")));
        }

        [Fact]
        public void The_pages_start_disconnected_with_a_dashboard_and_monitors_ready()
        {
            PlatformPaths.ResourceDirectory = Path.Combine(AppContext.BaseDirectory, "LiveData");

            MainWindowViewModel vm = new();

            Assert.False(vm.IsConnected);
            Assert.False(vm.IsLogging);
            Assert.NotEmpty(vm.Gauges);
            Assert.NotEmpty(vm.Monitors);
            vm.Shutdown();
        }

        private static MainWindowViewModel ViewModelWithParameters(out List<ParameterRow> rows)
        {
            PlatformPaths.ResourceDirectory = Path.Combine(AppContext.BaseDirectory, "LiveData");
            ParameterDatabase database = new(PlatformPaths.ResourceDirectory);
            database.LoadDatabase();

            MainWindowViewModel vm = new();
            vm.PopulateParameterRows(database.ListParametersBySupportedOs(12212156).OrderBy(p => p.Name).ToList());
            rows = vm.ParameterRows.ToList();
            return vm;
        }

        [Fact]
        public void The_gauges_and_strip_chart_follow_the_selected_parameters()
        {
            MainWindowViewModel vm = ViewModelWithParameters(out List<ParameterRow> rows);

            foreach (ParameterRow row in rows.Where(r => r.SelectedConversion != null).Take(17))
            {
                row.Enabled = true;
            }

            Assert.Equal(17, vm.Gauges.Count);
            Assert.Equal(17, vm.Monitors.Sum(m => m.Series.Count));
            Assert.Equal(3, vm.Monitors.Count);
            Assert.All(vm.Monitors, m => Assert.InRange(m.Series.Count, 1, 6));
            Assert.Equal(
                vm.ParameterRows.Where(r => r.Enabled).Select(r => r.Id).OrderBy(x => x),
                vm.Gauges.Select(g => g.ParameterId).OrderBy(x => x));

            // Untick one and it leaves both.
            ParameterRow first = rows.First(r => r.Enabled);
            first.Enabled = false;
            Assert.Equal(16, vm.Gauges.Count);
            Assert.DoesNotContain(vm.Gauges, g => g.ParameterId == first.Id);
            Assert.DoesNotContain(vm.Monitors.SelectMany(m => m.Series), s => s.ParameterId == first.Id);
            vm.Shutdown();
        }

        [Fact]
        public void A_value_ticked_while_viewing_the_chart_brings_that_chart_tab_forward()
        {
            MainWindowViewModel vm = ViewModelWithParameters(out List<ParameterRow> rows);
            List<ParameterRow> usable = rows.Where(r => r.SelectedConversion != null).ToList();
            foreach (ParameterRow row in usable.Take(6))
            {
                row.Enabled = true;
            }

            vm.SelectedMonitor = vm.Monitors.First();
            ParameterRow added = usable[6];
            added.Enabled = true;

            Assert.NotNull(vm.SelectedMonitor);
            Assert.Contains(vm.SelectedMonitor!.Series, s => s.ParameterId == added.Id);
            vm.Shutdown();
        }

        [Fact]
        public void A_recording_is_shown_with_every_one_of_its_columns_and_the_gauges_follow_the_play_head()
        {
            MainWindowViewModel vm = ViewModelWithParameters(out _);

            DateTime start = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
            List<LoggedColumn> columns = new();
            for (int c = 0; c < 9; c++)
            {
                columns.Add(new LoggedColumn("Col" + c, null, "Col" + c, "u"));
            }

            List<DateTime> times = new();
            List<double[]> samples = new();
            for (int r = 0; r < 10; r++)
            {
                times.Add(start.AddSeconds(r));
                samples.Add(Enumerable.Range(0, 9).Select(c => c * 100.0 + r).ToArray());
            }

            vm.StartPlayback(new LoggedData(columns, times, samples, 0), "test.csv");

            Assert.True(vm.IsPlayback);
            Assert.Equal(9, vm.Gauges.Count);
            Assert.Equal(9, vm.Monitors.Sum(m => m.Series.Count));
            Assert.Equal("309", vm.Gauges.First(g => g.ParameterId == "Col3").ValueText.Replace(".00", "").Replace(".0", ""));

            vm.PlaybackSeconds = 2;   // the play-head moves, and the gauges with it
            Assert.Equal("302", vm.Gauges.First(g => g.ParameterId == "Col3").ValueText.Replace(".00", "").Replace(".0", ""));
            vm.Shutdown();
        }

        [Fact]
        public void Gauges_keep_the_dashboards_order_and_places_and_other_values_go_in_a_strip_below()
        {
            MainWindowViewModel vm = ViewModelWithParameters(out List<ParameterRow> rows);

            // Selected in alphabetical order, as the Parameters list has them.
            foreach (string id in new[] { "EngineSpeed", "ThrottlePosition", "MAFSensor", "AcceleratorPedalPosition" })
            {
                ParameterRow? row = rows.FirstOrDefault(r => r.Id == id);
                if (row != null) { row.Enabled = true; }
            }

            List<string> ids = vm.Gauges.Select(g => g.ParameterId).ToList();
            Assert.True(ids.IndexOf("EngineSpeed") < ids.IndexOf("ThrottlePosition"));
            Assert.True(ids.IndexOf("ThrottlePosition") < ids.IndexOf("MAFSensor"));

            GaugeTile speed = vm.Gauges.First(g => g.ParameterId == "EngineSpeed");
            Assert.Equal(0.0, speed.Left);
            Assert.Equal(0.0, speed.Top);

            // A value the dashboard has no place for sits under all of them.
            GaugeTile? extra = vm.Gauges.FirstOrDefault(g => g.ParameterId == "AcceleratorPedalPosition");
            if (extra != null)
            {
                Assert.True(extra.Top >= vm.Gauges.Where(g => g != extra).Max(g => g.Top + g.RelHeight) - 1e-9);
            }

            vm.Shutdown();
        }

        [Fact]
        public void A_saved_setup_brings_back_the_values_the_units_and_the_layout()
        {
            MainWindowViewModel first = ViewModelWithParameters(out List<ParameterRow> rows);
            foreach (ParameterRow row in rows.Where(r => r.SelectedConversion != null).Take(9))
            {
                row.Enabled = true;
            }

            ParameterRow zoomed = rows.First(r => r.Enabled);
            zoomed.Zoom = true;

            // Move a gauge, as a drag would.
            GaugeTile moved = first.Gauges[2];
            moved.Left = 0.31;
            moved.Top = 0.42;
            first.NoteGaugeMoved(moved);

            string path = Path.Combine(Path.GetTempPath(), "setup-" + Guid.NewGuid().ToString("N") + ".plz");
            try
            {
                PcmHacking.PlzFormat.Save(path, first.BuildSetupPackage("test.plz"));

                MainWindowViewModel second = ViewModelWithParameters(out List<ParameterRow> others);
                second.ApplySetup(PcmHacking.PlzFormat.Load(path), "test.plz");

                Assert.Equal(
                    rows.Where(r => r.Enabled).Select(r => r.Id).OrderBy(x => x),
                    others.Where(r => r.Enabled).Select(r => r.Id).OrderBy(x => x));
                Assert.True(others.First(r => r.Id == zoomed.Id).Zoom);
                Assert.Equal(first.Gauges.Count, second.Gauges.Count);
                Assert.Equal(first.Monitors.Select(m => m.Title), second.Monitors.Select(m => m.Title));

                GaugeTile same = second.Gauges.First(g => g.ParameterId == moved.ParameterId);
                Assert.Equal(0.31, same.Left, 3);
                Assert.Equal(0.42, same.Top, 3);
                second.Shutdown();
            }
            finally
            {
                File.Delete(path);
            }

            first.Shutdown();
        }

        [Fact]
        public void A_gauge_that_was_moved_stays_where_it_was_put_when_values_are_ticked()
        {
            MainWindowViewModel vm = ViewModelWithParameters(out List<ParameterRow> rows);
            foreach (ParameterRow row in rows.Where(r => r.SelectedConversion != null).Take(6))
            {
                row.Enabled = true;
            }

            GaugeTile moved = vm.Gauges[1];
            moved.Left = 0.55;
            moved.Top = 0.1;
            vm.NoteGaugeMoved(moved);
            string id = moved.ParameterId;

            rows.First(r => !r.Enabled && r.SelectedConversion != null).Enabled = true;

            GaugeTile after = vm.Gauges.First(g => g.ParameterId == id);
            Assert.Equal(0.55, after.Left, 3);
            vm.Shutdown();
        }
    }
}
