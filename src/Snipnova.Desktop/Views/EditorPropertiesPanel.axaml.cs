using Avalonia.Controls;
using Snipnova.Core.Settings;

namespace Snipnova.Desktop.Views;

/// <summary>The contextual properties panel with its colour picker, shown next to the editing toolbar.</summary>
public sealed partial class EditorPropertiesPanel : UserControl
{
    public EditorPropertiesPanel() => InitializeComponent();

    public void Configure(EditorSettings settings)
    {
        var solid = settings.ToolbarAppearance == ToolbarAppearance.Solid;
        Bar.Classes.Set("solid", solid);
        Picker.Classes.Set("solid", solid);
    }
}
