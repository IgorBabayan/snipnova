using Snipnova.Application.Abstractions;
using Snipnova.Core.Imaging;
using Snipnova.Core.Settings;
using Snipnova.Core.Storage;

namespace Snipnova.Application.Capture;

/// <param name="Action">What was done with the screenshot when it went neither to the clipboard nor to the screenshot folder, e.g. "Screenshot pinned".</param>
public sealed record CaptureOutputResult(bool Copied, string? SavedPath, IReadOnlyList<string> Errors, string? Action = null)
{
    public bool Succeeded => Copied || SavedPath is not null || Action is not null;

    public string Message => Action ?? (Copied, SavedPath) switch
    {
        (true, not null) => "Screenshot copied and saved",
        (true, null) => "Screenshot copied to clipboard",
        (false, not null) => "Screenshot saved",
        _ => Errors.Count > 0 ? "Screenshot failed" : "Screenshot discarded",
    };

    /// <summary>The full path of a saved screenshot: a file name alone does not tell which folder to look in.</summary>
    public string? Detail => Errors.Count > 0 ? string.Join(" ", Errors) : SavedPath;
}

/// <summary>Delivers a finished screenshot to the clipboard and/or disk. Both targets work independently of each other.</summary>
public sealed class CaptureOutputPipeline(
    IClipboardService clipboard,
    IScreenshotStorageService storage,
    IDialogService dialogs,
    TimeProvider time)
{
    /// <param name="saveAs">Ask where to save this screenshot even when the settings save without asking.</param>
    public async Task<CaptureOutputResult> ProcessAsync(
        PixelBuffer image, bool copy, bool save, OutputSettings settings, CancellationToken cancellationToken, bool saveAs = false)
    {
        if (!copy && !save) copy = true;

        var errors = new List<string>(2);
        var timestamp = time.GetLocalNow().DateTime;

        // Start saving first so encoding runs on the thread pool while the clipboard is being filled.
        Task<string?>? saveTask = save ? SaveAsync(image, settings, timestamp, saveAs, cancellationToken) : null;

        var copied = false;
        if (copy)
        {
            try
            {
                await clipboard.SetImageAsync(image, cancellationToken).ConfigureAwait(false);
                copied = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"Could not copy to the clipboard: {ex.Message}");
            }
        }

        string? savedPath = null;
        if (saveTask is not null)
        {
            try
            {
                savedPath = await saveTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"Could not save the screenshot: {ex.Message}");
            }
        }

        return new CaptureOutputResult(copied, savedPath, errors);
    }

    /// <summary>Copies text, such as a colour value, to the clipboard. Failures are ignored: there is nothing to retry.</summary>
    public async Task CopyTextAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            await clipboard.SetTextAsync(text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }
    }

    private async Task<string?> SaveAsync(
        PixelBuffer image, OutputSettings settings, DateTime timestamp, bool saveAs, CancellationToken cancellationToken)
    {
        if (!saveAs && !settings.AskWhereToSave)
            return await storage.SaveAsync(image, settings, timestamp, cancellationToken).ConfigureAwait(false);

        var suggested = FilenamePattern.FormatWithExtension(settings.FilenamePattern, timestamp, settings.Format);
        var path = await dialogs.PickSaveFileAsync(suggested, settings.Format, storage.ResolveDirectory(settings)).ConfigureAwait(false);
        return path is null ? null : await storage.SaveAsAsync(image, path, settings, cancellationToken).ConfigureAwait(false);
    }
}
