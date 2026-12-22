namespace PcmSuite.Tuner.UI.ViewModels;

public enum PanelKind { Log, History, Compare }

/// <summary>A workspace tab that shows a panel (the output log, the change history or the compare list) instead of a table.</summary>
public sealed class PanelTab : ViewModelBase
{
    public PanelTab(PanelKind kind)
    {
        Kind = kind;
        Title = kind switch
        {
            PanelKind.Log => "Output Log",
            PanelKind.History => "Change History",
            _ => "Compare / Differences",
        };
    }

    public PanelKind Kind { get; }
    public string Title { get; }

    // The tab strip and the tab content look at these, so a table and a panel can sit in one list.
    public bool IsTable => false;
    public bool IsDirty => false;
    public bool IsLog => Kind == PanelKind.Log;
    public bool IsHistory => Kind == PanelKind.History;
    public bool IsCompare => Kind == PanelKind.Compare;
}
