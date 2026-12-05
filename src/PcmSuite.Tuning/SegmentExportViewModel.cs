using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PcmHacking;
using PcmSuite.Tuning.Core.Models;

namespace PcmSuite.Tune;

/// <summary>One segment on the Save/restore screen: what it is, its range, and whether it is ticked.</summary>
public sealed partial class SegmentExportRow : ObservableObject
{
    public SegmentExportRow(SegmentInfo segment, SegmentCvn? cvn)
    {
        this.Segment = segment;
        this.CvnInfo = cvn;
        this.PartNumber = cvn?.PartNumber;
        this.Cvn = cvn?.Cvn;

        string verdict = cvn == null
            ? "GM record not checked"
            : cvn.Result switch
            {
                CvnResult.MatchesGm when cvn.RecordByteSwapped => "matches GM (record bytes swapped)",
                CvnResult.MatchesGm => "matches GM",
                CvnResult.Modified => "modified",
                _ => "no GM record",
            };

        List<string> facts = new()
        {
            $"0x{SegmentFiles.SourceOffset(segment):X}-0x{segment.EndAddress:X}",
        };
        if (cvn != null)
        {
            facts.Add("part " + cvn.PartNumber.ToString());
            facts.Add("CVN " + cvn.Cvn);
        }

        facts.Add(verdict);
        this.Detail = string.Join("  -  ", facts);
    }

    public SegmentInfo Segment { get; }

    /// <summary>The GM check for this segment, when the BIN's layout was one the check knows.</summary>
    public SegmentCvn? CvnInfo { get; }

    public string Name => this.Segment.Name;

    public string Detail { get; }

    public string SizeText => this.Segment.SizeText;

    public uint? PartNumber { get; }

    public string? Cvn { get; }

    [ObservableProperty] private bool _isSelected;
}

/// <summary>
/// Saves calibration segments out of the open P01/P59 BIN as fragment files with a JSON sidecar, so a stock segment
/// can be kept before a swap or shared with someone else. Putting one back is done by the Tune view, which owns the
/// open BIN, its undo history and the change log.
/// </summary>
public sealed partial class SegmentExportViewModel : ObservableObject
{
    private readonly string binName;
    private readonly byte[] image;
    private readonly string? osId;

    [ObservableProperty] private string _status;
    [ObservableProperty] private bool _hasSegments;

    public SegmentExportViewModel(string binName, byte[] image)
    {
        this.binName = binName;
        this.image = image;

        PcmType type = new FileValidator(image, new SilentLogger()).GetFileType();
        if (type is not (PcmType.P01 or PcmType.P59))
        {
            this.Status = $"Segment files are only available for P01 and P59 BINs; this one is {type}.";
            return;
        }

        IReadOnlyList<SegmentInfo> segments = ChecksumCalculator.ReadSegments(image, requireP01Signature: false);
        if (segments.Count == 0)
        {
            this.Status = "Could not read the segment table of the open BIN.";
            return;
        }

        CvnReport? cvn = GmCvn.Check(image, GmCvnReference.Default);
        foreach (SegmentInfo segment in segments)
        {
            // Entry 0 covers the whole image; saving it would just copy the BIN under another name.
            if (!SegmentFiles.CanExport(segment, image))
            {
                continue;
            }

            SegmentCvn? row = cvn?.Segments.FirstOrDefault(s => s.Name == segment.Name);
            SegmentExportRow rowModel = new(segment, row);
            rowModel.PropertyChanged += this.OnRowChanged;
            this.Segments.Add(rowModel);
        }

        this.osId = SegmentSwapGuard.OperatingSystemId(image);
        this.HasSegments = this.Segments.Count > 0;
        this.Status = this.HasSegments
            ? "Tick the segments to save. Each becomes a .segment.bin file plus a .json sidecar that says where it came from."
            : "This BIN has no calibration segments to save.";
    }

    /// <summary>The BIN the segments are coming from, for the screen's heading.</summary>
    public string BinName => this.binName;

    public ObservableCollection<SegmentExportRow> Segments { get; } = new();

    public string Selection => $"{this.Selected.Count} of {this.Segments.Count} segment(s) ticked";

    /// <summary>How many segments are ticked; the save button and tests use it.</summary>
    public int SelectedCount => this.Selected.Count;

    private IReadOnlyList<SegmentExportRow> Selected => this.Segments.Where(s => s.IsSelected).ToList();

    public void SelectAll()
    {
        foreach (SegmentExportRow row in this.Segments)
        {
            row.IsSelected = true;
        }
    }

    public void SelectNone()
    {
        foreach (SegmentExportRow row in this.Segments)
        {
            row.IsSelected = false;
        }
    }

    /// <summary>Write the ticked segments and their sidecars into <paramref name="folder"/>.</summary>
    public async Task SaveAsync(string folder)
    {
        IReadOnlyList<SegmentExportRow> selected = this.Selected;
        if (selected.Count == 0)
        {
            this.Status = "Tick at least one segment first.";
            return;
        }

        try
        {
            List<string> written = new();
            foreach (SegmentExportRow row in selected)
            {
                SegmentFragment fragment = SegmentFiles.Build(this.image, row.Segment, this.binName, this.osId, row.CvnInfo);
                string path = UniquePath(folder, fragment.FileName);
                string sidecar = Path.ChangeExtension(path, ".json");
                // The sidecar is written first: a .segment.bin left without its sidecar looks saved but can never be
                // put back, while a .json left without its fragment is inert (no picker or restore ever opens one).
                await File.WriteAllTextAsync(sidecar, fragment.SidecarJson);
                await File.WriteAllBytesAsync(path, fragment.Bytes);
                written.Add(Path.GetFileName(path));
            }

            this.Status = $"Saved {written.Count} segment file(s) in {folder}: " + string.Join(", ", written) +
                          ". Each has a .json sidecar beside it.";
        }
        catch (Exception ex)
        {
            this.Status = "Could not save the segments: " + ex.Message;
        }
    }

    /// <summary>
    /// A fragment and its sidecar are written as a pair, so never overwrite one of either. A second save of the same
    /// segment gets "(2)" in its name instead of replacing the first.
    /// </summary>
    private static string UniquePath(string folder, string fileName)
    {
        // Keep the .segment.bin ending so a picker for "*.segment.bin" still finds the copy; the number goes before it.
        string stem = fileName.EndsWith(SegmentFiles.FragmentSuffix, StringComparison.OrdinalIgnoreCase)
            ? fileName[..^SegmentFiles.FragmentSuffix.Length]
            : Path.GetFileNameWithoutExtension(fileName);
        string path = Path.Combine(folder, fileName);
        for (int n = 2; File.Exists(path) || File.Exists(Path.ChangeExtension(path, ".json")); n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){SegmentFiles.FragmentSuffix}");
        }

        return path;
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SegmentExportRow.IsSelected))
        {
            this.OnPropertyChanged(nameof(this.Selection));
        }
    }
}
