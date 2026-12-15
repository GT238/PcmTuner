using System.Globalization;

namespace PcmSuite.Tuning.Core.Parsers;

/// <summary>
/// A Motorola S-record file (S19, S28, S37, .srec, .mot), or an Intel HEX file (.hex) read into the same shape: lines of hex that carry bytes for given addresses.
/// S1, S2 and S3 lines hold data with 16-, 24- and 32-bit addresses; S0 is a header, S5/S6 are counts and S7 to S9 end the file.
/// Every line's checksum is checked, and a file with a bad line is refused as a whole rather than read part-way.
/// </summary>
public sealed class SRecordFile
{
    /// <summary>The data lines in file order, each a start address and its bytes.</summary>
    public IReadOnlyList<(uint Address, byte[] Bytes)> Records { get; }

    /// <summary>The text of the S0 header, when there is one.</summary>
    public string Header { get; }

    internal SRecordFile(List<(uint, byte[])> records, string header)
    {
        this.Records = records;
        this.Header = header;
    }

    /// <summary>Parse the text of an S-record file. Throws <see cref="FormatException"/> naming the line that is wrong.</summary>
    public static SRecordFile Parse(string text)
    {
        // An Intel HEX file starts with ':'; it is read into the same shape, so every caller takes either format.
        if (text.TrimStart().StartsWith(':'))
        {
            return IntelHexFile.Parse(text);
        }

        List<(uint, byte[])> records = new();
        string header = string.Empty;
        int lineNumber = 0;
        foreach (string raw in text.Split('\n'))
        {
            lineNumber++;
            string line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length < 10 || line[0] != 'S' || !char.IsDigit(line[1]))
            {
                throw new FormatException($"Line {lineNumber} is not an S-record line.");
            }

            byte[] bytes;
            try
            {
                if (line.Length % 2 != 0)
                {
                    throw new FormatException();
                }

                bytes = Convert.FromHexString(line[2..]);
            }
            catch (FormatException)
            {
                throw new FormatException($"Line {lineNumber} has characters that are not hexadecimal, or an odd length.");
            }

            // bytes: count, address, data..., checksum. The count covers everything after itself.
            if (bytes[0] != bytes.Length - 1)
            {
                throw new FormatException($"Line {lineNumber} has the wrong length.");
            }

            int sum = 0;
            for (int i = 0; i < bytes.Length - 1; i++)
            {
                sum += bytes[i];
            }

            if ((byte)~sum != bytes[^1])
            {
                throw new FormatException($"Line {lineNumber} has a bad checksum.");
            }

            int addressBytes = line[1] switch
            {
                '0' or '1' or '9' => 2,
                '2' or '8' => 3,
                '3' or '7' => 4,
                '5' => 2,
                '6' => 3,
                _ => throw new FormatException($"Line {lineNumber} has an unknown record type S{line[1]}."),
            };

            if (bytes.Length < 2 + addressBytes)
            {
                throw new FormatException($"Line {lineNumber} is too short for its address.");
            }

            uint address = 0;
            for (int i = 0; i < addressBytes; i++)
            {
                address = (address << 8) | bytes[1 + i];
            }

            byte[] data = bytes[(1 + addressBytes)..^1];
            switch (line[1])
            {
                case '0':
                    header = System.Text.Encoding.ASCII.GetString(data).TrimEnd('\0', ' ');
                    break;
                case '1' or '2' or '3':
                    records.Add((address, data));
                    break;
            }
        }

        if (records.Count == 0)
        {
            throw new FormatException("The file has no data lines.");
        }

        return new SRecordFile(records, header);
    }

    /// <summary>Parse a file from disk.</summary>
    public static SRecordFile Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>The lowest address that has data.</summary>
    public uint LowestAddress => this.Records.Min(r => r.Address);

    /// <summary>One past the highest address that has data.</summary>
    public long EndAddress => this.Records.Max(r => (long)r.Address + r.Bytes.Length);

    /// <summary>Total bytes of data (a byte written twice counts twice).</summary>
    public long ByteCount => this.Records.Sum(r => (long)r.Bytes.Length);

    /// <summary>
    /// The data as separate runs, each a start address and the bytes that follow it, with lines that touch joined up.
    /// Where two lines cover the same address the later one wins, as when the file is loaded into memory.
    /// </summary>
    public IReadOnlyList<(uint Address, byte[] Bytes)> Ranges()
    {
        SortedDictionary<long, byte> map = new();
        foreach ((uint address, byte[] bytes) in this.Records)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                map[address + i] = bytes[i];
            }
        }

        List<(uint, byte[])> runs = new();
        long start = -1;
        List<byte> current = new();
        long previous = -2;
        foreach ((long address, byte value) in map)
        {
            if (address != previous + 1)
            {
                if (start >= 0)
                {
                    runs.Add(((uint)start, current.ToArray()));
                }

                start = address;
                current = new List<byte>();
            }

            current.Add(value);
            previous = address;
        }

        if (start >= 0)
        {
            runs.Add(((uint)start, current.ToArray()));
        }

        return runs;
    }

    /// <summary>
    /// The data placed in an image of <paramref name="size"/> bytes (or, when it is zero, the smallest of 256 KiB, 512 KiB, 1 MiB,
    /// 2 MiB or 4 MiB that holds it), with every address the file does not mention set to <paramref name="fill"/> (0xFF, as in erased flash).
    /// </summary>
    public byte[] ToImage(int size = 0, byte fill = 0xFF)
    {
        if (size == 0)
        {
            size = new[] { 0x40000, 0x80000, 0x100000, 0x200000, 0x400000 }.FirstOrDefault(s => s >= this.EndAddress);
            if (size == 0)
            {
                throw new InvalidOperationException($"The data reaches 0x{this.EndAddress:X}, which is beyond 4 MiB.");
            }
        }

        if (this.EndAddress > size)
        {
            throw new InvalidOperationException($"The data reaches 0x{this.EndAddress:X}, beyond the {size:N0}-byte image.");
        }

        byte[] image = new byte[size];
        Array.Fill(image, fill);
        foreach ((uint address, byte[] bytes) in this.Records)
        {
            Array.Copy(bytes, 0, image, address, bytes.Length);
        }

        return image;
    }

    /// <summary>Format bytes as S3 lines (32-bit addresses), 32 data bytes to a line, ending with an S7 line. For tests and exporting.</summary>
    public static string Format(uint address, byte[] data, string header = "")
    {
        System.Text.StringBuilder text = new();
        text.AppendLine(Line('0', 0, System.Text.Encoding.ASCII.GetBytes(header), 2));
        for (int offset = 0; offset < data.Length; offset += 32)
        {
            int n = Math.Min(32, data.Length - offset);
            text.AppendLine(Line('3', address + (uint)offset, data[offset..(offset + n)], 4));
        }

        text.AppendLine(Line('7', 0, Array.Empty<byte>(), 4));
        return text.ToString();
    }

    private static string Line(char type, uint address, byte[] data, int addressBytes)
    {
        byte[] body = new byte[1 + addressBytes + data.Length + 1];
        body[0] = (byte)(body.Length - 1);
        for (int i = 0; i < addressBytes; i++)
        {
            body[1 + i] = (byte)(address >> (8 * (addressBytes - 1 - i)));
        }

        Array.Copy(data, 0, body, 1 + addressBytes, data.Length);
        int sum = 0;
        for (int i = 0; i < body.Length - 1; i++)
        {
            sum += body[i];
        }

        body[^1] = (byte)~sum;
        return "S" + type + Convert.ToHexString(body).ToString(CultureInfo.InvariantCulture);
    }
}
