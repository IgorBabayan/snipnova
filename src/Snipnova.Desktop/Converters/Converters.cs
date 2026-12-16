using System.Globalization;
using System.Text;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Snipnova.Desktop.Converters;

public static class AppConverters
{
    /// <summary>True when the bound integer equals the converter parameter.</summary>
    public static readonly IValueConverter IsIndex =
        new FuncValueConverter<int, object?, bool>((value, parameter) => parameter is string s && int.TryParse(s, out var n) && n == value);

    /// <summary>"ActiveWindow" -> "Active window".</summary>
    public static readonly IValueConverter EnumLabel = new FuncValueConverter<object?, string>(value =>
    {
        var name = value?.ToString() ?? "";
        if (name is "WebP" or "Png" or "Jpeg" or "Bmp") return name.ToUpperInvariant().Replace("WEBP", "WebP");
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) sb.Append(' ').Append(char.ToLowerInvariant(name[i]));
            else sb.Append(name[i]);
        }

        return sb.ToString();
    });

    public static readonly IValueConverter Seconds = new FuncValueConverter<int, string>(value => value == 0 ? "No delay" : $"{value} seconds");

    public static readonly IValueConverter Percent = new FuncValueConverter<double, string>(value => $"{Math.Round(value * 100)}%");

    public static readonly IValueConverter HexBrush = new FuncValueConverter<string?, IBrush?>(value =>
        Color.TryParse(value, out var color) ? new SolidColorBrush(color) : null);
}
