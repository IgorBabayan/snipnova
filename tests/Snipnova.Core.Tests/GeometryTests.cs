using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Selection;

namespace Snipnova.Core.Tests;

public class ScreenRectTests
{
    [Fact]
    public void FromPoints_normalizes_any_drag_direction()
    {
        var expected = new ScreenRect(10, 20, 30, 40);
        Assert.Equal(expected, ScreenRect.FromPoints(new(10, 20), new(40, 60)));
        Assert.Equal(expected, ScreenRect.FromPoints(new(40, 60), new(10, 20)));
        Assert.Equal(expected, ScreenRect.FromPoints(new(40, 20), new(10, 60)));
    }

    [Fact]
    public void Intersect_and_union_work_with_negative_coordinates()
    {
        var left = new ScreenRect(-1920, 0, 1920, 1080);
        var right = new ScreenRect(0, 0, 2560, 1440);
        Assert.True(left.Intersect(right).IsEmpty);
        Assert.Equal(new ScreenRect(-1920, 0, 4480, 1440), left.Union(right));
        Assert.Equal(new ScreenRect(-100, 100, 100, 200), new ScreenRect(-100, 100, 300, 200).Intersect(left));
    }

    [Fact]
    public void Contains_treats_right_and_bottom_as_exclusive()
    {
        var r = new ScreenRect(0, 0, 10, 10);
        Assert.True(r.Contains(new ScreenPoint(9, 9)));
        Assert.False(r.Contains(new ScreenPoint(10, 9)));
        Assert.False(r.Contains(new ScreenPoint(9, 10)));
    }

    [Fact]
    public void MoveInside_keeps_size_and_clamps_position()
    {
        var bounds = new ScreenRect(0, 0, 100, 100);
        Assert.Equal(new ScreenRect(70, 0, 30, 30), new ScreenRect(90, -20, 30, 30).MoveInside(bounds));
    }
}

public class CoordinateMapperTests
{
    // A 1920x1080 display at 100% left of a 4K display at 150%; the 4K one is primary at the origin.
    private static readonly ScreenRect Left = new(-1920, 360, 1920, 1080);
    private static readonly ScreenRect Primary = new(0, 0, 3840, 2160);

    [Fact]
    public void VirtualBounds_covers_all_monitors()
    {
        Assert.Equal(new ScreenRect(-1920, 0, 5760, 2160), CoordinateMapper.VirtualBounds([Left, Primary]));
    }

    [Fact]
    public void VirtualToFrame_offsets_by_the_virtual_origin_when_sizes_match()
    {
        var virtualBounds = CoordinateMapper.VirtualBounds([Left, Primary]);
        Assert.Equal(new ScreenRect(0, 360, 1920, 1080), CoordinateMapper.VirtualToFrame(Left, virtualBounds, 5760, 2160));
        Assert.Equal(new ScreenRect(1920, 0, 3840, 2160), CoordinateMapper.VirtualToFrame(Primary, virtualBounds, 5760, 2160));
    }

    [Fact]
    public void VirtualToFrame_scales_when_the_frame_has_a_different_resolution()
    {
        // A Wayland output reported as 1280x720 logical pixels whose portal screenshot is 2560x1440.
        var logical = new ScreenRect(0, 0, 1280, 720);
        Assert.Equal(new ScreenRect(200, 100, 600, 400), CoordinateMapper.VirtualToFrame(new ScreenRect(100, 50, 300, 200), logical, 2560, 1440));
    }

    [Theory]
    [InlineData(1.0, 1920, 1080)]   // 100 %
    [InlineData(1.5, 2560, 1440)]   // 150 %
    [InlineData(2.0, 3840, 2160)]   // 200 %
    public void Surface_and_frame_round_trip_for_every_scale(double scale, int pixelWidth, int pixelHeight)
    {
        var monitorFrame = new ScreenRect(1920, 0, pixelWidth, pixelHeight);
        double surfaceW = pixelWidth / scale, surfaceH = pixelHeight / scale;

        Assert.Equal(new ScreenPoint(1920, 0), CoordinateMapper.SurfaceToFrame(0, 0, surfaceW, surfaceH, monitorFrame));
        var last = CoordinateMapper.SurfaceToFrame(surfaceW - 0.01, surfaceH - 0.01, surfaceW, surfaceH, monitorFrame);
        Assert.Equal(new ScreenPoint(monitorFrame.Right - 1, monitorFrame.Bottom - 1), last);

        var region = new ScreenRect(1920 + 300, 150, 600, 450);
        var (x, y, w, h) = CoordinateMapper.FrameToSurface(region, surfaceW, surfaceH, monitorFrame);
        Assert.Equal(300 / scale, x, 6);
        Assert.Equal(150 / scale, y, 6);
        Assert.Equal(600 / scale, w, 6);
        Assert.Equal(450 / scale, h, 6);
    }

