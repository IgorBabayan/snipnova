using Avalonia.Controls;
using Snipnova.Application.ViewModels;
using Snipnova.Desktop.Services;

namespace Snipnova.Desktop.Views;

public sealed partial class SettingsWindow : Window
{
    public SettingsWindow() => InitializeComponent();

    public SettingsWindow(SettingsViewModel viewModel) : this()
    {
        DataContext = viewModel;
        Logo.Source = AppIcon.Bitmap;
        Icon = AppIcon.WindowIcon;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        (DataContext as IDisposable)?.Dispose();
    }
}
