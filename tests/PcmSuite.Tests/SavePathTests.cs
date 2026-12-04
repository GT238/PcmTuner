using PcmSuite.Tune;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// The save path writes the BIN that gets flashed, so a failed or misapplied save matters more than its size suggests.
/// These are the cases the single happy-path test did not cover: overwrite, a write that cannot finish, and a BIN opened
/// while the save is running.
/// </summary>
// These tests point the Tuner at a scratch folder through environment variables, which are shared by the whole process, so they must not run at the same time.
[Collection("ScratchEnvironment")]
public class SavePathTests
{
    [Fact]
    public Task SaveAs_Overwriting_ReplacesTheFile_AndLeavesNoTemporaryFile() => WithScratch(async scratch =>
    {
        string bin = Path.Combine(scratch, "in.bin");
        await File.WriteAllBytesAsync(bin, new byte[512 * 1024]);
        string saved = Path.Combine(scratch, "out.bin");
        await File.WriteAllBytesAsync(saved, new byte[8]);          // old, shorter file in the way

        TuneViewModel tune = new();
        await tune.OpenBinAsync(bin);
        tune.BinData![0x9000] = 0x42;

        await tune.SaveAsAsync(saved);

        Assert.Equal(512 * 1024, new FileInfo(saved).Length);
        Assert.Equal(0x42, (await File.ReadAllBytesAsync(saved))[0x9000]);
        Assert.Empty(Directory.GetFiles(scratch, "*.tmp-*"));
    });

    [Fact]
    public Task SaveAs_WhenTheDestinationCannotBeReplaced_ReportsFailure_AndLeavesNoTemporaryFile() => WithScratch(async scratch =>
    {
        string bin = Path.Combine(scratch, "in.bin");
        await File.WriteAllBytesAsync(bin, new byte[512 * 1024]);
        string saved = Path.Combine(scratch, "out.bin");
        Directory.CreateDirectory(saved);                            // a directory where the file should go

        TuneViewModel tune = new();
        await tune.OpenBinAsync(bin);

        await tune.SaveAsAsync(saved);

        Assert.StartsWith("Save failed", tune.Status);
        Assert.True(Directory.Exists(saved));
        Assert.Empty(Directory.GetFiles(scratch, "*.tmp-*"));
    });

    [Fact]
    public Task SaveAs_WhenTheDestinationIsLocked_LeavesTheOldFileIntact() => WithScratch(async scratch =>
    {
        if (!OperatingSystem.IsWindows())
        {
            return;   // Windows sharing rules are what refuse the replace; on Unix a rename over the open file would succeed.
        }

        string bin = Path.Combine(scratch, "in.bin");
        await File.WriteAllBytesAsync(bin, new byte[512 * 1024]);
        string saved = Path.Combine(scratch, "out.bin");
        byte[] old = { 1, 2, 3, 4, 5, 6, 7, 8 };
        await File.WriteAllBytesAsync(saved, old);

        TuneViewModel tune = new();
        await tune.OpenBinAsync(bin);

        using (FileStream hold = new(saved, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await tune.SaveAsAsync(saved);
        }

        Assert.StartsWith("Save failed", tune.Status);
        Assert.Equal(old, await File.ReadAllBytesAsync(saved));      // the old file is still whole
        Assert.Empty(Directory.GetFiles(scratch, "*.tmp-*"));
    });

    [Fact]
    public Task ApplySavedImage_WhenADifferentBinIsOpen_LeavesTheOpenBinAlone() => WithScratch(async scratch =>
    {
        string first = Path.Combine(scratch, "first.bin");
        string second = Path.Combine(scratch, "second.bin");
        await File.WriteAllBytesAsync(first, new byte[512 * 1024]);
        await File.WriteAllBytesAsync(second, new byte[8192]);

        TuneViewModel tune = new();
        await tune.OpenBinAsync(first);
        byte[] live = tune.BinData!;
        byte[] original = (byte[])live.Clone();
        byte[] corrected = (byte[])live.Clone();
        string? sourcePath = tune.BinPath;

        // The user opens another BIN while the save is still running.
        await tune.OpenBinAsync(second);
        string openPath = tune.BinPath!;
        string openName = tune.BinName!;
        tune.IsDirty = true;

        bool applied = tune.ApplySavedImage(
            live,
            original,
            corrected,
            Path.Combine(scratch, "saved.bin"),
            sourcePath,
            new ChecksumReport(true, false, "All checksums are valid (P01).", string.Empty),
            gm: null);

        Assert.False(applied);
        Assert.Equal(openPath, tune.BinPath);
        Assert.Equal(openName, tune.BinName);
        Assert.True(tune.IsDirty);
        Assert.Null(tune.ReadyToFlashPath);
        Assert.Contains("different BIN", tune.Status);
    });

    private static async Task WithScratch(Func<string, Task> body)
    {
        string scratch = Path.Combine(Path.GetTempPath(), "pcmsuite-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        string? oldData = Environment.GetEnvironmentVariable("PCMSUITE_DATA");
        string? oldDocs = Environment.GetEnvironmentVariable("PCMSUITE_DOCS");
        Environment.SetEnvironmentVariable("PCMSUITE_DATA", scratch);
        Environment.SetEnvironmentVariable("PCMSUITE_DOCS", scratch);
        try
        {
            await body(scratch);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PCMSUITE_DATA", oldData);
            Environment.SetEnvironmentVariable("PCMSUITE_DOCS", oldDocs);
            try { Directory.Delete(scratch, true); } catch { }
        }
    }
}
