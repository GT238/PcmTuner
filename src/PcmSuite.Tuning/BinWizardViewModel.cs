using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>One choice in a list: a library segment, or "keep what is in my read" (<see cref="Option"/> is null).</summary>
public sealed record WizardOption(LibraryOption? Option, bool HasFile, string Text)
{
    public override string ToString() => this.Text;

    public static WizardOption Keep { get; } = new(null, true, "Keep what is in my read");

    public static WizardOption From(LibraryOption o, bool hasFile)
    {
        string label = string.IsNullOrEmpty(o.Label) ? string.Empty : "  " + o.Label;
        return new WizardOption(o, hasFile, $"{o.PartNumber}{label}   CVN {o.Cvn}   {o.Reads} read{(o.Reads == 1 ? string.Empty : "s")}"
            + (hasFile ? string.Empty : "   (file not in the library folder)"));
    }
}

/// <summary>One of the segments the person does not pick (fuel, system, the diagnostics, ...): its choices, and the one chosen.</summary>
public sealed partial class WizardKindRow : ObservableObject
{
    public WizardKindRow(string kind, IReadOnlyList<WizardOption> options)
    {
        this.Kind = kind;
        this.Options = options;
        this._selected = WizardOption.Keep;
    }

    public string Kind { get; }

    public IReadOnlyList<WizardOption> Options { get; }

    [ObservableProperty] private WizardOption _selected;
}

/// <summary>
/// Builds a BIN from a segment library on disk: pick the operating system, the engine and the transmission, look over the other segments the
/// library suggests, choose the customer's own read as the base, and build. The work of placing and checking is <see cref="BinBuilder"/>. Nothing
/// is written until <see cref="SaveTo"/>, and never over the base file.
/// </summary>
public sealed partial class BinWizardViewModel : ObservableObject
{
    private ISegmentLibrary? library;
    private readonly Func<CancellationToken, Task<OnlineLibraryLoad>>? openOnline;
    private readonly CancellationTokenSource cancel = new();
    private SegmentLibraryManifest? manifest;
    private byte[]? baseImage;
    private string? basePath;
    private bool updating;

    [ObservableProperty] private string _libraryPath = string.Empty;
    [ObservableProperty] private string _status = "Choose the segment library folder.";
    [ObservableProperty] private LibraryOsEntry? _selectedOs;
    [ObservableProperty] private string _osNote = string.Empty;
    [ObservableProperty] private WizardOption? _selectedEngine;
    [ObservableProperty] private WizardOption? _selectedTransmission;
    [ObservableProperty] private string _togetherNote = string.Empty;
    [ObservableProperty] private string _baseLine = "No base chosen. Use your own read of the PCM.";
    [ObservableProperty] private bool _baseFits;
    [ObservableProperty] private string _result = string.Empty;
    [ObservableProperty] private bool _canSave;

    /// <param name="openOnline">Opens the catalogue's online library, or null when the person has not switched the online catalogue on (nothing is then contacted, and the button is not offered).</param>
    public BinWizardViewModel(Func<CancellationToken, Task<OnlineLibraryLoad>>? openOnline = null) => this.openOnline = openOnline;

    /// <summary>True when the online catalogue is on, so the library can be read from its site.</summary>
    public bool CanUseOnline => this.openOnline != null;

    /// <summary>Stops anything still waiting on the network (the window is closing).</summary>
    public void Cancel() => this.cancel.Cancel();

    public ObservableCollection<LibraryOsEntry> Oses { get; } = new();

    public ObservableCollection<WizardOption> EngineOptions { get; } = new();

    public ObservableCollection<WizardOption> TransmissionOptions { get; } = new();

    public ObservableCollection<WizardKindRow> Others { get; } = new();

    /// <summary>The image built by the last <see cref="Build"/>, or null.</summary>
    public BuiltBin? Built { get; private set; }

    public bool CanBuild => this.manifest != null && this.baseImage != null && this.BaseFits
        && this.SelectedEngine?.Option != null && this.SelectedTransmission?.Option != null;

    /// <summary>Reads the library folder and lists its operating systems. Anything wrong is said in <see cref="Status"/>.</summary>
    public void LoadLibrary(string folder)
    {
        this.ClearFrom(everything: true);
        try
        {
            this.UseLibrary(SegmentLibraryFolder.Open(folder), folder);
        }
        catch (SegmentLibraryFormatException ex)
        {
            this.library = null;
            this.Status = ex.Message;
        }
        catch (IOException ex)
        {
            this.library = null;
            this.Status = "The folder could not be read: " + ex.Message;
        }
    }

    /// <summary>Reads the library from the catalogue's site. Only offered when the online catalogue is on; the window says what is contacted.</summary>
    public async Task LoadOnlineAsync()
    {
        if (this.openOnline == null)
        {
            return;
        }

        this.ClearFrom(everything: true);
        this.Status = "Asking the catalogue for its segment library...";
        OnlineLibraryLoad load = await this.openOnline(this.cancel.Token);
        if (this.cancel.IsCancellationRequested)
        {
            return;
        }

        if (load.Library == null)
        {
            this.library = null;
            this.Status = "Could not read the catalogue's segment library: " + load.Problem + ".";
            return;
        }

        this.UseLibrary(load.Library, "from the online catalogue");
        if (load.FromCache)
        {
            this.Status = $"Using the saved copy of the segment library ({load.Problem}). " + this.Status;
        }
    }

