using Avalonia.Controls;
using Snipnova.Core.Settings;

namespace Snipnova.Desktop.Views;

/// <summary>The floating editing toolbar. It only binds to the editor view model; where it sits is decided by the overlay window.</summary>
public sealed partial class EditorToolbar : UserControl
{
    public EditorToolbar() => InitializeComponent();

    /// <summary>Applies the icon size, appearance and animation settings as style classes.</summary>
    public void Configure(EditorSettings settings, bool animations)
    {
        Root.Classes.Set("small", settings.IconSize == ToolbarIconSize.Small);
        Root.Classes.Set("large", settings.IconSize == ToolbarIconSize.Large);
        Root.Classes.Set("solid", settings.ToolbarAppearance == ToolbarAppearance.Solid);
        Root.Classes.Set("animated", animations);
    }
}
