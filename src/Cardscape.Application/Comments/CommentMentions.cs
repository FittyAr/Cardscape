using System.Text.RegularExpressions;
using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Common;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Members;
using Cardscape.Domain.Notifications;

namespace Cardscape.Application.Comments;

/// <summary>
/// Mentions inside comment Markdown. The web client inserts them as
/// <c>@[Display Name](user:GUID)</c>; the id is authoritative, the name is
/// only what the author saw when they picked the person.
/// </summary>
public static partial class CommentMentions
{
    /// <summary>More than this many people in one comment is spam, not a conversation.</summary>
    public const int MaxNotifiedPerComment = 20;

    /// <summary>The distinct user ids mentioned in <paramref name="body"/>, in order of appearance.</summary>
    public static IReadOnlyList<Guid> Parse(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return [];
        }

        List<Guid> ids = [];
        foreach (Match match in Pattern().Matches(body))
        {
            if (Guid.TryParse(match.Groups["id"].Value, out Guid id) && !ids.Contains(id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    /// <summary>
    /// Sends a <see cref="NotificationKind.Mentioned"/> notification to each
    /// mentioned person who is an active user and can read the card. The
    /// author is never notified about their own comment. Does not save.
    /// </summary>
    public static async Task NotifyAsync(
        IEnumerable<Guid> mentioned,
        Guid commentId,
        Card card,
        Guid boardId,
        Guid authorId,
        string? authorName,
        IBoardListRepository lists,
        IBoardRepository boards,
        IUserRepository users,
        INotificationRepository notifications,
        IClock clock,
        CancellationToken ct)
    {
        foreach (Guid userId in mentioned.Where(id => id != authorId).Take(MaxNotifiedPerComment))
        {
            User? user = await users.GetByIdAsync(new UserId(userId), ct);
            if (user is null || !user.IsActive)
            {
                continue;
            }

            var access = await MembershipGuards.EnsureCanReadCardAsync(card, lists, boards, userId, ct);
            if (access.IsFailure)
            {
                continue;
            }

            await notifications.AddAsync(
                Notification.AboutCard(
                    userId,
                    NotificationKind.Mentioned,
                    card.Id.Value,
                    card.Title.Value,
                    boardId,
                    authorId,
                    authorName,
                    clock.UtcNow,
                    commentId),
                ct);
        }
    }

    [GeneratedRegex(@"@\[[^\]\r\n]{1,120}\]\(user:(?<id>[0-9a-fA-F-]{36})\)")]
    private static partial Regex Pattern();
}