    private void UseLibrary(ISegmentLibrary lib, string label)
    {
        this.library = lib;
        this.LibraryPath = label;
        foreach (LibraryOsEntry os in lib.Oses)
        {
            this.Oses.Add(os);
        }

        this.Status = this.Oses.Count == 0
            ? "This library has no operating systems yet."
            : $"{this.Oses.Count} operating system(s) in the library. Choose the one your PCM runs.";
    }

    /// <summary>Picks the operating system: reads its manifest and lists the engine and transmission choices.</summary>
    partial void OnSelectedOsChanged(LibraryOsEntry? value)
    {
        this.ClearFrom(everything: false);
        if (value == null || this.library == null)
        {
            return;
        }

        try
        {
            this.manifest = this.library.LoadManifest(value);
        }
        catch (SegmentLibraryFormatException ex)
        {
            this.manifest = null;
            this.Status = ex.Message;
            return;
        }

        this.OsNote = value.Offered
            ? $"{value.Rating}: {value.StockReads} stock read(s) behind this list."
            : $"This operating system is {value.Rating}: only {value.StockReads} stock read(s) are behind the list, so some choices have been seen once, and combinations may never have been seen together. Use it with care.";

        this.Fill(this.EngineOptions, "EngineCal");
        this.Fill(this.TransmissionOptions, "TransCal");
        foreach (string kind in this.manifest.Kinds.Keys.Where(k => !this.manifest.Kinds[k].Choice))
        {
            List<WizardOption> options = new() { WizardOption.Keep };
            options.AddRange(this.manifest.Kinds[kind].Options.Select(o => WizardOption.From(o, this.library.Has(o))));
            this.Others.Add(new WizardKindRow(kind, options));
        }

        this.Status = "Choose the engine and the transmission.";
        this.RefreshBase();
    }

    partial void OnSelectedEngineChanged(WizardOption? value) => this.Propose();

    partial void OnSelectedTransmissionChanged(WizardOption? value) => this.Propose();

    /// <summary>Fills the other segments with what the library's stock reads suggest for the engine and transmission picked.</summary>
    private void Propose()
    {
        this.OnPropertyChanged(nameof(this.CanBuild));
        this.Built = null;
        this.Result = string.Empty;
        this.CanSave = false;
        if (this.manifest == null || this.SelectedEngine?.Option == null || this.SelectedTransmission?.Option == null || this.updating)
        {
            return;
        }

        LibraryProposal p = this.manifest.Propose(new Dictionary<string, string>
        {
            ["EngineCal"] = this.SelectedEngine.Option.Id,
            ["TransCal"] = this.SelectedTransmission.Option.Id,
        });

        foreach (WizardKindRow row in this.Others)
        {
            row.Selected = p.Segments.TryGetValue(row.Kind, out string? id)
                ? row.Options.FirstOrDefault(o => o.Option?.Id == id && o.HasFile) ?? WizardOption.Keep
                : WizardOption.Keep;
        }

        this.TogetherNote = p.SeenTogether
            ? "This engine and transmission were seen together in a stock read. The other segments are the ones that came with them."
            : "This engine and transmission were never seen together in a stock read. The other segments are a best guess from the closest read; look them over.";
        if (p.Unfilled.Count > 0)
        {
            this.TogetherNote += " No suggestion for: " + string.Join(", ", p.Unfilled) + ".";
        }

        this.Status = "Look over the other segments, then choose your own read of the PCM as the base.";
    }

    /// <summary>Reads the customer's own read and checks it runs the chosen operating system.</summary>
    public async Task LoadBaseAsync(string path)
    {
        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(path);
        }
        catch (IOException ex)
        {
            this.Status = "The file could not be read: " + ex.Message;
            return;
        }

