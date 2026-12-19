using Cardscape.Web.Services.Api;
using Microsoft.JSInterop;

namespace Cardscape.Web.Services;

/// <summary>
/// Object URLs for image attachments (M4). Downloads go through the
/// authenticated API, so an &lt;img src&gt; cannot point at them; each image
/// is fetched once, turned into a blob: URL and shared by every thumbnail
/// and card cover that shows it.
/// <para>
/// Failures are remembered too, so a missing file is not fetched again on
/// every board visit. The cache keeps at most <see cref="Capacity"/>
/// images: the least recently used one is dropped and its URL revoked.
/// An &lt;img&gt; that already shows it keeps its pixels.
/// </para>
/// </summary>
public sealed class AttachmentImageCache(IAttachmentsApiClient attachments, IJSRuntime js)
{
    /// <summary>Images larger than this show the generic file icon instead (the server caps covers at the same size).</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    /// <summary>
    /// How many images stay in memory: well above what one board shows, so
    /// an image still on screen is never the one dropped. The images are
    /// not lazy-loaded, so a dropped URL has already been painted.
    /// </summary>
    public const int Capacity = 400;

    private readonly Dictionary<Guid, LinkedListNode<Entry>> _entries = [];
    private readonly LinkedList<Entry> _recency = new();

    public static bool IsImage(string? mimeType) =>
        mimeType is not null && mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
        && !mimeType.Contains("svg", StringComparison.OrdinalIgnoreCase);

    public Task<string?> GetUrlAsync(Guid cardId, Guid attachmentId, string mimeType = "image/*")
    {
        // Blazor WebAssembly runs on one thread: no locking needed.
        if (_entries.TryGetValue(attachmentId, out LinkedListNode<Entry>? node))
        {
            _recency.Remove(node);
            _recency.AddFirst(node);
            return node.Value.Url;
        }

        Entry entry = new(attachmentId, LoadAsync(cardId, attachmentId, mimeType));
        _entries[attachmentId] = _recency.AddFirst(entry);
        Trim();
        return entry.Url;
    }

    private async Task<string?> LoadAsync(Guid cardId, Guid attachmentId, string mimeType)
    {
        try
        {
            ApiResult<byte[]> bytes = await attachments.DownloadAsync(cardId, attachmentId);
            if (!bytes.IsSuccess || bytes.Value is not { Length: > 0 and <= (int)MaxBytes } data)
            {
                return null;
            }

            return await js.InvokeAsync<string>("cardscape.blobUrl", data, mimeType);
        }
        catch (Exception ex) when (ex is HttpRequestException or JSException or TaskCanceledException)
        {
            // A cached failure: the component shows nothing instead of crashing.
            return null;
        }
    }

    private void Trim()
    {
        while (_recency.Count > Capacity && _recency.Last is { } oldest)
        {
            _recency.RemoveLast();
            _entries.Remove(oldest.Value.AttachmentId);
            _ = RevokeAsync(oldest.Value.Url);
        }
    }

    private async Task RevokeAsync(Task<string?> url)
    {
        try
        {
            if (await url is { } value)
            {
                await js.InvokeVoidAsync("cardscape.revokeBlobUrl", value);
            }
        }
        catch (JSException)
        {
            // Revoking is best effort.
        }
    }

    private sealed record Entry(Guid AttachmentId, Task<string?> Url);
}
