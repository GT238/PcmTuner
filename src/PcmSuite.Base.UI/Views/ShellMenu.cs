using System;
using Avalonia.Controls;

namespace PcmSuite.Base.UI.Views;

/// <summary>
/// The menu bar every PcmSuite program shares. The Base owns the bar: which menus there are and
/// their order (File, Edit, View, Configuration, the module menus, Tools, the panel items, Help).
/// A host or module only fills the slots with its own items; an empty slot leaves its menu out,
/// so a program without a Flasher, Logger or Tuner simply has no such menu.
/// </summary>
public class ShellMenu : Menu
{
    private bool _built;

    /// <summary>Keeps the stock Menu look.</summary>
    protected override Type StyleKeyOverride => typeof(Menu);

    /// <summary>Items of the File menu.</summary>
    public Controls FileItems { get; } = new();

    /// <summary>Items of the Edit menu.</summary>
    public Controls EditItems { get; } = new();

    /// <summary>Items of the View menu.</summary>
    public Controls ViewItems { get; } = new();

    /// <summary>Items of the Configuration menu (connection, settings).</summary>
    public Controls ConfigurationItems { get; } = new();

    /// <summary>The module menus (Flasher, Logger, Tuner), each a top-level item, in this order.</summary>
    public Controls ModuleMenus { get; } = new();

    /// <summary>Items of the Tools menu.</summary>
    public Controls ToolsItems { get; } = new();

    /// <summary>Top-level items that open a panel, such as Output Log and Change History.</summary>
    public Controls PanelItems { get; } = new();

    /// <summary>Items of the Help menu.</summary>
    public Controls HelpItems { get; } = new();

    public override void EndInit()
    {
        base.EndInit();
        if (_built) return;
        _built = true;

        AddMenu("_File", FileItems);
        AddMenu("_Edit", EditItems);
        AddMenu("_View", ViewItems);
        AddMenu("_Configuration", ConfigurationItems);
        foreach (var item in ModuleMenus) Items.Add(item);
        AddMenu("_Tools", ToolsItems);
        foreach (var item in PanelItems) Items.Add(item);
        AddMenu("_Help", HelpItems);
    }

    private void AddMenu(string header, Controls children)
    {
        if (children.Count == 0) return;
        var menu = new MenuItem { Header = header };
        foreach (var child in children) menu.Items.Add(child);
        Items.Add(menu);
    }
}