    [Fact]
    public void SurfaceToFrame_extrapolates_outside_the_surface_for_cross_monitor_drags()
    {
        var monitorFrame = new ScreenRect(1920, 0, 1920, 1080);
        Assert.Equal(new ScreenPoint(1820, 10), CoordinateMapper.SurfaceToFrame(-100, 10, 1920, 1080, monitorFrame));
    }
}

public class DpiMathTests
{
    [Theory]
    [InlineData(96, 1.0)]
    [InlineData(120, 1.25)]
    [InlineData(144, 1.5)]
    [InlineData(192, 2.0)]
    public void ScaleFromDpi(double dpi, double expected) => Assert.Equal(expected, DpiMath.ScaleFromDpi(dpi));

    [Theory]
    [InlineData(100, 1.25, 125)]
    [InlineData(33.3, 1.5, 50)]
    [InlineData(0.5, 1.0, 1)]
    public void ToPhysical_rounds_to_whole_pixels(double logical, double scale, int expected) =>
        Assert.Equal(expected, DpiMath.ToPhysical(logical, scale));

    [Fact]
    public void ToLogical_inverts_ToPhysical() => Assert.Equal(100, DpiMath.ToLogical(DpiMath.ToPhysical(100, 1.75), 1.75), 6);
}

public class SelectionEditorTests
{
    private static readonly ScreenRect Bounds = new(0, 0, 1000, 800);

    private static SelectionEditor WithSelection(ScreenRect selection)
    {
        var editor = new SelectionEditor(Bounds);
        editor.Set(selection);
        return editor;
    }

    [Fact]
    public void Creating_includes_the_pixel_under_the_pointer()
    {
        var editor = new SelectionEditor(Bounds);
        editor.BeginCreate(new(100, 100));
        editor.Update(new(199, 149));
        editor.End();
        Assert.Equal(new ScreenRect(100, 100, 100, 50), editor.Selection);
    }

    [Fact]
    public void Creating_backwards_and_outside_is_clamped_to_bounds()
    {
        var editor = new SelectionEditor(Bounds);
        editor.BeginCreate(new(300, 300));
        editor.Update(new(-50, 5000));
        Assert.Equal(new ScreenRect(0, 300, 301, 500), editor.Selection);
    }

    [Fact]
    public void HitTest_distinguishes_corners_edges_and_interior()
    {
        var editor = WithSelection(new ScreenRect(100, 100, 200, 200));
        Assert.Equal(SelectionHandle.NorthWest, editor.HitTest(new(101, 99), 6));
        Assert.Equal(SelectionHandle.SouthEast, editor.HitTest(new(300, 300), 6));
        Assert.Equal(SelectionHandle.North, editor.HitTest(new(200, 102), 6));
        Assert.Equal(SelectionHandle.West, editor.HitTest(new(98, 200), 6));
        Assert.Equal(SelectionHandle.Move, editor.HitTest(new(200, 200), 6));
        Assert.Equal(SelectionHandle.None, editor.HitTest(new(400, 400), 6));
    }

    [Fact]
    public void Tiny_selection_can_still_be_moved()
    {
        var editor = WithSelection(new ScreenRect(100, 100, 9, 9));
        Assert.Equal(SelectionHandle.Move, editor.HitTest(new(104, 104), 8));
    }

    [Fact]
    public void Moving_keeps_the_size_and_stays_inside_bounds()
    {
        var editor = WithSelection(new ScreenRect(100, 100, 200, 100));
        editor.BeginDrag(SelectionHandle.Move, new(150, 150));
        editor.Update(new(2000, 120));
        Assert.Equal(new ScreenRect(800, 70, 200, 100), editor.Selection);
    }

    [Fact]
    public void Resizing_from_an_edge_moves_only_that_edge()
    {
        var editor = WithSelection(new ScreenRect(100, 100, 200, 100));
        editor.BeginDrag(SelectionHandle.East, new(300, 150));
        editor.Update(new(350, 400));
        Assert.Equal(new ScreenRect(100, 100, 250, 100), editor.Selection);
    }

    [Fact]
    public void Resizing_past_the_opposite_edge_flips_the_selection()
    {
        var editor = WithSelection(new ScreenRect(100, 100, 200, 100));
        editor.BeginDrag(SelectionHandle.NorthWest, new(100, 100));
        editor.Update(new(350, 250));
        Assert.Equal(new ScreenRect(300, 200, 50, 50), editor.Selection);
    }

