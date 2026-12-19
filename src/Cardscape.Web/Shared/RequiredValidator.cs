using Radzen;
using Radzen.Blazor;

namespace Cardscape.Web.Shared;

/// <summary>
/// <see cref="RadzenRequiredValidator"/> that also rejects text made only
/// of whitespace. The server trims names and answered "name is required"
/// after a round trip; the form now says so while the user types.
/// </summary>
public sealed class RequiredValidator : RadzenRequiredValidator
{
    protected override bool Validate(IRadzenFormComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (component.GetValue() is string text && string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return base.Validate(component);
    }
}
