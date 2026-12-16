using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Snipnova.Desktop.Views;

/// <summary>A small non-activating confirmation in the bottom-right corner. Clicking it dismisses it and runs its action, if it has one.</summary>
public sealed partial class ToastWindow : Window
{
    private readonly Action? _onClick;

    public ToastWindow() => InitializeComponent();

    public ToastWindow(string message, string? detail, bool isError = false, Action? onClick = null) : this()
    {
        _onClick = onClick;
        if (onClick is not null)
        {
            Cursor = new Cursor(StandardCursorType.Hand);
            HintText.IsVisible = true;
        }

        // A utility window is kept out of task switchers and pagers on X11. Ignored on other platforms.
        X11Properties.SetNetWmWindowType(this, Avalonia.Controls.Platform.X11NetWmWindowType.Utility);
        MessageText.Text = message;
        if (isError)
        {
            Badge.Background = this.FindResource("WarningBrush") as Avalonia.Media.IBrush ?? Badge.Background;
            BadgeIcon.Data = this.FindResource("IconClose") as Avalonia.Media.Geometry ?? BadgeIcon.Data;
        }

        DetailText.Text = detail;
        DetailText.IsVisible = !string.IsNullOrEmpty(detail);
    }

    /// <summary>Places the toast in the bottom-right corner of the primary display's working area.</summary>
    public void MoveToCorner()
    {
        // Some X servers report no primary output.
        if ((Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null)) is not { } screen) return;
        Measure(Size.Infinity);
        var size = PixelSize.FromSize(DesiredSize, screen.Scaling);
        var area = screen.WorkingArea;
        var gap = (int)(8 * screen.Scaling);
        Position = new PixelPoint(area.Right - size.Width - gap, area.Bottom - size.Height - gap);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (ActualTransparencyLevel == WindowTransparencyLevel.None)
        {
            // Without a compositor the window cannot be see-through: drop the shadow margin and square the card.
            Card.Margin = default;
            Card.BoxShadow = default;
            Card.CornerRadius = default;
        }

        // Window managers may place a new window themselves; ask again now that it is mapped. The detour through a
        // neighbouring position makes sure the request is actually sent.
        MoveToCorner();
        var target = Position;
        Position = target + new PixelPoint(0, 1);
        Position = target;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Close();
        _onClick?.Invoke();
    }
}
