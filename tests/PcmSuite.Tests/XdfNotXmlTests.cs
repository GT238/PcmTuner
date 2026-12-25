using PcmSuite.Tuning.Core.Parsers;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>A definition that is not an XML XDF says so in plain words.</summary>
public class XdfNotXmlTests
{
    [Fact]
    public void Binary_file_gets_a_plain_message()
    {
        string path = Path.Combine(Path.GetTempPath(), "notxml-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            File.WriteAllBytes(path, new byte[] { 0x00, 0x01, 0x9C, 0xFF, 0x10, 0x20, 0x00, 0x00, 0x7F });
            var ex = Assert.ThrowsAny<Exception>(() => XdfParser.Parse(path));
            Assert.Contains("not an XML XDF", ex.Message);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Xml_start_is_recognised_after_a_byte_order_mark()
    {
        string path = Path.Combine(Path.GetTempPath(), "xml-" + Guid.NewGuid().ToString("N") + ".xdf");
        try
        {
            File.WriteAllBytes(path, new byte[] { 0xEF, 0xBB, 0xBF, (byte)'\r', (byte)'\n', (byte)'<', (byte)'X' });
            Assert.True(XdfParser.StartsLikeXml(path));
        }
        finally { File.Delete(path); }
    }
}
