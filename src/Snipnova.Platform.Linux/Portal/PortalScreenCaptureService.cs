using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Infrastructure.Imaging;
using Tmds.DBus.Protocol;

namespace Snipnova.Platform.Linux.Portal;

/// <summary>
/// Wayland screen capture through org.freedesktop.portal.Screenshot. The compositor decides whether the request
/// is allowed (and may ask the user); nothing is captured behind its back.
/// </summary>
public sealed class PortalScreenCaptureService : IScreenCaptureService
{
    private const string Service = "org.freedesktop.portal.Desktop";
    private const string ObjectPath = "/org/freedesktop/portal/desktop";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    public async Task<CapturedFrame> CaptureDesktopAsync(ScreenRect virtualBounds, bool includeCursor, CancellationToken cancellationToken)
    {
        var address = DBusAddress.Session ?? throw new InvalidOperationException("No D-Bus session bus is available, so the desktop portal cannot be reached.");
        using var connection = new DBusConnection(address);
        await connection.ConnectAsync().ConfigureAwait(false);

        var token = "snipnova_" + Guid.NewGuid().ToString("N");
        var sender = connection.UniqueName!.TrimStart(':').Replace('.', '_');
        var requestPath = $"{ObjectPath}/request/{sender}/{token}";
        var response = new TaskCompletionSource<(uint Code, string? Uri)>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Subscribe before calling so the response cannot be missed.
        using var subscription = await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Path = requestPath, Interface = "org.freedesktop.portal.Request", Member = "Response" },
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var code = reader.ReadUInt32();
                var results = reader.ReadDictionaryOfStringToVariantValue();
                return (code, results.TryGetValue("uri", out var uri) ? uri.GetString() : null);
            },
            notification =>
            {
                if (notification.HasValue) response.TrySetResult(notification.Value);
                else if (notification.Exception is { } error) response.TrySetException(error);
            },
            emitOnCapturedContext: false, ObserverFlags.None).ConfigureAwait(false);

        try
        {
            await connection.CallMethodAsync(CreateRequest(connection, token)).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException ex)
        {
            throw new InvalidOperationException(
                "The desktop portal rejected the screenshot request. Make sure xdg-desktop-portal and the backend for your desktop are installed and running. " + ex.Message, ex);
        }

        var (code, uri) = await response.Task.WaitAsync(Timeout, cancellationToken).ConfigureAwait(false);
        if (code == 1) throw new OperationCanceledException("The screenshot was declined.");
        if (code != 0 || uri is null || !Uri.TryCreate(uri, UriKind.Absolute, out var location) || !location.IsFile)
            throw new InvalidOperationException("The desktop portal did not return a screenshot.");

        var path = location.LocalPath;
        try
        {
            return new CapturedFrame(await Task.Run(() => SkiaImageDecoder.DecodeFile(path), cancellationToken).ConfigureAwait(false), virtualBounds);
        }
        finally
        {
            // The portal writes a file for us; it is an intermediate, not something the user asked to keep.
            try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static MessageBuffer CreateRequest(DBusConnection connection, string token)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, ObjectPath, "org.freedesktop.portal.Screenshot", "Screenshot", "sa{sv}");
        writer.WriteString(""); // no parent window
        var options = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString("handle_token");
        writer.WriteVariantString(token);
        writer.WriteDictionaryEntryStart();
        writer.WriteString("interactive");
        writer.WriteVariantBool(false);
        writer.WriteDictionaryEntryStart();
        writer.WriteString("modal");
        writer.WriteVariantBool(false);
        writer.WriteDictionaryEnd(options);
        return writer.CreateMessage();
    }
}