        this.baseImage = bytes;
        this.basePath = path;
        this.RefreshBase();
    }

    private void RefreshBase()
    {
        this.Built = null;
        this.Result = string.Empty;
        this.CanSave = false;
        if (this.baseImage == null)
        {
            this.BaseFits = false;
            this.OnPropertyChanged(nameof(this.CanBuild));
            return;
        }

        string name = Path.GetFileName(this.basePath ?? string.Empty);
        string? baseOs = SegmentSwapGuard.OperatingSystemId(this.baseImage);
        if (this.manifest == null)
        {
            this.BaseFits = false;
            this.BaseLine = $"{name}: operating system {baseOs ?? "not identified"}. Choose the library's operating system first.";
        }
        else if (this.baseImage.Length != this.manifest.ImageSize)
        {
            this.BaseFits = false;
            this.BaseLine = $"{name} is {this.baseImage.Length} bytes; OS {this.manifest.OsId} images are {this.manifest.ImageSize} bytes. It cannot be the base.";
        }
        else
        {
            OsMatch match = SegmentSwapGuard.Compare(this.manifest.OsId, baseOs);
            this.BaseFits = match == OsMatch.Same;
            this.BaseLine = match switch
            {
                OsMatch.Same => $"{name}: runs operating system {baseOs}, the one chosen. Its identity and the bytes around the segments stay as they are.",
                OsMatch.Different => $"{name}: runs operating system {baseOs}, but you chose {this.manifest.OsId}. Segments only fit their own system, so it cannot be the base.",
                _ => $"{name}: its operating system could not be identified, so there is no way to tell whether these segments fit. It cannot be the base.",
            };
        }

        this.OnPropertyChanged(nameof(this.CanBuild));
    }

    /// <summary>
    /// Like <see cref="Build"/>, but first fetches the chosen segments when the library is online. A segment that cannot be fetched, or whose
    /// checksum is not the library's, stops the build and is said so; nothing is used that was not checked.
    /// </summary>
    public async Task BuildAsync()
    {
        if (this.CanBuild && this.library is IPreparesSegments online)
        {
            try
            {
                this.Status = "Fetching the chosen segments...";
                await online.PrepareAsync(this.ChosenOptions(), this.cancel.Token);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or IOException)
            {
                this.Built = null;
                this.CanSave = false;
                this.Result = "Nothing was built: " + ex.Message;
                this.Status = "The segments could not be fetched.";
                return;
            }
        }

        this.Build();
    }

    private IEnumerable<LibraryOption> ChosenOptions()
    {
        List<LibraryOption> chosen = new() { this.SelectedEngine!.Option!, this.SelectedTransmission!.Option! };
        chosen.AddRange(this.Others.Where(r => r.Selected.Option != null).Select(r => r.Selected.Option!));
        return chosen;
    }

    /// <summary>Builds the image and checks it. The result and what the checks said go into <see cref="Result"/>; nothing is written.</summary>
    public void Build()
    {
        this.Built = null;
        this.CanSave = false;
        if (!this.CanBuild || this.library == null || this.manifest == null || this.baseImage == null)
        {
            this.Result = "Choose the operating system, the engine, the transmission and a base first.";
            return;
        }

        Dictionary<string, string> chosen = new()
        {
            ["EngineCal"] = this.SelectedEngine!.Option!.Id,
            ["TransCal"] = this.SelectedTransmission!.Option!.Id,
        };
        foreach (WizardKindRow row in this.Others.Where(r => r.Selected.Option != null))
        {
            chosen[row.Kind] = row.Selected.Option!.Id;
        }

        try
        {
            this.Built = BinBuilder.Build(this.manifest, this.baseImage, chosen, this.library, GmCvnReference.Default);
        }
        catch (SegmentAssemblyException ex)
        {
            this.Result = "Nothing was built: " + ex.Message;
            return;
        }

        BuiltBin b = this.Built;
        List<string> lines = new()
        {
            "Placed from the library: " + string.Join(", ", b.Placed) + ".",
            b.Kept.Count > 0 ? "Kept from your read: " + string.Join(", ", b.Kept) + "." : "Every segment came from the library.",
            b.Checksums.Summary,
            b.Cvn?.Summary ?? "No GM record check for this image.",
        };
        if (!b.Checksums.Valid)
        {
            lines.Add("Not offered for saving: the checksums are not valid.");
        }

        this.Result = string.Join("\n", lines);
        this.CanSave = b.Checksums.Valid;
        this.Status = b.Checksums.Valid ? "Built. Save it as a new file; nothing has been written yet." : "Built, but the checks failed. Nothing can be saved.";
    }

    /// <summary>Writes the built image to a new file. It is refused when nothing valid was built, and never overwrites the base.</summary>
    public void SaveTo(string path)
    {
        if (this.Built == null || !this.CanSave)
        {
            throw new InvalidOperationException("There is no valid image to save.");
        }

        if (this.basePath != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(this.basePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This would overwrite the base file. Choose a new name.");
        }

        File.WriteAllBytes(path, this.Built.Image);
        this.Status = "Saved " + Path.GetFileName(path) + ". Check it in the Tuner before it goes anywhere near a PCM.";
    }

    private void Fill(ObservableCollection<WizardOption> target, string kind)
    {
        if (this.manifest == null || this.library == null || !this.manifest.Kinds.TryGetValue(kind, out LibraryKind? k))
        {
            return;
        }

        foreach (LibraryOption o in k.Options)
        {
            target.Add(WizardOption.From(o, this.library.Has(o)));
        }
    }

    private void ClearFrom(bool everything)
    {
        this.updating = true;
        this.manifest = null;
        this.EngineOptions.Clear();
        this.TransmissionOptions.Clear();
        this.Others.Clear();
        this.SelectedEngine = null;
        this.SelectedTransmission = null;
        this.TogetherNote = string.Empty;
        this.OsNote = string.Empty;
        this.Result = string.Empty;
        this.Built = null;
        this.CanSave = false;
        if (everything)
        {
            this.Oses.Clear();
            this.SelectedOs = null;
        }

        this.updating = false;
        this.OnPropertyChanged(nameof(this.CanBuild));
    }
}
