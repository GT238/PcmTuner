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
    }
}
