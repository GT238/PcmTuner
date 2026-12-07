using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tuning.Core.Seeker
{
    /// <summary>Where an axis (the RPM or load headings of a table) is kept, relative to the table so it follows the table from one OS to the next.</summary>
    public sealed class AxisSignature
    {
        /// <summary>Added to the table's address to get the first heading's address (negative when the axis sits before the table).</summary>
        public int Delta { get; set; }

        public int Count { get; set; }

        public int ElementBits { get; set; } = 16;

        public bool Signed { get; set; }

        public int Stride { get; set; }

        public string Scaling { get; set; } = "X";

        public int Decimals { get; set; }
    }

    /// <summary>What to look for to find one table in a BIN, and what the table is once found.</summary>
    public sealed class TableSignature
    {
        public string Name { get; set; } = "";

        public string Category { get; set; } = "";

        public string SubCategory { get; set; } = "";

        public string Description { get; set; } = "";

        /// <summary>The code that loads the table's address, see <see cref="CodePattern"/>.</summary>
        public string Pattern { get; set; } = "";

        /// <summary>Added to the address the code holds.</summary>
        public int Offset { get; set; }

        /// <summary>When the pattern matches more than once, which match is the table's (1 = the first). 0 means it must match once.</summary>
        public int UseHit { get; set; }

        public int Rows { get; set; } = 1;

        public int Columns { get; set; } = 1;

        public int ElementBits { get; set; } = 8;

        public bool Signed { get; set; }

        public string Scaling { get; set; } = "X";

        public string Units { get; set; } = "";

        public int Decimals { get; set; } = 2;

        /// <summary>For one on/off flag: the bit mask of the stored number.</summary>
        public uint Mask { get; set; }

        public int OutputType { get; set; } = 2;

        public string XUnits { get; set; } = "";

        public string YUnits { get; set; } = "";

        /// <summary>Fixed headings for the columns/rows, separated by commas, when they are not stored in the BIN.</summary>
        public string XLabels { get; set; } = "";

        public string YLabels { get; set; } = "";

        public AxisSignature? XAxis { get; set; }

        public AxisSignature? YAxis { get; set; }

        /// <summary>How many BINs of different OSs showed this signature to find this table (1 = only the one it was learned from).</summary>
        public int Support { get; set; } = 1;

        [JsonIgnore]
        public CodePattern Compiled => this.compiled ??= CodePattern.Parse(this.Pattern);

        private CodePattern? compiled;
    }

    /// <summary>The signatures of one family of PCMs, loaded from and saved to a JSON file.</summary>
    public sealed class SignatureLibrary
    {
        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };

        /// <summary>For example "P01/P59 (GM 512 KiB and 1 MiB PCMs)".</summary>
        public string Platform { get; set; } = "";

        /// <summary>Where the signatures came from, shown to the user: the OS IDs of the BINs they were learned from.</summary>
        public string Source { get; set; } = "";

        public string Notes { get; set; } = "";

        /// <summary>The BIN sizes (in bytes) this library applies to. Empty means any.</summary>
        public List<int> BinSizes { get; set; } = new();

        /// <summary>The OS IDs of the BINs the Tuner learned these signatures from itself (see <see cref="SignatureTrainer"/>), so each OS is learned once.</summary>
        public List<string> LearnedFrom { get; set; } = new();

        public List<TableSignature> Signatures { get; set; } = new();

        public bool AppliesTo(byte[] bin) => this.BinSizes.Count == 0 || this.BinSizes.Contains(bin.Length);

        public string ToJson() => JsonSerializer.Serialize(this, Json);

        /// <summary>Writes the file whole or not at all: to a temporary file first, then moved over the old one, so a crash cannot leave half a library.</summary>
        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, this.ToJson());
            File.Move(temp, path, overwrite: true);
        }

        /// <summary>
        /// Takes the other library's signatures: one for a table this library does not have is added, and one for a table it has replaces it only when
        /// more OSs agree on it. Equal support keeps what is here.
        /// </summary>
        public (int Added, int Improved) MergeFrom(SignatureLibrary other)
        {
            Dictionary<string, int> index = new(StringComparer.Ordinal);
            for (int i = 0; i < this.Signatures.Count; i++)
            {
                index.TryAdd(SignatureLearner.Key(this.Signatures[i].Name), i);
            }

            int added = 0, improved = 0;
            foreach (TableSignature s in other.Signatures)
            {
                string key = SignatureLearner.Key(s.Name);
                if (!index.TryGetValue(key, out int at))
                {
                    this.Signatures.Add(s);
                    index[key] = this.Signatures.Count - 1;
                    added++;
                }
                else if (s.Support > this.Signatures[at].Support)
                {
                    this.Signatures[at] = s;
                    improved++;
                }
            }

            foreach (int size in other.BinSizes.Where(z => !this.BinSizes.Contains(z)))
            {
                this.BinSizes.Add(size);
            }

            foreach (string id in other.LearnedFrom.Where(z => !this.LearnedFrom.Contains(z)))
            {
                this.LearnedFrom.Add(id);
            }

            return (added, improved);
        }

        /// <summary>One library from several that apply to the same BIN (the ones that ship and the ones the Tuner learned), the best-supported signature for each table.</summary>
        public static SignatureLibrary Combine(IEnumerable<SignatureLibrary> libraries)
        {
            SignatureLibrary all = new();
            foreach (SignatureLibrary lib in libraries)
            {
                if (all.Platform.Length == 0)
                {
                    all.Platform = lib.Platform;
                }

                all.MergeFrom(lib);
            }

            return all;
        }

        public static SignatureLibrary Parse(string json) =>
            JsonSerializer.Deserialize<SignatureLibrary>(json, Json) ?? new SignatureLibrary();

        public static SignatureLibrary Load(string path) => Parse(File.ReadAllText(path));

        /// <summary>Every library (*.json) in the folders. A file that cannot be read is skipped and named in <paramref name="problems"/>.</summary>
        public static List<SignatureLibrary> LoadFolders(IEnumerable<string> folders, List<string>? problems = null)
        {
            List<SignatureLibrary> all = new();
            foreach (string folder in folders.Where(Directory.Exists))
            {
                foreach (string file in Directory.GetFiles(folder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        SignatureLibrary lib = Load(file);
                        foreach (TableSignature s in lib.Signatures.ToList())
                        {
                            try
                            {
                                _ = s.Compiled;
                            }
                            catch (FormatException ex)
                            {
                                problems?.Add(Path.GetFileName(file) + ": " + s.Name + ": " + ex.Message);
                                lib.Signatures.Remove(s);
                            }
                        }

                        all.Add(lib);
                    }
                    catch (Exception ex)
                    {
                        problems?.Add(Path.GetFileName(file) + ": " + ex.Message);
                    }
                }
            }

            return all;
        }
    }
}
