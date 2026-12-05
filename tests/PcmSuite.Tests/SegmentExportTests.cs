using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>Saving a calibration segment as a file, and putting it back: the bytes, the sidecar, and the refusals.</summary>
public class SegmentExportTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-segments-" + Guid.NewGuid().ToString("N"));

    public SegmentExportTests() => Directory.CreateDirectory(this.scratch);

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.scratch, true);
        }
        catch
        {
            // A leftover temp folder is not worth failing a test over.
        }
    }

    private static byte[] Image(out IReadOnlyList<SegmentInfo> segments)
    {
        byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 3);
        segments = ChecksumCalculator.ReadSegments(image, requireP01Signature: false);
        return image;
    }

    [Fact]
    public void Build_TakesTheWholeSegmentWithItsChecksumWord()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentInfo segment = segments[3];

        SegmentFragment fragment = SegmentFiles.Build(image, segment, @"C:\bins\My Tune (1).bin", "12212156", null);

        Assert.Equal((long)segment.ChecksumAddress, fragment.SourceOffset);
        Assert.Equal((int)segment.ByteCount + 2, fragment.Bytes.Length);
        Assert.Equal(image.AsSpan((int)fragment.SourceOffset, fragment.Bytes.Length).ToArray(), fragment.Bytes);
        Assert.EndsWith(SegmentFiles.FragmentSuffix, fragment.FileName);
        Assert.DoesNotContain(' ', fragment.FileName);
        Assert.DoesNotContain('(', fragment.FileName);
        Assert.Contains("my-tune-1", fragment.FileName);
    }

    [Fact]
    public void Build_WritesASidecarThatSaysItIsNotAWholeBin()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentFragment fragment = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);

        using JsonDocument json = JsonDocument.Parse(fragment.SidecarJson);
        JsonElement root = json.RootElement;

        Assert.Equal(SegmentFiles.Format, root.GetProperty("format").GetString());
        Assert.False(root.GetProperty("flashable").GetBoolean());
        Assert.Equal("12212156", root.GetProperty("sourceOs").GetString());
        Assert.Equal(1, root.GetProperty("segmentIndex").GetInt32());
        Assert.Equal("Engine Calibration", root.GetProperty("segmentName").GetString());
        Assert.Equal(fragment.SourceOffset, root.GetProperty("sourceOffset").GetInt64());
        Assert.Equal((long)fragment.Bytes.Length, root.GetProperty("length").GetInt64());
        Assert.Contains("not a whole BIN", root.GetProperty("note").GetString());
        Assert.Equal("0x" + image[segments[1].ChecksumAddress].ToString("X2") + image[segments[1].ChecksumAddress + 1].ToString("X2"),
                     root.GetProperty("storedChecksum").GetString());
    }

    [Fact]
    public void Build_RefusesTheWholeImageEntry()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);

        Assert.Throws<ArgumentException>(() => SegmentFiles.Build(image, segments[0], "stock.bin", "12212156", null));
        Assert.False(SegmentFiles.CanExport(segments[0], image));
    }

    [Fact]
    public void AChangedSegment_CanBePutBackByteForByte()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentInfo segment = segments[2];
        SegmentFragment fragment = SegmentFiles.Build(image, segment, "stock.bin", "12212156", null);
        string path = this.Write(fragment);

        byte[] edited = (byte[])image.Clone();
        edited[segment.StartAddress + 10] ^= 0xFF;
        Assert.NotEqual(image, edited);

        Assert.True(SegmentFiles.TryReadSidecar(path, File.ReadAllBytes(path), edited, out FragmentSidecar? sidecar, out string problem), problem);
        SegmentFiles.Place(edited, sidecar!, File.ReadAllBytes(path));

        Assert.Equal(image, edited);
    }

    [Fact]
    public void TryReadSidecar_RefusesAFileThatDoesNotMatchItsSidecar()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentFragment fragment = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);
        string path = this.Write(fragment, trim: 2);
        byte[] bytes = File.ReadAllBytes(path);

        Assert.False(SegmentFiles.TryReadSidecar(path, bytes, image, out _, out string problem));
        Assert.Contains("sidecar", problem);
    }

    [Fact]
    public void TryReadSidecar_RefusesAFragmentWithNoSidecar()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentFragment fragment = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);
        string path = Path.Combine(this.scratch, fragment.FileName);
        File.WriteAllBytes(path, fragment.Bytes);
        byte[] bytes = File.ReadAllBytes(path);

        Assert.False(SegmentFiles.TryReadSidecar(path, bytes, image, out _, out string problem));
        Assert.Contains("sidecar", problem);
    }

    [Fact]
    public void TryReadSidecar_RefusesASegmentThatDoesNotCoverTheSameRange()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentFragment fragment = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);
        string path = this.Write(fragment);

        JsonObject sidecar = JsonNode.Parse(fragment.SidecarJson)!.AsObject();
        sidecar["sourceOffset"] = 0x9000;
        File.WriteAllText(Path.ChangeExtension(path, ".json"), sidecar.ToJsonString());

        Assert.False(SegmentFiles.TryReadSidecar(path, File.ReadAllBytes(path), image, out _, out string problem));
        Assert.Contains("covers", problem);
    }

    [Fact]
    public void TryReadSidecar_RefusesTheWholeImageEntry()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentFragment fragment = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);
        string path = this.Write(fragment);

        JsonObject sidecar = JsonNode.Parse(fragment.SidecarJson)!.AsObject();
        sidecar["segmentIndex"] = 0;
        File.WriteAllText(Path.ChangeExtension(path, ".json"), sidecar.ToJsonString());

        Assert.False(SegmentFiles.TryReadSidecar(path, File.ReadAllBytes(path), image, out _, out string problem));
        Assert.Contains("whole-image", problem);
    }

    [Fact]
    public void ViewModel_OffersEveryCalibrationSegmentButNotTheWholeImage()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentExportViewModel model = new("stock.bin", image);

        Assert.True(model.HasSegments);
        Assert.Equal(segments.Count - 1, model.Segments.Count);
        Assert.DoesNotContain(model.Segments, row => row.Segment.Index == 0);
    }

    [Fact]
    public async Task Save_WritesAFragmentAndSidecarForEveryTickedSegment_AndNeverOverwrites()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentExportViewModel model = new("stock.bin", image);
        model.SelectAll();

        await model.SaveAsync(this.scratch);
        Assert.Equal(model.Segments.Count, model.SelectedCount);

        string[] firstBins = Directory.GetFiles(this.scratch, "*" + SegmentFiles.FragmentSuffix);
        Assert.Equal(segments.Count - 1, firstBins.Length);
        Assert.Equal(firstBins.Length, Directory.GetFiles(this.scratch, "*.json").Length);

        await model.SaveAsync(this.scratch);
        Assert.Equal(firstBins.Length * 2, Directory.GetFiles(this.scratch, "*" + SegmentFiles.FragmentSuffix).Length);
        Assert.Equal(firstBins.Length * 2, Directory.GetFiles(this.scratch, "*.json").Length);
    }

    [Fact]
    public async Task Save_AFailingSidecarWriteLeavesNoFragmentBehind()
    {
        byte[] image = Image(out IReadOnlyList<SegmentInfo> segments);
        SegmentExportViewModel model = new("stock.bin", image);
        model.SelectAll();
        SegmentFragment first = SegmentFiles.Build(image, segments[1], "stock.bin", "12212156", null);

        // The first segment's sidecar name is taken by a directory, so writing the sidecar fails. A fragment left
        // without its sidecar can never be put back, so none may be left on disk.
        Directory.CreateDirectory(Path.Combine(this.scratch, Path.ChangeExtension(first.FileName, ".json")));

        await model.SaveAsync(this.scratch);

        Assert.StartsWith("Could not save the segments", model.Status);
        Assert.False(File.Exists(Path.Combine(this.scratch, first.FileName)));
    }

    private string Write(SegmentFragment fragment, int trim = 0)
    {
        string path = Path.Combine(this.scratch, fragment.FileName);
        File.WriteAllBytes(path, trim == 0 ? fragment.Bytes : fragment.Bytes[..^trim]);
        File.WriteAllText(Path.ChangeExtension(path, ".json"), fragment.SidecarJson);
        return path;
    }
}

