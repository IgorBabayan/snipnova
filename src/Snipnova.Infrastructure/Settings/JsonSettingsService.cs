using System.Text.Json;
using System.Text.Json.Serialization;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Settings;

namespace Snipnova.Infrastructure.Settings;

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
    /// <summary>Source generated (reflection free) serialization with a hand-editable output format.</summary>
    public static SettingsJsonContext Relaxed { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Shortcuts such as "Ctrl+Shift+S" stay readable instead of being written as \u002B escapes.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}

public static class SettingsSerializer
{
    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, SettingsJsonContext.Relaxed.AppSettings);

    /// <summary>Never throws: unreadable content yields default settings.</summary>
    public static AppSettings Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AppSettings();
        try
        {
            return (JsonSerializer.Deserialize(json, SettingsJsonContext.Relaxed.AppSettings) ?? new AppSettings()).Normalize();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }
}

public static class AppPaths
{
    /// <summary>%APPDATA%\Snipnova on Windows, $XDG_CONFIG_HOME/snipnova (~/.config/snipnova) on Linux.</summary>
    public static string ConfigDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return Path.Combine(root, OperatingSystem.IsWindows() ? "Snipnova" : "snipnova");
        }
    }
}

public sealed class JsonSettingsService(string? filePath = null) : ISettingsService
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public string FilePath { get; } = filePath ?? Path.Combine(AppPaths.ConfigDirectory, "settings.json");
    public AppSettings Current { get; private set; } = new();
    public bool HasExistingSettings { get; private set; }
    public event Action<AppSettings>? Changed;

    public void Load()
    {
        try
        {
            var exists = File.Exists(FilePath);
            Current = exists ? SettingsSerializer.Deserialize(File.ReadAllText(FilePath)) : new AppSettings();
            HasExistingSettings = exists;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Current = new AppSettings();
            HasExistingSettings = false;
        }
    }

    public async Task SaveAsync()
    {
        // Serialize on the caller's thread so the snapshot is consistent, write in the background.
        var json = SettingsSerializer.Serialize(Current);
        Changed?.Invoke(Current);

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            await File.WriteAllTextAsync(temp, json).ConfigureAwait(false);
            File.Move(temp, FilePath, overwrite: true);
            HasExistingSettings = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings stay in memory; the next change retries.
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
