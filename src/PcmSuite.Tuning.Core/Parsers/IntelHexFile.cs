namespace PcmSuite.Tuning.Core.Parsers;

/// <summary>
/// An Intel HEX file (.hex, .ihx): lines of <c>:LLAAAATT data CC</c>. Type 00 holds data, 01 ends the file, 02 and 04 set the
/// upper part of the address (segment and linear), and 03 and 05 give a start address, which is ignored here. The result is read
/// as the same kind of address-and-bytes list as an S-record file, so the two share the import and patch code. A bad line
/// refuses the whole file, as with S-records.
/// </summary>
public static class IntelHexFile
{
    public static SRecordFile Parse(string text)
    {
        List<(uint, byte[])> records = new();
        long upper = 0;
        bool ended = false;
        int lineNumber = 0;
        foreach (string raw in text.Split('\n'))
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (ended)
            {
                throw new FormatException($"Line {lineNumber} comes after the end-of-file line.");
            }

            if (line[0] != ':' || line.Length < 11)
            {
                throw new FormatException($"Line {lineNumber} is not an Intel HEX line.");
            }

            byte[] bytes;
            try
            {
                if (line.Length % 2 == 0)
                {
                    throw new FormatException();
                }

                bytes = Convert.FromHexString(line[1..]);
            }
            catch (FormatException)
            {
                throw new FormatException($"Line {lineNumber} has characters that are not hexadecimal, or an odd length.");
            }

            // bytes: count, address (2), type, data..., checksum.
            if (bytes[0] != bytes.Length - 5)
            {
                throw new FormatException($"Line {lineNumber} has the wrong length.");
            }

            int sum = 0;
            foreach (byte b in bytes)
            {
                sum += b;
            }

            if ((sum & 0xFF) != 0)
            {
                throw new FormatException($"Line {lineNumber} has a bad checksum.");
            }

            int offset = (bytes[1] << 8) | bytes[2];
            byte[] data = bytes[4..^1];
            switch (bytes[3])
            {
                case 0x00:
                    if (data.Length > 0)
                    {
                        long address = upper + offset;
                        if (address + data.Length > uint.MaxValue)
                        {
                            throw new FormatException($"Line {lineNumber} reaches beyond a 32-bit address.");
                        }

                        records.Add(((uint)address, data));
                    }

                    break;
                case 0x01:
                    ended = true;
                    break;
                case 0x02 when data.Length == 2:
                    upper = ((data[0] << 8) | data[1]) << 4;
                    break;
                case 0x04 when data.Length == 2:
                    upper = (long)((data[0] << 8) | data[1]) << 16;
                    break;
                case 0x03 or 0x05:
                    break;
                default:
                    throw new FormatException($"Line {lineNumber} has an unknown or malformed record type {bytes[3]:X2}.");
            }
        }

        if (records.Count == 0)
        {
            throw new FormatException("The file has no data lines.");
        }

        return new SRecordFile(records, string.Empty);
    }

    /// <summary>Format bytes as Intel HEX, 32 data bytes to a line with extended linear addresses, ending with the end-of-file line. For tests and exporting.</summary>
    public static string Format(uint address, byte[] data)
    {
        System.Text.StringBuilder text = new();
        long currentUpper = -1;
        for (int done = 0; done < data.Length;)
        {
            long at = address + done;
            if ((at >> 16) != currentUpper)
            {
                currentUpper = at >> 16;
                text.AppendLine(Line(0, 0x04, new[] { (byte)(currentUpper >> 8), (byte)currentUpper }));
            }

            int n = (int)Math.Min(Math.Min(32, data.Length - done), 0x10000 - (at & 0xFFFF));
            text.AppendLine(Line((int)(at & 0xFFFF), 0x00, data[done..(done + n)]));
            done += n;
        }

        text.AppendLine(Line(0, 0x01, Array.Empty<byte>()));
        return text.ToString();
    }

    private static string Line(int address, byte type, byte[] data)
    {
        byte[] body = new byte[data.Length + 5];
        body[0] = (byte)data.Length;
        body[1] = (byte)(address >> 8);
        body[2] = (byte)address;
        body[3] = type;
        Array.Copy(data, 0, body, 4, data.Length);
        int sum = 0;
        for (int i = 0; i < body.Length - 1; i++)
        {
            sum += body[i];
        }

        body[^1] = (byte)(-sum);
        return ":" + Convert.ToHexString(body);
    }
}
