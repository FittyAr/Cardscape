using System.Collections.Concurrent;
using Cardscape.Web.Services.Api;
using Microsoft.JSInterop;

namespace Cardscape.Web.Services;

/// <summary>
/// Object URLs for image attachments (M4). Downloads go through the
/// authenticated API, so an &lt;img src&gt; cannot point at them; each image
/// is fetched once, turned into a blob: URL and shared by every thumbnail
/// and card cover that shows it.
/// </summary>
public sealed class AttachmentImageCache(IAttachmentsApiClient attachments, IJSRuntime js)
{
    /// <summary>Images larger than this show the generic file icon instead.</summary>
    public const long MaxBytes = 8 * 1024 * 1024;

    private readonly ConcurrentDictionary<Guid, Task<string?>> _urls = new();

    public static bool IsImage(string? mimeType) =>
        mimeType is not null && mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
        && !mimeType.Contains("svg", StringComparison.OrdinalIgnoreCase);

    public Task<string?> GetUrlAsync(Guid cardId, Guid attachmentId, string mimeType = "image/*") =>
        _urls.GetOrAdd(attachmentId, _ => LoadAsync(cardId, attachmentId, mimeType));

    private async Task<string?> LoadAsync(Guid cardId, Guid attachmentId, string mimeType)
    {
        ApiResult<byte[]> bytes = await attachments.DownloadAsync(cardId, attachmentId);
        if (!bytes.IsSuccess || bytes.Value is not { Length: > 0 and <= (int)MaxBytes } data)
        {
            _urls.TryRemove(attachmentId, out _);
            return null;
        }

        return await js.InvokeAsync<string>("cardscape.blobUrl", data, mimeType);
    }
}
