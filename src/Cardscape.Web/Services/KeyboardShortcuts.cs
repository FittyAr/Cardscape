using Microsoft.JSInterop;

namespace Cardscape.Web.Services;

/// <summary>
/// Single-key shortcuts (M6). One document-level listener in
/// cardscape-helpers.js ignores keys typed into fields and with
/// modifiers, handles "/" itself (focus the search box) and forwards
/// the rest here; pages subscribe to <see cref="Pressed"/> while they
/// are on screen.
/// </summary>
public sealed class KeyboardShortcuts(IJSRuntime js) : IAsyncDisposable
{
    private DotNetObjectReference<KeyboardShortcuts>? _reference;

    /// <summary>Raised with the key ("?", "n", "e") on the renderer's thread.</summary>
    public event Func<string, Task>? Pressed;

    public async Task StartAsync()
    {
        if (_reference is not null)
        {
            return;
        }

        _reference = DotNetObjectReference.Create(this);
        await js.InvokeVoidAsync("cardscape.registerShortcuts", _reference);
    }

    [JSInvokable]
    public async Task OnShortcutAsync(string key)
    {
        if (Pressed is not { } handlers)
        {
            return;
        }

        foreach (Func<string, Task> handler in handlers.GetInvocationList().Cast<Func<string, Task>>())
        {
            await handler(key);
        }
    }

    public ValueTask DisposeAsync()
    {
        _reference?.Dispose();
        _reference = null;
        return ValueTask.CompletedTask;
    }
}
