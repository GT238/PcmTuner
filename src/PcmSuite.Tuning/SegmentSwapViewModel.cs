using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PcmHacking;
using PcmSuite.Tuning.Core.Catalogue;
using PcmSuite.Tuning.Core.Models;
using PcmSuite.Tuning.Core.Parsers;

namespace PcmSuite.Tune;

/// <summary>
/// Copy whole calibration segments from a donor BIN into the BIN that is open in the Tune tab.
/// Nothing is written to disk here: the copy goes into the open BIN (as an edit), and Save As then
/// corrects the checksums like for any other edit.
/// </summary>
public sealed partial class SegmentSwapViewModel : ObservableObject
{
    private readonly byte[] target;
    private byte[]? donor;

    [ObservableProperty] private string _donorName = "No donor BIN chosen";
    [ObservableProperty] private string _status = "Choose the BIN to copy segments from.";
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private bool _hasSegments;
    [ObservableProperty] private string _osLine = string.Empty;
    [ObservableProperty] private string _osVerdict = string.Empty;
    [ObservableProperty] private OsMatch _osMatch = OsMatch.Unknown;

    private readonly CatalogueClient? catalogue;
    private readonly string catalogueUrl;
    private CatalogueIndex? index;
    private readonly CancellationTokenSource catalogueCancel = new();

    /// <summary>Stop any catalogue request still waiting (the window or page is closing), so nothing hangs on a slow network.</summary>
    public void CancelCatalogue() => this.catalogueCancel.Cancel();

    [ObservableProperty] private string _catalogueStatus = string.Empty;
    [ObservableProperty] private bool _hasCandidates;

    /// <summary>What the open BIN's engine and transmission calibrations are, when the catalogue recognises them. Labels are free text, so this is shown, not compared.</summary>
    [ObservableProperty] private string _currentLine = string.Empty;

    /// <param name="catalogue">The reader for the Tuning Files archive, or null when there is none (the swap then only takes a BIN file).</param>
    public SegmentSwapViewModel(string targetName, byte[] target, CatalogueClient? catalogue = null, string catalogueUrl = "")
    {
        this.TargetName = targetName;
        this.target = target;
        this.catalogue = catalogue;
        this.catalogueUrl = catalogueUrl;
    }

    public bool CanUseCatalogue => this.catalogue != null;

    /// <summary>Catalogue segments that fit the open BIN, same operating system first.</summary>
    public ObservableCollection<CatalogueRow> Candidates { get; } = new();

    /// <summary>
    /// Ask the catalogue which of its segments fit the open BIN. Contacts the internet; the caller must only call this after the person has
    /// switched the catalogue on.
    /// </summary>
    public async Task LoadCatalogueAsync()
    {
        if (this.catalogue == null)
        {
            return;
        }

        this.CatalogueStatus = "Asking the catalogue...";
        this.Candidates.Clear();
        this.HasCandidates = false;
        CatalogueLoad load = await this.catalogue.LoadIndexAsync(this.catalogueUrl, this.catalogueCancel.Token);
        if (this.catalogueCancel.IsCancellationRequested)
        {
            return;
        }

        if (load.Index == null)
        {
            this.CatalogueStatus = "Could not reach the catalogue: " + load.Problem;
            return;
        }

        this.index = load.Index;
        IReadOnlyDictionary<int, CatalogueSegment> known = CatalogueMatcher.Identify(load.Index, this.target);
        this.CurrentLine = DescribeCurrent(known);
        IReadOnlyList<CatalogueCandidate> found = CatalogueMatcher.Find(load.Index, this.target);
        // Same operating system first (the matcher's order), and within that the ones that state the same engine or transmission as the open
        // BIN's own calibration, when the catalogue recognises that. This only orders the list: nothing is hidden because a label differs.
        foreach (CatalogueRow row in found.Select(c => new CatalogueRow(c, SameAsOpen(c, known)))
                     .OrderByDescending(r => r.Candidate.SameOs).ThenByDescending(r => r.SameAsOpenBin).ThenBy(r => r.Candidate.TableIndex))
        {
            this.Candidates.Add(row);
        }

        this.HasCandidates = this.Candidates.Count > 0;
        int sameOs = found.Count(c => c.SameOs);
        string source = load.FromCache
            ? $"Could not reach the catalogue just now ({load.Problem}). Showing the copy saved {load.CachedAt:yyyy-MM-dd HH:mm}; press From the catalogue... to try again."
            : "From the catalogue.";
        this.CatalogueStatus = found.Count == 0
            ? $"{source} No catalogue segment fits this BIN yet."
            : $"{source} {found.Count} segment(s) fit this BIN, {sameOs} from the same operating system.";
    }

