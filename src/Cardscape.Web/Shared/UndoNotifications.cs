using Microsoft.AspNetCore.Components;
using Radzen;

namespace Cardscape.Web.Shared;

/// <summary>
/// "Archived · Undo" toasts (M9). Archiving no longer needs a
/// confirmation to be safe: the toast stays a few seconds with a button
/// that restores what was archived.
/// </summary>
public static class UndoNotifications
{
    public static void ShowUndo(this NotificationService notifications, string summary, string text, Func<Task> undo)
    {
        ArgumentNullException.ThrowIfNull(notifications);
        ArgumentNullException.ThrowIfNull(undo);

        var message = new NotificationMessage
        {
            Severity = NotificationSeverity.Info,
            Summary = summary,
            Duration = 10000,
            CloseOnClick = false,
        };
        message.DetailContent = service => builder =>
        {
            builder.OpenComponent<UndoToast>(0);
            builder.AddComponentParameter(1, nameof(UndoToast.Text), text);
            builder.AddComponentParameter(2, nameof(UndoToast.OnUndo), undo);
            builder.AddComponentParameter(3, nameof(UndoToast.Service), service);
            builder.AddComponentParameter(4, nameof(UndoToast.Message), message);
            builder.CloseComponent();
        };
        notifications.Notify(message);
    }
}
