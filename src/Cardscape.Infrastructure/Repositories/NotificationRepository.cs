using System.Linq.Expressions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Domain.Notifications;
using Cardscape.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;



namespace Cardscape.Infrastructure.Repositories;

public sealed class NotificationRepository(CardscapeDbContext db) : RepositoryBase<Notification, NotificationId>(db), INotificationRepository
{
    public async Task<IReadOnlyList<Notification>> ListForUserAsync(
        Guid userId, bool unreadOnly, int skip, int take, CancellationToken ct = default)
    {
        IQueryable<Notification> query = Set
            .AsNoTracking()
            .Where(notification => notification.UserId == userId);
        if (unreadOnly)
        {
            query = query.Where(notification => !notification.IsRead);
        }

        return await query.ToListOrderedAsync(
            Db, notification => notification.CreatedAt, descending: true, skip, take, ct);
    }

    public async Task<IReadOnlySet<Guid>> ListUsersNotifiedOfMentionAsync(
        Guid commentId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        if (userIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        string marker = Notification.CommentPayloadMarker(commentId);
        List<Guid> notified = await Set
            .AsNoTracking()
            .Where(IsForAnyOf(userIds))
            .Where(notification => notification.Kind == NotificationKind.Mentioned
                && notification.PayloadJson.Contains(marker))
            .Select(notification => notification.UserId)
            .Distinct()
            .ToListAsync(ct);
        return notified.ToHashSet();
    }

    /// <summary>
    /// <c>UserId == a || UserId == b …</c>. Oracle's MySQL provider cannot map
    /// the elements of a plain <see cref="Guid"/> collection, so
    /// <c>Contains</c> over one throws there.
    /// </summary>
    private static Expression<Func<Notification, bool>> IsForAnyOf(IReadOnlyCollection<Guid> userIds)
    {
        ParameterExpression notification = Expression.Parameter(typeof(Notification), "notification");
        MemberExpression userId = Expression.Property(notification, nameof(Notification.UserId));
        Expression anyOf = userIds
            .Select(id => (Expression)Expression.Equal(userId, Expression.Constant(id)))
            .Aggregate(Expression.OrElse);
        return Expression.Lambda<Func<Notification, bool>>(anyOf, notification);
    }

    public async Task<int> CountUnreadAsync(Guid userId, CancellationToken ct = default) =>
        await Set.CountAsync(n => n.UserId == userId && !n.IsRead, ct);

    public async Task<int> MarkAllReadAsync(
        Guid userId, DateTimeOffset readAt, CancellationToken ct = default) =>
        await Set
            .Where(notification => notification.UserId == userId && !notification.IsRead)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(notification => notification.IsRead, true)
                .SetProperty(notification => notification.ReadAt, readAt)
                .SetProperty(notification => notification.UpdatedAt, readAt)
                .SetProperty(notification => notification.UpdatedBy, (Guid?)null)
                .SetProperty(notification => notification.RowVersion, notification => notification.RowVersion + 1),
                ct);
}
