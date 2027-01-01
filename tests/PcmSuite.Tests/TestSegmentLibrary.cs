using System.Security.Cryptography;
using System.Text.Json.Nodes;
using PcmSuite.Tuning.Core.Catalogue;

namespace PcmSuite.Tests;

/// <summary>
/// A small segment library folder made from PCM Hammer's P59 test file (OS 12592433): its segments are cut from that file at the catalogue's
/// addresses, so a base with them wiped must come back as the file. Shared by the wizard tests and the online library tests.
/// </summary>
public sealed class TestSegmentLibrary : IDisposable
{
    public TestSegmentLibrary()
    {
        this.Folder = Path.Combine(Path.GetTempPath(), "PcmTunerTestLibrary_" + Guid.NewGuid().ToString("N"));
        this.Original = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P59_1024KiB_12592433.bin"));
        Directory.CreateDirectory(Path.Combine(this.Folder, "os"));
        Directory.CreateDirectory(Path.Combine(this.Folder, "segments"));
        JsonObject root = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "library-os-12592433.json")))!.AsObject();
        JsonObject composition = new();
        foreach (KeyValuePair<string, JsonNode?> kind in root["kinds"]!.AsObject())
        {
            byte[] bytes = kind.Value!["ranges"]!.AsArray()
                .SelectMany(r => this.Original.Skip(r![0]!.GetValue<int>()).Take(r[1]!.GetValue<int>() - r[0]!.GetValue<int>() + 1)).ToArray();
            string id = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            File.WriteAllBytes(Path.Combine(this.Folder, "segments", id + ".bin"), bytes);
            this.IdOfKind[kind.Key] = id;
            composition[kind.Key] = id;
            kind.Value["options"] = new JsonArray(new JsonObject
            {
                ["id"] = id, ["part_number"] = "12592433", ["part_number_hex"] = "00C0", ["cvn"] = "ABCD", ["gm_record"] = "match",
                ["length"] = bytes.Length, ["reads"] = 1, ["file"] = $"segments/{id}.bin", ["available"] = true, ["label"] = kind.Key,
            });
        }

        root["stock_compositions"] = new JsonArray(new JsonObject { ["reads"] = 1, ["segments"] = composition });
        File.WriteAllText(Path.Combine(this.Folder, "os", "12592433.json"), root.ToJsonString());
        File.WriteAllText(Path.Combine(this.Folder, "index.json"), new JsonObject
        {
            ["format"] = "tuning-files-segment-library", ["format_version"] = 1,
            ["os"] = new JsonArray(new JsonObject
            {
                ["os_id"] = "12592433", ["families"] = new JsonArray("P59"), ["rating"] = "thin", ["offered"] = false, ["stock_reads"] = 1,
                ["manifest"] = "os/12592433.json",
            }),
        }.ToJsonString());
    }

    public string Folder { get; }

    public byte[] Original { get; }

    public Dictionary<string, string> IdOfKind { get; } = new();

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.Folder, true);
        }
        catch (IOException)
        {
        }
    }
}
