using System.Text.Json;

namespace Cardscape.Web.Services.Api;

/// <summary>
/// Turns the machine-readable <c>code</c> the API puts on every error
/// (ProblemDetails extension, <c>{ code }</c> or <c>{ error: { code } }</c>)
/// into a message in the UI language. The API's own message is English
/// only, so without this a Spanish screen showed "Reset token has
/// already been used." A code with no translation keeps the API message.
/// </summary>
public static class ApiErrorTranslator
{
    /// <summary>Resolves a resource key to its localized text, or null when
    /// the key does not exist. Wired in Program.cs to the shared localizer.</summary>
    public static Func<string, string?>? Lookup { get; set; }

    /// <summary>The resource key for an API error code.</summary>
    public static string KeyFor(string code) => "ApiError_" + code.Replace('.', '_');

    public static string? TryTranslate(string body)
    {
        if (Lookup is null || string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        string? code = ReadCode(body);
        return code is null ? null : Lookup(KeyFor(code));
    }

    private static string? ReadCode(string body)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (TryGetString(root, "code") is { } top)
            {
                return top;
            }

            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "error", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.Object
                    && TryGetString(property.Value, "code") is { } nested)
                {
                    return nested;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON: nothing to translate.
        }

        return null;
    }

    private static string? TryGetString(JsonElement element, string name)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                string? value = property.Value.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
    }
}
