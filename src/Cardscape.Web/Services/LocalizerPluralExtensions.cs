using Microsoft.Extensions.Localization;

namespace Cardscape.Web.Services;

/// <summary>
/// Minimal one/other plural selection for count-bearing strings.
/// Both supported cultures (English and Spanish) only distinguish
/// "exactly one" from everything else, so a resource named
/// <c>{key}One</c> is used when <paramref name="count"/> is 1 and
/// <c>{key}</c> otherwise. When the singular key is missing the plural
/// form is returned, so callers degrade to the old behaviour.
/// </summary>
public static class LocalizerPluralExtensions
{
    public static LocalizedString Plural(this IStringLocalizer localizer, string key, int count, params object[] extraArguments)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        object[] arguments = [count, .. extraArguments];
        if (count == 1)
        {
            LocalizedString singular = localizer[key + "One", arguments];
            if (!singular.ResourceNotFound)
            {
                return singular;
            }
        }

        return localizer[key, arguments];
    }
}
