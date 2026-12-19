using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Localization;

namespace Cardscape.Web.Shared;

/// <summary>Short text for a custom-field value on a kanban card front (M1).</summary>
public static class CardFrontFields
{
    /// <summary>The value as shown on the card, or null when there is nothing to show.</summary>
    public static string? Format(CustomFieldValueDto value, IStringLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(localizer);
        if (string.IsNullOrWhiteSpace(value.ValueJson))
        {
            return null;
        }

        string raw;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(value.ValueJson);
            raw = doc.RootElement.ValueKind == JsonValueKind.String
                ? doc.RootElement.GetString() ?? string.Empty
                : doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            raw = value.ValueJson.Trim('"');
        }

        return value.Kind switch
        {
            CustomFieldKind.Checkbox => string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ? localizer["CardFieldYes"].Value : null,
            CustomFieldKind.Date => DateOnly.TryParse(raw, CultureInfo.InvariantCulture, out DateOnly date)
                ? date.ToString("d MMM", CultureInfo.CurrentCulture)
                : raw,
            CustomFieldKind.Number => decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
                ? number.ToString("G29", CultureInfo.CurrentCulture)
                : raw,
            _ => raw.Length > 40 ? raw[..39] + "…" : raw,
        };
    }
}