    [Fact]
    public void Keyboard_nudge_and_resize()
    {
        var editor = WithSelection(new ScreenRect(0, 0, 10, 10));
        editor.Nudge(-5, 3);
        Assert.Equal(new ScreenRect(0, 3, 10, 10), editor.Selection);
        editor.Resize(5, -100);
        Assert.Equal(new ScreenRect(0, 3, 15, 1), editor.Selection);
    }
}

public class WindowGeometryTests
{
    private static readonly WindowInfo Top = new(1, "top", "a", new ScreenRect(100, 100, 300, 300), 1);
    private static readonly WindowInfo Middle = new(2, "middle", "b", new ScreenRect(300, 300, 300, 300), 2);
    private static readonly WindowInfo Bottom = new(3, "bottom", "c", new ScreenRect(1000, 0, 200, 200), 3);
    private static readonly WindowInfo[] ZOrder = [Top, Middle, Bottom];

    [Fact]
    public void TopmostAt_respects_z_order()
    {
        Assert.Same(Top, WindowGeometry.TopmostAt(ZOrder, new(350, 350)));
        Assert.Same(Middle, WindowGeometry.TopmostAt(ZOrder, new(500, 500)));
        Assert.Null(WindowGeometry.TopmostAt(ZOrder, new(900, 900)));
    }

    [Fact]
    public void IsOccluded_only_considers_windows_above()
    {
        Assert.False(WindowGeometry.IsOccluded(ZOrder, Top));
        Assert.True(WindowGeometry.IsOccluded(ZOrder, Middle));
        Assert.False(WindowGeometry.IsOccluded(ZOrder, Bottom));
    }

    [Fact]
    public void IsPartlyOffscreen_detects_windows_hanging_off_all_monitors()
    {
        MonitorInfo[] monitors = [new(0, "a", new ScreenRect(0, 0, 1920, 1080), 1, true), new(1, "b", new ScreenRect(1920, 0, 1920, 1080), 1, false)];
        Assert.False(WindowGeometry.IsPartlyOffscreen(new WindowInfo(1, "", "", new ScreenRect(1800, 100, 400, 300), 0), monitors));
        Assert.True(WindowGeometry.IsPartlyOffscreen(new WindowInfo(1, "", "", new ScreenRect(-50, 100, 400, 300), 0), monitors));
    }
}

public class TrayMenuPlacementTests
{
    // A 1920x1080 monitor with a 48 pixel taskbar along the bottom, and a 24 pixel icon inside that taskbar.
    private static readonly ScreenRect Work = new(0, 0, 1920, 1032);
    private static readonly ScreenRect TaskbarIcon = new(1700, 1044, 24, 24);

    [Fact]
    public void Menu_of_a_taskbar_icon_rests_on_the_taskbar_and_is_centred_on_the_icon()
    {
        var at = TrayMenuPlacement.Place(new TrayMenuAnchor(TaskbarIcon, Work), 200, 300);
        Assert.Equal(new ScreenPoint(1612, 732), at);
        Assert.True(Work.Contains(new ScreenRect(at.X, at.Y, 200, 300)));
    }

    [Fact]
    public void Menu_of_an_icon_in_the_overflow_flyout_ends_at_the_top_of_the_icon()
    {
        var icon = new ScreenRect(1760, 940, 24, 24);
        Assert.Equal(new ScreenPoint(1672, 640), TrayMenuPlacement.Place(new TrayMenuAnchor(icon, Work), 200, 300));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(300)]
    [InlineData(700)]
    public void Menu_never_reaches_below_the_top_of_the_icon_whatever_its_height(int height)
    {
        var at = TrayMenuPlacement.Place(new TrayMenuAnchor(TaskbarIcon, Work), 200, height);
        Assert.True(at.Y >= Work.Y);
        Assert.True(at.Y + height <= TaskbarIcon.Y);
    }

    [Fact]
    public void Menu_stays_on_the_monitor_when_the_icon_is_at_its_edge()
    {
        var right = TrayMenuPlacement.Place(new TrayMenuAnchor(new ScreenRect(1890, 1044, 24, 24), Work), 200, 300);
        Assert.Equal(new ScreenPoint(1720, 732), right);

        // A secondary monitor to the left of the primary one has negative coordinates.
        var work = new ScreenRect(-1920, 0, 1920, 1032);
        var left = TrayMenuPlacement.Place(new TrayMenuAnchor(new ScreenRect(-1915, 1044, 24, 24), work), 200, 300);
        Assert.Equal(new ScreenPoint(-1920, 732), left);
    }

    [Fact]
    public void Menu_goes_below_the_icon_only_when_there_is_no_room_above()
    {
        // Taskbar docked to the top of the screen.
        var work = new ScreenRect(0, 48, 1920, 1032);
        var at = TrayMenuPlacement.Place(new TrayMenuAnchor(new ScreenRect(1700, 12, 24, 24), work), 200, 300);
        Assert.Equal(new ScreenPoint(1612, 48), at);
    }

