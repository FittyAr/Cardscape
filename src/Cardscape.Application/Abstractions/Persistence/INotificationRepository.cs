using Cardscape.Domain.Notifications;

namespace Cardscape.Application.Abstractions.Persistence;

public interface INotificationRepository : IRepository<Notification, NotificationId>
{
    Task<IReadOnlyList<Notification>> ListForUserAsync(Guid userId, bool unreadOnly, int skip, int take, CancellationToken ct = default);

    /// <summary>
    /// Who, among <paramref name="userIds"/>, already has a mention
    /// notification for the comment, read or not.
    /// </summary>
    Task<IReadOnlySet<Guid>> ListUsersNotifiedOfMentionAsync(
        Guid commentId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    Task<int> CountUnreadAsync(Guid userId, CancellationToken ct = default);
    Task<int> MarkAllReadAsync(Guid userId, DateTimeOffset readAt, CancellationToken ct = default);
}
