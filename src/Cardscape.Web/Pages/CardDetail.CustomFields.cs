using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Cardscape.Web.Services;
using Cardscape.Web.Shared;

namespace Cardscape.Web.Pages;

// Custom-field values on the card. Board admins define the fields on
// /boards/{id}/custom-fields; this partial lists every definition of
// the card's board with an editor for its kind and saves each change
// straight away (an empty value clears it). Before this, the card only
// showed values that already existed and offered no way to set one.
public partial class CardDetail
{
    private IReadOnlyList<CustomFieldDefinitionDto> _fieldDefinitions = [];

    private enum FieldSaveState { Saving, Saved }

    // Per-field "Saving…" / "Saved" hint: values save on change with no
    // button, so without it nothing told the user the value was kept.
    private readonly Dictionary<Guid, FieldSaveState> _fieldStatus = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _fieldStatusTimers = [];

    private async Task LoadFieldDefinitionsAsync()
    {
        ApiResult<IReadOnlyList<CustomFieldDefinitionDto>> definitions =
            await CustomFields.ListForBoardAsync(_boardId);
        _fieldDefinitions = definitions.IsSuccess
            ? (definitions.Value ?? []).OrderBy(field => field.Position).ThenBy(field => field.Name).ToList()
            : [];
    }

    private string? RawFieldValue(Guid fieldId) =>
        _fieldValues?.FirstOrDefault(value => value.FieldDefinitionId == fieldId)?.ValueJson;

    private string FieldText(Guid fieldId)
    {
        string? raw = RawFieldValue(fieldId);
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.String
                ? doc.RootElement.GetString() ?? string.Empty
                : doc.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return raw.Trim('"');
        }
    }

    private decimal? FieldNumber(Guid fieldId) =>
        decimal.TryParse(FieldText(fieldId), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
            ? number
            : null;

    private DateTime? FieldDate(Guid fieldId) =>
        DateTimeOffset.TryParse(FieldText(fieldId), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset date)
            ? date.Date
            : null;

    private bool FieldChecked(Guid fieldId) =>
        string.Equals(FieldText(fieldId), "true", StringComparison.OrdinalIgnoreCase);

    private static List<string> FieldOptions(CustomFieldDefinitionDto field)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(field.OptionsJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private Task SaveTextFieldAsync(CustomFieldDefinitionDto field, string? text) =>
        SaveFieldValueAsync(field, string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Serialize(text.Trim()));

    private Task SaveNumberFieldAsync(CustomFieldDefinitionDto field, decimal? number) =>
        SaveFieldValueAsync(field, number?.ToString(CultureInfo.InvariantCulture));

    private Task SaveDateFieldAsync(CustomFieldDefinitionDto field, DateTime? date) =>
        SaveFieldValueAsync(field, date is null
            ? null
            : JsonSerializer.Serialize(DateOnly.FromDateTime(date.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));

    private Task SaveDropdownFieldAsync(CustomFieldDefinitionDto field, object? option) =>
        SaveFieldValueAsync(field, option is string { Length: > 0 } text ? JsonSerializer.Serialize(text) : null);

    private Task SaveCheckboxFieldAsync(CustomFieldDefinitionDto field, bool isChecked) =>
        SaveFieldValueAsync(field, isChecked ? "true" : "false");

    // Enter in a typed date: blur so the picker parses and raises Change.
    private async Task OnFieldDateKeyDownAsync(KeyboardEventArgs args)
    {
        if (args.IsEnter)
        {
            await JS.InvokeVoidAsync("cardscape.blurActive");
        }
    }

    private async Task SaveFieldValueAsync(CustomFieldDefinitionDto field, string? valueJson)
    {
        if (_fieldStatusTimers.Remove(field.Id, out CancellationTokenSource? previous))
        {
            await previous.CancelAsync();
            previous.Dispose();
        }

        _fieldStatus[field.Id] = FieldSaveState.Saving;
        ApiResult<CustomFieldValueDto> result = await CustomFields.SetValueAsync(
            CardId, field.Id, new SetCustomFieldValueRequestDto(valueJson));
        CaptureCommandOutcome(result, field.Name);
        if (!result.IsSuccess)
        {
            _fieldStatus.Remove(field.Id);
            return;
        }

        _fieldStatus[field.Id] = FieldSaveState.Saved;
        _ = ClearFieldStatusLaterAsync(field.Id);

        List<CustomFieldValueDto> values = (_fieldValues ?? [])
            .Where(value => value.FieldDefinitionId != field.Id)
            .ToList();
        if (valueJson is not null)
        {
            values.Add(new CustomFieldValueDto(field.Id, CardId, field.Kind, valueJson, field.Name, field.Position));
        }

        _fieldValues = values;
    }

    private async Task ClearFieldStatusLaterAsync(Guid fieldId)
    {
        var cts = new CancellationTokenSource();
        _fieldStatusTimers[fieldId] = cts;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2.5), cts.Token);
            _fieldStatus.Remove(fieldId);
            _fieldStatusTimers.Remove(fieldId);
            cts.Dispose();
            await InvokeAsync(StateHasChanged);
        }
        catch (OperationCanceledException)
        {
            // A newer save for the same field took over the hint.
        }
    }
}
