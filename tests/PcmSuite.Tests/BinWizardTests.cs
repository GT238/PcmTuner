using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Catalogue;
using Xunit;

namespace PcmSuite.Tests;

/// <summary>
/// The segment wizard's logic, on a small library folder made from PCM Hammer's P59 test file (OS 12592433): the segments are cut from that
/// file at the catalogue's addresses, so a base with them wiped must come back as the file. No window is involved.
/// </summary>
public class BinWizardTests : IDisposable
{
    private readonly TestSegmentLibrary lib = new();
    private string folder => this.lib.Folder;
    private byte[] original => this.lib.Original;
    private Dictionary<string, string> idOfKind => this.lib.IdOfKind;

    public void Dispose() => this.lib.Dispose();

    /// <summary>A copy of the file with every segment except the operating system wiped, written to the folder.</summary>
    private string WriteBase(string name = "base.bin")
    {
        byte[] copy = (byte[])this.original.Clone();
        SegmentLibraryManifest m = SegmentLibraryManifest.Parse(File.ReadAllText(Path.Combine(this.folder, "os", "12592433.json")));
        foreach ((long start, long end) in m.Kinds.Where(k => k.Key != "OS").SelectMany(k => k.Value.Ranges))
        {
            Array.Clear(copy, (int)start, (int)(end - start + 1));
        }

        string path = Path.Combine(this.folder, name);
        File.WriteAllBytes(path, copy);
        return path;
    }

    private BinWizardViewModel Ready()
    {
        BinWizardViewModel vm = new();
        vm.LoadLibrary(this.folder);
        vm.SelectedOs = vm.Oses[0];
        vm.SelectedEngine = vm.EngineOptions[0];
        vm.SelectedTransmission = vm.TransmissionOptions[0];
        return vm;
    }

    [Fact]
    public void ListsTheOperatingSystemsAndThenItsChoices()
    {
        BinWizardViewModel vm = new();
        vm.LoadLibrary(this.folder);

        Assert.Single(vm.Oses);
        Assert.Empty(vm.EngineOptions);

        vm.SelectedOs = vm.Oses[0];

        Assert.Single(vm.EngineOptions);
        Assert.Single(vm.TransmissionOptions);
        Assert.Equal(new[] { "EngineDiag", "Fuel", "OS", "Speedometer", "System", "TransDiag" }, vm.Others.Select(r => r.Kind).Order().ToArray());
        Assert.Contains("thin", vm.OsNote);                                    // this OS is not recommended, and the screen says so
    }

    [Fact]
    public void PickingEngineAndTransmissionFillsTheOthersFromWhatWasSeenTogether()
    {
        BinWizardViewModel vm = this.Ready();

        Assert.Contains("were seen together", vm.TogetherNote);
        Assert.All(vm.Others, r => Assert.Equal(this.idOfKind[r.Kind], r.Selected.Option?.Id));
    }

    [Fact]
    public async Task BuildsTheFileBackFromItsOwnSegmentsAndSavesItAsANewFile()
    {
        BinWizardViewModel vm = this.Ready();
        await vm.LoadBaseAsync(this.WriteBase());

        Assert.True(vm.CanBuild);
        vm.Build();

        Assert.NotNull(vm.Built);
        Assert.True(vm.CanSave, vm.Result);
        Assert.Equal(this.original, vm.Built!.Image);
        string output = Path.Combine(this.folder, "built.bin");
        vm.SaveTo(output);
        Assert.Equal(this.original, File.ReadAllBytes(output));
    }

    [Fact]
    public async Task NeverOverwritesTheBaseFile()
    {
        BinWizardViewModel vm = this.Ready();
        string basePath = this.WriteBase();
        await vm.LoadBaseAsync(basePath);
        vm.Build();
        byte[] before = File.ReadAllBytes(basePath);

        Assert.Throws<InvalidOperationException>(() => vm.SaveTo(basePath));

        Assert.Equal(before, File.ReadAllBytes(basePath));
    }

    [Fact]
    public async Task ABaseOfAnotherSystemOrSizeCannotBeUsed()
    {
        BinWizardViewModel vm = this.Ready();
        string other = Path.Combine(this.folder, "other.bin");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "PcmHammerTestData", "P01_512KiB_12221588.bin"), other);

        await vm.LoadBaseAsync(other);

        Assert.False(vm.BaseFits);
        Assert.False(vm.CanBuild);
        Assert.Contains("cannot be the base", vm.BaseLine);
    }

    [Fact]
    public async Task ASegmentWhoseFileIsMissingIsNotUsedAndTheResultIsNotOfferedForSaving()
    {
        File.Delete(Path.Combine(this.folder, "segments", this.idOfKind["Fuel"] + ".bin"));
        BinWizardViewModel vm = this.Ready();
        string basePath = this.WriteBase();
        byte[] junk = File.ReadAllBytes(basePath);
        Array.Fill(junk, (byte)0xAA, 123360, 5392);                            // a fuel segment of the car's own that does not check out (an all-zero one would: 0 = 0)
        File.WriteAllBytes(basePath, junk);
        await vm.LoadBaseAsync(basePath);

        WizardKindRow fuel = vm.Others.Single(r => r.Kind == "Fuel");
        Assert.Null(fuel.Selected.Option);                                     // falls back to "keep what is in my read"
        Assert.Contains(fuel.Options, o => o.Option != null && !o.HasFile);

        vm.Build();

        Assert.NotNull(vm.Built);                                              // the base's own fuel segment stays, and its checksum fails
        Assert.False(vm.CanSave);
        Assert.Throws<InvalidOperationException>(() => vm.SaveTo(Path.Combine(this.folder, "nope.bin")));
    }

    [Fact]
    public void AFolderThatIsNotALibraryIsSaidSo()
    {
        BinWizardViewModel vm = new();

        vm.LoadLibrary(Path.Combine(this.folder, "os"));

        Assert.Empty(vm.Oses);
        Assert.Contains("not a segment library", vm.Status);
    }

    [Fact]
    public void AManifestCannotPointOutsideTheLibraryFolder()
    {
        SegmentLibraryFolder library = SegmentLibraryFolder.Open(this.folder);
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(this.folder)!, "outside_" + Path.GetFileName(this.folder) + ".bin"), new byte[4]);
        LibraryOption escape = new("a", "1", "1", "0000", "match", 4, 1, "../outside_" + Path.GetFileName(this.folder) + ".bin", true, null);

        Assert.False(library.Has(escape));
        Assert.Null(library.Get(escape));
        File.Delete(Path.Combine(Path.GetDirectoryName(this.folder)!, "outside_" + Path.GetFileName(this.folder) + ".bin"));
    }
}
