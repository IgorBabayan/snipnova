using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Core.Editing;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Editing;

/// <summary>
/// The contextual properties panel and its colour picker. It shows the properties of the active tool, or of
/// the selected annotations, and hands every change to the editor, which applies it and records it for undo.
/// </summary>
public sealed partial class ToolPropertiesViewModel : ObservableObject
{
    /// <summary>The frequently used colours offered first in the panel and the picker.</summary>
    public static readonly string[] FrequentColors =
    [
        "#E5484D", "#F76B15", "#FFD60A", "#30A46C", "#0090FF", "#7C5CFF", "#D6409F", "#FFFFFF", "#8B8D98", "#000000",
    ];

    private readonly Action<Func<ToolProperties, ToolProperties>, string> _change;
    private readonly EditorSettings _settings;
    private readonly Func<IReadOnlyList<string>> _fontFamilies;
    private IReadOnlyList<string>? _families;
    private bool _loading;

    public ToolPropertiesViewModel(
        EditorSettings settings, Func<IReadOnlyList<string>> fontFamilies, Action<Func<ToolProperties, ToolProperties>, string> change)
    {
        _settings = settings;
        _change = change;
        _fontFamilies = fontFamilies;
        RecentColors = new ObservableCollection<string>(settings.RecentColors);
        CustomColors = new ObservableCollection<string>(settings.CustomColors);
        RecentColors.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentColors));
        CustomColors.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasCustomColors));
    }

    /// <summary>Listing the installed fonts takes a moment, so it waits until the text properties are first shown.</summary>
    public IReadOnlyList<string> FontFamilies => _families ??= _fontFamilies();
    public string[] Palette => FrequentColors;
    public string[] QuickColors { get; } = FrequentColors[..7];
    public ObservableCollection<string> RecentColors { get; }
    public ObservableCollection<string> CustomColors { get; }
    public bool HasRecentColors => RecentColors.Count > 0;
    public bool HasCustomColors => CustomColors.Count > 0;
    public TextAlignmentMode[] Alignments { get; } = Enum.GetValues<TextAlignmentMode>();
    public ArrowheadStyle[] Arrowheads { get; } = Enum.GetValues<ArrowheadStyle>();
    public StepShape[] StepShapes { get; } = Enum.GetValues<StepShape>();

    /// <summary>Raised when the user asks to pick a colour from the screenshot.</summary>
    public event Action? EyedropperRequested;
    /// <summary>Raised when the step counter's next number was edited in the panel.</summary>
    public event Action<int>? NextStepEdited;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAny), nameof(HasColor), nameof(HasSecondaryColor), nameof(HasThickness), nameof(HasOpacity),
        nameof(HasFont), nameof(HasCornerRadius), nameof(HasArrowhead), nameof(HasBlur), nameof(HasPixelSize), nameof(HasStepSize), nameof(HasStepStart))]
    private ToolPropertyFlags _flags;

    [ObservableProperty] private string _secondaryLabel = "Fill";
    [ObservableProperty] private string _colorHex = EditorSettings.DefaultColor;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSecondaryValue))] private string? _secondaryHex;
    [ObservableProperty] private double _thickness = 3;
    [ObservableProperty] private double _opacity = 1;
    [ObservableProperty] private string _fontFamily = TextAnnotation.DefaultFontFamily;
    [ObservableProperty] private double _fontSize = 18;
    [ObservableProperty] private bool _bold;
    [ObservableProperty] private bool _italic;
    [ObservableProperty] private bool _underline;
    [ObservableProperty] private TextAlignmentMode _alignment;
    [ObservableProperty] private double _cornerRadius;
    [ObservableProperty] private ArrowheadStyle _arrowhead;
    [ObservableProperty] private double _blurIntensity = 12;
    [ObservableProperty] private double _pixelSize = 12;
    [ObservableProperty] private double _stepSize = 28;
    [ObservableProperty] private StepShape _stepShape;
    [ObservableProperty] private int _nextStep = 1;

    // Colour picker
    [ObservableProperty] private bool _isPickerOpen;
    [ObservableProperty] private bool _pickerEditsSecondary;
    [ObservableProperty] private string _hexText = EditorSettings.DefaultColor;
    [ObservableProperty] private double _red;
    [ObservableProperty] private double _green;
    [ObservableProperty] private double _blue;
    [ObservableProperty] private double _alpha = 255;

    public bool HasAny => Flags != ToolPropertyFlags.None;
    public bool HasColor => Flags.HasFlag(ToolPropertyFlags.Color);
    public bool HasSecondaryColor => Flags.HasFlag(ToolPropertyFlags.SecondaryColor);
    public bool HasSecondaryValue => SecondaryHex is not null;
    public bool HasThickness => Flags.HasFlag(ToolPropertyFlags.Thickness);
    public bool HasOpacity => Flags.HasFlag(ToolPropertyFlags.Opacity);
    public bool HasFont => Flags.HasFlag(ToolPropertyFlags.Font);
    public bool HasCornerRadius => Flags.HasFlag(ToolPropertyFlags.CornerRadius);
    public bool HasArrowhead => Flags.HasFlag(ToolPropertyFlags.Arrowhead);
    public bool HasBlur => Flags.HasFlag(ToolPropertyFlags.BlurIntensity);
    public bool HasPixelSize => Flags.HasFlag(ToolPropertyFlags.PixelSize);
    public bool HasStepSize => Flags.HasFlag(ToolPropertyFlags.StepSize);
    public bool HasStepStart => Flags.HasFlag(ToolPropertyFlags.StepStart);

    /// <summary>Shows the given properties without treating them as changes made by the user.</summary>
    public void Load(ToolProperties p, ToolPropertyFlags flags, string secondaryLabel, int nextStep)
    {
        _loading = true;
        Flags = flags;
        SecondaryLabel = secondaryLabel;
        ColorHex = p.Color.ToHex();
        SecondaryHex = p.SecondaryColor?.ToHex();
        Thickness = p.Thickness;
        Opacity = p.Opacity;
        FontFamily = p.FontFamily;
        FontSize = p.FontSize;
        Bold = p.Bold;
        Italic = p.Italic;
        Underline = p.Underline;
        Alignment = p.Alignment;
        CornerRadius = p.CornerRadius;
        Arrowhead = p.Arrowhead;
        BlurIntensity = p.BlurIntensity;
        PixelSize = p.PixelSize;
        StepSize = p.StepSize;
        StepShape = p.StepShape;
        NextStep = nextStep;
        if (!HasColor) IsPickerOpen = false;
        else if (PickerEditsSecondary && !HasSecondaryColor) PickerEditsSecondary = false;
        SyncPicker();
        _loading = false;
    }

    /// <summary>Sets the main colour, for example from the eyedropper.</summary>
    public void SetColor(Rgba color)
    {
        ColorHex = color.ToHex();
        Remember(color);
    }

    [RelayCommand]
    private void PickColor(string hex)
    {
        if (!Rgba.TryParse(hex, out var color)) return;
        if (PickerEditsSecondary && IsPickerOpen) SecondaryHex = color.ToHex();
        else ColorHex = color.ToHex();
        Remember(color);
        SyncPicker();
    }

    /// <summary>Opens the picker for the main colour ("primary") or the second one ("secondary"); the same target again closes it.</summary>
    [RelayCommand]
    private void TogglePicker(string? target)
    {
        var secondary = target == "secondary" && HasSecondaryColor;
        if (!HasColor)
        {
            IsPickerOpen = false;
            return;
        }

        if (IsPickerOpen && PickerEditsSecondary == secondary)
        {
            IsPickerOpen = false;
            return;
        }

        PickerEditsSecondary = secondary;
        IsPickerOpen = true;
        SyncPicker();
    }

    [RelayCommand] private void ClosePicker() => IsPickerOpen = false;
    [RelayCommand] private void ClearSecondary() => SecondaryHex = null;

    [RelayCommand]
    private void AddCustomColor()
    {
        if (!Rgba.TryParse(HexText, out var color)) return;
        var hex = color.ToHex();
        if (CustomColors.Contains(hex)) return;
        CustomColors.Insert(0, hex);
        while (CustomColors.Count > 24) CustomColors.RemoveAt(CustomColors.Count - 1);
        _settings.CustomColors = [.. CustomColors];
    }

    [RelayCommand] private void StartEyedropper() => EyedropperRequested?.Invoke();
    [RelayCommand]
    private void StepFontSize(string direction) =>
        FontSize = Math.Clamp(Math.Round(FontSize) + (direction == "-" ? -1 : 1), ToolLimits.MinFontSize, ToolLimits.MaxFontSize);

    [RelayCommand]
    private void StepNumber(string direction) => NextStep = Math.Clamp(NextStep + (direction == "-" ? -1 : 1), 0, 9999);

    [RelayCommand]
    private void ToggleStyle(string style)
    {
        switch (style)
        {
            case "bold": Bold = !Bold; break;
            case "italic": Italic = !Italic; break;
            case "underline": Underline = !Underline; break;
        }
    }

    [RelayCommand] private void SetAlignment(TextAlignmentMode value) => Alignment = value;
    [RelayCommand] private void SetArrowhead(ArrowheadStyle value) => Arrowhead = value;
    [RelayCommand] private void SetStepShape(StepShape value) => StepShape = value;
    [RelayCommand] private void StepThickness(string direction) => Thickness = Math.Clamp(Thickness + (direction == "-" ? -1 : 1), ToolLimits.MinThickness, ToolLimits.MaxThickness);

    /// <summary>Puts a colour that was used at the front of the recent colours, which persist between sessions.</summary>
    public void Remember(Rgba color)
    {
        if (!_settings.RememberColor(color)) return;
        RecentColors.Clear();
        foreach (var hex in _settings.RecentColors) RecentColors.Add(hex);
    }

    partial void OnColorHexChanged(string value) => Change(p => p with { Color = Rgba.Parse(value, p.Color) }, "color");
    partial void OnSecondaryHexChanged(string? value) => Change(p => p with { SecondaryColor = Rgba.TryParse(value, out var c) ? c : null }, "secondary");
    partial void OnThicknessChanged(double value) => Change(p => p with { Thickness = value }, "thickness");
    partial void OnOpacityChanged(double value) => Change(p => p with { Opacity = value }, "opacity");
    partial void OnFontFamilyChanged(string value) => Change(p => p with { FontFamily = value ?? TextAnnotation.DefaultFontFamily }, "fontFamily");
    partial void OnFontSizeChanged(double value) => Change(p => p with { FontSize = value }, "fontSize");
    partial void OnBoldChanged(bool value) => Change(p => p with { Bold = value }, "bold");
    partial void OnItalicChanged(bool value) => Change(p => p with { Italic = value }, "italic");
    partial void OnUnderlineChanged(bool value) => Change(p => p with { Underline = value }, "underline");
    partial void OnAlignmentChanged(TextAlignmentMode value) => Change(p => p with { Alignment = value }, "alignment");
    partial void OnCornerRadiusChanged(double value) => Change(p => p with { CornerRadius = value }, "cornerRadius");
    partial void OnArrowheadChanged(ArrowheadStyle value) => Change(p => p with { Arrowhead = value }, "arrowhead");
    partial void OnBlurIntensityChanged(double value) => Change(p => p with { BlurIntensity = value }, "blur");
    partial void OnPixelSizeChanged(double value) => Change(p => p with { PixelSize = value }, "pixelSize");
    partial void OnStepSizeChanged(double value) => Change(p => p with { StepSize = value }, "stepSize");
    partial void OnStepShapeChanged(StepShape value) => Change(p => p with { StepShape = value }, "stepShape");

    partial void OnNextStepChanged(int value)
    {
        if (!_loading) NextStepEdited?.Invoke(value);
    }

    partial void OnHexTextChanged(string value)
    {
        if (_loading || !Rgba.TryParse(value, out var color)) return;
        ApplyPicker(color);
    }

    partial void OnRedChanged(double value) => ApplyChannels();
    partial void OnGreenChanged(double value) => ApplyChannels();
    partial void OnBlueChanged(double value) => ApplyChannels();
    partial void OnAlphaChanged(double value) => ApplyChannels();

    private void ApplyChannels()
    {
        if (_loading) return;
        ApplyPicker(new Rgba(Channel(Red), Channel(Green), Channel(Blue), Channel(Alpha)));

        static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
    }

    private void ApplyPicker(Rgba color)
    {
        if (PickerEditsSecondary) SecondaryHex = color.ToHex();
        else ColorHex = color.ToHex();
        SyncPicker();
    }

    /// <summary>Brings the HEX field and the channel sliders in line with the colour the picker edits.</summary>
    private void SyncPicker()
    {
        var color = Rgba.Parse((PickerEditsSecondary ? SecondaryHex : ColorHex) ?? ColorHex, Rgba.Black);
        var wasLoading = _loading;
        _loading = true;
        // Text the user is typing is left alone while it already means the same colour.
        if (!Rgba.TryParse(HexText, out var typed) || typed != color) HexText = color.ToHex();
        Red = color.R;
        Green = color.G;
        Blue = color.B;
        Alpha = color.A;
        _loading = wasLoading;
    }

    private void Change(Func<ToolProperties, ToolProperties> change, string name)
    {
        if (!_loading) _change(change, name);
    }
}
