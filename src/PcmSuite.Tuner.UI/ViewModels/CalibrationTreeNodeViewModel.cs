using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcmSuite.Tuner.UI.Models;

namespace PcmSuite.Tuner.UI.ViewModels;

public partial class CalibrationTreeNodeViewModel : ViewModelBase
{
    public CalibrationTreeNodeViewModel(CalibrationItem item, CalibrationTreeNodeViewModel? parent = null)
    {
        Item = item;
        Parent = parent;
        Name = item.Name;
        Kind = item.Kind;
        Description = item.Description;
        Units = item.Units;
        Address = item.Address;
        if (item.Xdf is not null)
        {
            _isFavorite = Services.TableMeta.IsPinned(item.Name);
            _tag = Services.TableMeta.GetTag(item.Name);
        }
        Children = new ObservableCollection<CalibrationTreeNodeViewModel>(
            item.Children.Select(c => new CalibrationTreeNodeViewModel(c, this)));
    }

    public CalibrationItem Item { get; }
    public CalibrationTreeNodeViewModel? Parent { get; }
    public string Name { get; }
    public CalibrationItemKind Kind { get; }
    public string? Description { get; }
    public string? Units { get; }
    public string? Address { get; }
    public ObservableCollection<CalibrationTreeNodeViewModel> Children { get; }

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isFavorite;

    public string Icon => Kind switch
    {
        CalibrationItemKind.Category => "▣",
        CalibrationItemKind.Folder => "📁",
        CalibrationItemKind.Table => "▦",
        CalibrationItemKind.Scalar => "◉",
        CalibrationItemKind.Flag => "☑",
        CalibrationItemKind.Patch => "✚",
        _ => "•"
    };

    public IBrush IconBrush => Kind switch
    {
        CalibrationItemKind.Category => new SolidColorBrush(Color.FromRgb(255, 160, 80)),
        CalibrationItemKind.Table => new SolidColorBrush(Color.FromRgb(53, 214, 232)),
        CalibrationItemKind.Scalar => new SolidColorBrush(Color.FromRgb(70, 211, 154)),
        CalibrationItemKind.Flag => new SolidColorBrush(Color.FromRgb(245, 185, 66)),
        CalibrationItemKind.Patch => new SolidColorBrush(Color.FromRgb(232, 110, 160)),
        _ => new SolidColorBrush(Color.FromRgb(149, 162, 181))
    };

    /// <summary>The tag on this table: Done, Needs Work, WOT, Review, Skip, or empty.</summary>
    [ObservableProperty]
    private string _tag = "";

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    /// <summary>Pins and tags apply to tables, scalars and flags (the XDF's items), not to categories or patches.</summary>
    public bool CanMark => Item.Xdf is not null;

    public bool HasTag => Tag.Length > 0;

    public IBrush TagBrush => Tag switch
    {
        "Done" => new SolidColorBrush(Color.FromRgb(76, 175, 80)),
        "Needs Work" => new SolidColorBrush(Color.FromRgb(255, 152, 0)),
        "WOT" => new SolidColorBrush(Color.FromRgb(33, 150, 243)),
        "Review" => new SolidColorBrush(Color.FromRgb(156, 39, 176)),
        "Skip" => new SolidColorBrush(Color.FromRgb(244, 67, 54)),
        _ => Brushes.Transparent
    };

    partial void OnIsFavoriteChanged(bool value) => OnPropertyChanged(nameof(FavoriteGlyph));

    partial void OnTagChanged(string value)
    {
        OnPropertyChanged(nameof(HasTag));
        OnPropertyChanged(nameof(TagBrush));
    }

    /// <summary>Raised when the user pins, unpins or tags a table, so the other copies of it and the lists can follow.</summary>
    public static event Action<CalibrationTreeNodeViewModel>? MarkChanged;

    [RelayCommand]
    private void TogglePin()
    {
        if (!CanMark) return;
        IsFavorite = !IsFavorite;
        Services.TableMeta.SetPinned(Name, IsFavorite);
        MarkChanged?.Invoke(this);
    }

    [RelayCommand]
    private void SetTag(string? tag)
    {
        if (!CanMark) return;
        Tag = string.IsNullOrEmpty(tag) || tag == "(none)" ? "" : tag;
        Services.TableMeta.SetTag(Name, Tag);
        MarkChanged?.Invoke(this);
    }

    /// <summary>Takes the pin and tag another copy of the same table was given (no save, no event).</summary>
    public void CopyMarks(CalibrationTreeNodeViewModel other)
    {
        IsFavorite = other.IsFavorite;
        Tag = other.Tag;
    }

    public IEnumerable<CalibrationTreeNodeViewModel> Flatten()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var n in child.Flatten())
                yield return n;
        }
    }
}