    /// <summary>True when the open BIN's own calibration of this kind is known and states the same engine (or transmission) as the candidate.</summary>
    private static bool SameAsOpen(CatalogueCandidate c, IReadOnlyDictionary<int, CatalogueSegment> known)
    {
        // The engine calibration and diagnostics share an engine; the transmission pair share a transmission.
        (int Own, Func<CatalogueSegment, string?> Label)? rule = c.TableIndex switch
        {
            1 or 2 => (1, s => s.Engine),
            3 or 4 => (3, s => s.Transmission),
            _ => null,
        };
        return rule is { } r && known.TryGetValue(r.Own, out CatalogueSegment? mine) && CatalogueLabels.Same(r.Label(mine), r.Label(c.Segment));
    }

    /// <summary>"Your BIN: engine calibration 12587918 (5.7L V8), transmission calibration ... (6-speed manual)" from what the catalogue recognises.</summary>
    public static string DescribeCurrent(IReadOnlyDictionary<int, CatalogueSegment> known)
    {
        static string One(IReadOnlyDictionary<int, CatalogueSegment> k, int index, string what, Func<CatalogueSegment, string?> label)
        {
            if (!k.TryGetValue(index, out CatalogueSegment? s))
            {
                return $"{what}: not in the catalogue";
            }

            string? text = label(s);
            return $"{what} {s.PartNumberDecimal}" + (string.IsNullOrEmpty(text) ? " (no engine or transmission stated)" : $" ({text})");
        }

        return "Your BIN: " + One(known, 1, "engine calibration", s => s.Engine) + "; " + One(known, 3, "transmission calibration", s => s.Transmission) + ".";
    }