/// <summary>Putting a saved segment back through the Tune tab: the OS and range checks, and undo.</summary>
// The Tuner reads its data folders from environment variables, which are shared by the whole process, so this must not
// run at the same time as the other tests that set them.
[Collection("ScratchEnvironment")]
public class SegmentPlaceTests : IDisposable
{
    private readonly string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-place-" + Guid.NewGuid().ToString("N"));

    public SegmentPlaceTests() => Directory.CreateDirectory(this.scratch);

    public void Dispose()
    {
        try
        {
            Directory.Delete(this.scratch, true);
        }
        catch
        {
            // A leftover temp folder is not worth failing a test over.
        }
    }

    [Fact]
    public async Task ASavedSegment_IsPutBackIntoTheSameBin_AndCanBeUndone()
    {
        string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", this.scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", this.scratch);
        try
        {
            byte[] image = SyntheticPcm.Stock(SyntheticPcm.P01Size, 12212156, 4);

            // An ASCII OS id outside the calibration segments, so the swap guard can identify the OS; zero the rest
            // of that area so no later random 8-digit run can be mistaken for it.
            Encoding.ASCII.GetBytes("12212156\0").CopyTo(image, 0x7F000);
            Array.Clear(image, 0x7F008, SyntheticPcm.P01Size - 0x7F008 - 2);
            image[0x7FFFE] = 0x4A;
            image[0x7FFFF] = 0xFC;

            string binPath = Path.Combine(this.scratch, "stock.bin");
            await File.WriteAllBytesAsync(binPath, image);

            IReadOnlyList<SegmentInfo> segments = ChecksumCalculator.ReadSegments(image, requireP01Signature: false);
            SegmentInfo segment = segments[2];
            SegmentFragment fragment = SegmentFiles.Build(image, segment, "stock.bin", "12212156", null);
            string fragmentPath = Path.Combine(this.scratch, fragment.FileName);
            await File.WriteAllBytesAsync(fragmentPath, fragment.Bytes);
            await File.WriteAllTextAsync(Path.ChangeExtension(fragmentPath, ".json"), fragment.SidecarJson);

            TuneViewModel tune = new();
            await tune.OpenBinAsync(binPath);
            Assert.NotNull(tune.BinData);

            int at = (int)segment.StartAddress + 10;
            tune.BinData![at] ^= 0xFF;

            Assert.True(await tune.PlaceFragmentAsync(fragmentPath), tune.Status);
            Assert.Equal(image[at], tune.BinData[at]);
            Assert.True(tune.CanUndoSwap);
            Assert.Contains("Put", tune.Status);

            await tune.UndoSwapAsync();
            Assert.Equal((byte)(image[at] ^ 0xFF), tune.BinData[at]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMSUITE_DATA", oldData);
            Environment.SetEnvironmentVariable("PCMSUITE_DOCS", oldDocs);
        }
    }
}
