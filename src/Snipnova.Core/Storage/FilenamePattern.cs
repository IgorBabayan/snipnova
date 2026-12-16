using System.Globalization;
using System.Text.RegularExpressions;
using Snipnova.Core.Imaging;

namespace Snipnova.Core.Storage;

/// <summary>
/// Expands screenshot file name patterns such as <c>Screenshot_yyyy-MM-dd_HH-mm-ss</c>.
/// Date tokens are only replaced when they are not embedded in a longer word, so literal text like
/// "Summary" is left untouched.
/// </summary>
public static partial class FilenamePattern
{
    public const string Default = "Screenshot_yyyy-MM-dd_HH-mm-ss";

    [GeneratedRegex("(?<![A-Za-z])(yyyy|yy|MM|dd|HH|mm|ss|fff)(?![A-Za-z])")]
    private static partial Regex TokenRegex();

    /// <summary>Returns the file name without extension.</summary>
    public static string Format(string? pattern, DateTime timestamp)
    {
        if (string.IsNullOrWhiteSpace(pattern)) pattern = Default;
        // A user may have typed an extension into the pattern; the configured format decides the real one.
        var ext = Path.GetExtension(pattern);
        if (ImageFormatExtensions.TryFromExtension(ext, out _)) pattern = pattern[..^ext.Length];

        var expanded = TokenRegex().Replace(pattern, m => timestamp.ToString(m.Value == "fff" ? "fff" : m.Value, CultureInfo.InvariantCulture));
        var name = Sanitize(expanded);
        return name.Length == 0 ? Format(Default, timestamp) : name;
    }

    public static string FormatWithExtension(string? pattern, DateTime timestamp, ImageFormat format) =>
        Format(pattern, timestamp) + format.Extension();

    private static string Sanitize(string name)
    {
        // The union of characters that are invalid on Windows and Linux keeps files portable.
        ReadOnlySpan<char> invalid = "<>:\"/\\|?*";
        Span<char> buffer = name.Length <= 256 ? stackalloc char[name.Length] : new char[name.Length];
        var n = 0;
        foreach (var c in name)
            buffer[n++] = c < 32 || invalid.Contains(c) ? '_' : c;
        return new string(buffer[..n]).Trim(' ', '.');
    }
}

public static class FileCollisionResolver
{
    /// <summary>Returns a path in <paramref name="directory"/> that does not exist yet, appending " (2)", " (3)", … when needed.</summary>
    public static string Resolve(string directory, string fileNameWithoutExtension, string extension, Func<string, bool> exists, int startAt = 1)
    {
        for (var i = Math.Max(1, startAt); ; i++)
        {
            var name = i == 1 ? fileNameWithoutExtension : $"{fileNameWithoutExtension} ({i})";
            var candidate = Path.Combine(directory, name + extension);
            if (!exists(candidate)) return candidate;
        }
    }
}
