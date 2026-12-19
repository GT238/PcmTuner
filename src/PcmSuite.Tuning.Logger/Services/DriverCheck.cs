using System;
using System.IO;
using System.Linq;
using PcmHacking;

namespace PCMLoggerAvalonia.Services;

/// <summary>
/// A J2534 driver is a DLL loaded into this program, so a 32-bit driver cannot be used by a 64-bit program. Most drivers install under
/// "Program Files (x86)" because they are 32-bit. Found on a real OBDX Pro: connecting through its J2534 driver failed with only
/// "Could not initialize J2534", while its serial entry worked.
/// </summary>
public static class DriverCheck
{
    /// <summary>Why the named driver cannot be loaded here, or null when it can (or when it cannot be looked up).</summary>
    public static string? Problem(string? driverName, ILogger logger)
    {
        if (!Environment.Is64BitProcess || string.IsNullOrEmpty(driverName))
        {
            return null;
        }

        try
        {
            var driver = J2534DeviceFinder.FindInstalledJ2534DLLs(logger).FirstOrDefault(d => d.Name == driverName);
            return driver != null && IsPe32(driver.FunctionLibrary)
                ? "This J2534 driver is 32-bit and the Tuner is 64-bit, so it cannot load the driver. If the same adapter can be used as a serial (COM) device, choose that in Select OBD2 Device."
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>True when a DLL file is a 32-bit (x86) image, read from its header. False when it is 64-bit or cannot be read.</summary>
    public static bool IsPe32(string? path)
    {
        try
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            using FileStream stream = File.OpenRead(path);
            byte[] head = new byte[4096];
            int read = stream.Read(head, 0, head.Length);
            return IsPe32(head.AsSpan(0, read));
        }
        catch
        {
            return false;
        }
    }

    public static bool IsPe32(ReadOnlySpan<byte> image)
    {
        // "MZ", then the offset of the "PE\0\0" signature at 0x3C, then the machine type: 0x014C is x86.
        if (image.Length < 0x40 || image[0] != 'M' || image[1] != 'Z')
        {
            return false;
        }

        int pe = BitConverter.ToInt32(image.Slice(0x3C, 4));
        if (pe < 0 || pe + 6 > image.Length || image[pe] != 'P' || image[pe + 1] != 'E' || image[pe + 2] != 0 || image[pe + 3] != 0)
        {
            return false;
        }

        return BitConverter.ToUInt16(image.Slice(pe + 4, 2)) == 0x014C;
    }
}