    /// <summary>
    /// Use a catalogue segment: get the archive BIN it was read from (checked against the catalogue's sha256), load that as the donor, and
    /// tick the segment. Everything after that is the ordinary swap, with its operating-system check.
    /// </summary>
    public async Task UseCandidateAsync(CatalogueRow row)
    {
        if (this.catalogue == null || this.index == null)
        {
            return;
        }

        CatalogueCandidate c = row.Candidate;
        string? os = OsIdDetector.HeaderOsId(this.target);
        SeenIn? from = c.Segment.SeenIn.Where(x => this.index.Files.ContainsKey(x.Path)).OrderByDescending(x => x.OsId == os).FirstOrDefault();
        if (from == null)
        {
            this.Status = "The catalogue lists this segment but not the file it came from.";
            return;
        }

        try
        {
            this.Status = "Downloading " + this.index.Files[from.Path].Name + "...";
            byte[] data = await this.catalogue.GetBinAsync(this.index.Files[from.Path], new Uri(this.catalogueUrl), this.catalogueCancel.Token);
            this.LoadDonorBytes(data, "Catalogue: " + this.index.Files[from.Path].Name);
            if (this.donor != null)
            {
                // The donor's own segment list needs the room; pressing From the catalogue... again brings the list back.
                this.HasCandidates = false;
            }

            foreach (SegmentInfo s in this.Segments)
            {
                s.IsSelected = s.Index == c.TableIndex && s.CanSwap && s.IsDifferent;
            }

            if (this.donor != null && !this.Segments.Any(s => s.IsSelected))
            {
                this.Status = c.IdenticalToOpen
                    ? "The open BIN already holds exactly this segment."
                    : "This segment could not be ticked in the downloaded BIN.";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException or OperationCanceledException)
        {
            this.Status = "Could not get the segment: " + ex.Message;
        }
    }

    public string TargetName { get; }

    public ObservableCollection<SegmentInfo> Segments { get; } = new();

    /// <summary>The segments ticked for copying.</summary>
    public IReadOnlyList<SegmentInfo> Selected => this.Segments.Where(s => s.IsSelected && s.CanSwap).ToList();

    public byte[]? Donor => this.donor;

    private string? targetOs;
    private string? donorOs;

    /// <summary>What to ask before copying the ticked segments, or null when nothing needs asking.</summary>
    public SwapReview? Review() => SegmentSwapGuard.Review(this.OsMatch, this.targetOs, this.donorOs, this.Selected);

    public async Task LoadDonorAsync(string path)
    {
        try
        {
            byte[] data = await Task.Run(() => File.ReadAllBytes(path));
            this.LoadDonorBytes(data, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            this.Status = "Could not read the donor: " + ex.Message;
        }
    }

    /// <summary>Make these bytes the donor, whether they came from a file or from the catalogue. The same checks run either way.</summary>
    public void LoadDonorBytes(byte[] data, string name)
    {
        try
        {
            this.donor = null;
            this.Segments.Clear();
            this.HasSegments = false;
            this.Preview = string.Empty;
            this.OsLine = string.Empty;
            this.OsVerdict = string.Empty;
            this.OsMatch = OsMatch.Unknown;

            if (data.Length != this.target.Length)
            {
                this.Status = $"The donor is {data.Length:N0} bytes and the open BIN is {this.target.Length:N0}. Segments can only be copied between BINs of the same size.";
                return;
            }

            PcmType donorType = new FileValidator(data, new SilentLogger()).GetFileType();
            PcmType targetType = new FileValidator(this.target, new SilentLogger()).GetFileType();
            if (donorType != targetType || targetType is not (PcmType.P01 or PcmType.P59))
            {
                this.Status = $"Segment copying is only supported between two P01 or P59 BINs of the same type (open BIN: {targetType}, donor: {donorType}).";
                return;
            }

            IReadOnlyList<SegmentInfo> mine = ChecksumCalculator.ReadSegments(this.target, requireP01Signature: false);
            IReadOnlyList<SegmentInfo> theirs = ChecksumCalculator.ReadSegments(data, requireP01Signature: false);
            if (mine.Count == 0)
            {
                this.Status = "Could not read the segment table of the open BIN.";
                return;
            }

            this.donor = data;
            this.DonorName = name;
            this.targetOs = SegmentSwapGuard.OperatingSystemId(this.target);
            this.donorOs = SegmentSwapGuard.OperatingSystemId(data);
            this.OsMatch = SegmentSwapGuard.Compare(this.targetOs, this.donorOs);
            this.OsLine = "Open BIN OS: " + (this.targetOs ?? "not found") + "     Donor OS: " + (this.donorOs ?? "not found");
            this.OsVerdict = SegmentSwapGuard.Verdict(this.OsMatch, this.targetOs, this.donorOs);

            foreach (SegmentInfo t in mine)
            {
                SegmentInfo? d = theirs.FirstOrDefault(x => x.Index == t.Index);
                // Entry 0 of the table is the checksum of the whole image (it spans every other segment),
                // so copying it would replace the entire BIN. It is listed but cannot be ticked.
                bool wholeImage = t.StartAddress == 0 && t.EndAddress + 3 >= this.target.Length;
                bool sameRange = !wholeImage && d != null && d.StartAddress == t.StartAddress && d.EndAddress == t.EndAddress;
                bool different = sameRange && !data.AsSpan((int)t.StartAddress, (int)t.ByteCount)
                    .SequenceEqual(this.target.AsSpan((int)t.StartAddress, (int)t.ByteCount));

                SegmentInfo row = new()
                {
                    Index = t.Index,
                    Name = t.Name,
                    Description = t.Description,
                    StartAddress = t.StartAddress,
                    EndAddress = t.EndAddress,
                    ChecksumAddress = t.ChecksumAddress,
                    TargetChecksum = t.TargetChecksum,
                    DonorChecksum = d?.TargetChecksum ?? "-",
                    IsDifferent = different,
                    CanSwap = sameRange,
                    IsRisky = t.Index is 6,
                    Note = wholeImage
                        ? "Checksum of the whole image. It spans all the other segments, so it cannot be copied on its own."
                        : !sameRange
                        ? "Not available: this segment covers different addresses in the donor."
                        : !different
                            ? "Identical in both BINs."
                            : t.Index is 6
                                    ? "Holds the VIN, security and system settings. Copying it changes the vehicle's identity data."
                                    : "Differs between the two BINs.",
                };
                row.PropertyChanged += (_, _) => this.UpdatePreview();
                this.Segments.Add(row);
            }

            this.HasSegments = true;
            int diffCount = this.Segments.Count(s => s.IsDifferent);
            this.Status = this.OsMatch == OsMatch.Different
                ? $"{diffCount} segment(s) differ, but the operating systems do not match. Copying will ask you to confirm."
                : $"{diffCount} segment(s) differ. Tick the ones to copy from the donor into the open BIN.";
            this.UpdatePreview();
        }
        catch (Exception ex)
        {
            this.Status = "Could not read the donor: " + ex.Message;
        }
    }

    public void SelectDifferent()
    {
        foreach (SegmentInfo s in this.Segments)
        {
            // Risky ones are never ticked automatically.
            s.IsSelected = s.IsDifferent && s.CanSwap && !s.IsRisky;
        }
    }

    public void SelectNone()
    {
        foreach (SegmentInfo s in this.Segments)
        {
            s.IsSelected = false;
        }
    }

    private void UpdatePreview()
    {
        IReadOnlyList<SegmentInfo> picked = this.Selected;
        if (picked.Count == 0 || this.donor == null)
        {
            this.Preview = string.Empty;
            return;
        }

        long changed = 0;
        foreach (SegmentInfo s in picked)
        {
            for (uint i = s.StartAddress; i <= s.EndAddress; i++)
            {
                if (this.target[i] != this.donor[i])
                {
                    changed++;
                }
            }
        }

        this.Preview = $"{picked.Count} segment(s) selected, {changed:N0} bytes will change. " +
                       "They are copied into the open BIN as an edit; use Save As to write a file with corrected checksums.";
    }

}

/// <summary>One line of the catalogue list: a segment that fits the open BIN.</summary>
public sealed class CatalogueRow
{
    private static readonly string[] Names =
    {
        "OS", "Engine Calibration", "Engine Diagnostics", "Transmission Calibration", "Transmission Diagnostics", "Fuel System", "System",
        "Speedometer",
    };

    public CatalogueRow(CatalogueCandidate candidate, bool sameAsOpenBin = false)
    {
        this.Candidate = candidate;
        this.SameAsOpenBin = sameAsOpenBin;
    }

    /// <summary>The open BIN's own calibration of this kind states the same engine or transmission as this one.</summary>
    public bool SameAsOpenBin { get; }

    public CatalogueCandidate Candidate { get; }

    public string Title => $"{Names[Math.Min(this.Candidate.TableIndex, Names.Length - 1)]}  {this.Candidate.Segment.PartNumberDecimal}";

    public string Detail
    {
        get
        {
            CatalogueSegment s = this.Candidate.Segment;
            List<string> bits = new();
            if (!string.IsNullOrEmpty(s.Engine))
            {
                bits.Add("engine " + s.Engine);
            }

            if (!string.IsNullOrEmpty(s.Transmission))
            {
                bits.Add("transmission " + s.Transmission);
            }

            bits.Add(s.GmRecord switch
            {
                "match" => "matches GM",
                "modified" => "differs from GM's release",
                _ => "no GM record",
            });
            bits.Add("seen with OS " + string.Join(", ", s.SeenIn.Select(x => x.OsId ?? "?").Distinct()));
            return string.Join("  |  ", bits);
        }
    }

    public string Badge =>
        this.Candidate.IdenticalToOpen ? "same as open BIN"
        : (this.Candidate.SameOs ? "same OS" : "different OS") + (this.SameAsOpenBin ? ", same " + (this.Candidate.TableIndex <= 2 ? "engine" : "transmission") : string.Empty);
}