    [Fact]
    public void Menu_is_placed_above_the_pointer_when_the_icon_is_unknown()
    {
        var pointer = new ScreenRect(1711, 1050, 1, 1);
        Assert.Equal(new ScreenPoint(1612, 732), TrayMenuPlacement.Place(new TrayMenuAnchor(pointer, Work), 200, 300));
    }

    [Fact]
    public void Menu_is_placed_above_the_icon_when_the_work_area_is_unknown()
    {
        Assert.Equal(new ScreenPoint(1612, 744), TrayMenuPlacement.Place(new TrayMenuAnchor(TaskbarIcon, default), 200, 300));
    }
}

public class MonitorLayoutTests
{
    private static readonly ScreenRect Desktop = new(0, 0, 2560, 1440);

    private static MonitorInfo Monitor(int index, ScreenRect bounds, bool primary = false) =>
        new(index, $"Display {index + 1}", bounds, 1.25, primary);

    [Fact]
    public void Usable_monitors_are_returned_as_reported()
    {
        IReadOnlyList<MonitorInfo> reported = [Monitor(0, new ScreenRect(-1920, 0, 1920, 1080)), Monitor(1, Desktop, primary: true)];

        Assert.Same(reported, MonitorLayout.Normalize(reported, Desktop));
    }

    [Fact]
    public void A_monitor_without_an_area_is_dropped_and_the_rest_renumbered()
    {
        var kept = Monitor(1, Desktop, primary: true);

        var result = MonitorLayout.Normalize([Monitor(0, ScreenRect.Empty), kept, Monitor(2, new ScreenRect(2560, 0, 0, 1440))], Desktop);

        var only = Assert.Single(result);
        Assert.Equal(kept with { Index = 0 }, only);
    }

    [Fact]
    public void The_desktop_stands_in_when_no_monitor_is_usable()
    {
        var result = MonitorLayout.Normalize([Monitor(0, ScreenRect.Empty)], Desktop, 1.5);

        var only = Assert.Single(result);
        Assert.Equal(new MonitorInfo(0, "Display 1", Desktop, 1.5, IsPrimary: true), only);
        Assert.Equal(Desktop, CoordinateMapper.VirtualBounds(result.Select(m => m.Bounds)));
    }

    [Fact]
    public void The_desktop_stands_in_when_nothing_was_reported() =>
        Assert.Equal(Desktop, Assert.Single(MonitorLayout.Normalize([], Desktop)).Bounds);

    [Fact]
    public void The_stand_in_never_has_an_unusable_scaling() =>
        Assert.Equal(1, Assert.Single(MonitorLayout.Normalize([], Desktop, 0)).Scaling);

    [Fact]
    public void Nothing_is_invented_when_the_desktop_is_unknown_too()
    {
        Assert.Empty(MonitorLayout.Normalize([]));
        Assert.Empty(MonitorLayout.Normalize([Monitor(0, ScreenRect.Empty)]));
    }
}

public class PixelBufferTests
{
    [Fact]
    public void Crop_copies_exactly_the_requested_pixels()
    {
        using var source = PixelBuffer.Allocate(4, 3, isOpaque: true);
        for (var y = 0; y < 3; y++)
        {
            var row = source.Row(y);
            for (var x = 0; x < 4; x++) row[x * 4] = (byte)(y * 10 + x);
        }

        using var crop = source.Crop(new ScreenRect(1, 1, 2, 2));
        Assert.Equal((2, 2, true), (crop.Width, crop.Height, crop.IsOpaque));
        Assert.Equal(11, crop.Row(0)[0]);
        Assert.Equal(12, crop.Row(0)[4]);
        Assert.Equal(21, crop.Row(1)[0]);
        Assert.Equal(22, crop.Row(1)[4]);
    }

    [Fact]
    public void Crop_is_clipped_to_the_image_and_rejects_regions_outside()
    {
        using var source = PixelBuffer.Allocate(10, 10, isOpaque: false);
        using var crop = source.Crop(new ScreenRect(8, 8, 50, 50));
        Assert.Equal((2, 2), (crop.Width, crop.Height));
        Assert.Throws<ArgumentException>(() => source.Crop(new ScreenRect(20, 20, 5, 5)));
    }

    [Fact]
    public void Disposed_buffer_cannot_be_read()
    {
        var buffer = PixelBuffer.Allocate(1, 1, isOpaque: true);
        buffer.Dispose();
        buffer.Dispose();
        Assert.True(buffer.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() => buffer.Pointer);
    }
}
