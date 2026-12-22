using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Domain.Common;
using Cardscape.Domain.Members;
using Cardscape.Domain.UserPreferences;
using Cardscape.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;



namespace Cardscape.Infrastructure.Repositories;

/// <summary>EF Core implementation of <see cref="IUserPreferencesRepository"/>.
/// The aggregate is keyed by <see cref="UserId"/>; the standard
/// <c>GetByIdAsync</c> from <see cref="RepositoryBase{TEntity, TId}"/>
/// works unchanged. The GDPR cleanup path uses
/// <see cref="DeleteByUserIdAsync"/> so the user-lifecycle
/// command handlers do not have to do a prior read.</summary>
public sealed class UserPreferencesRepository(CardscapeDbContext db)
    : RepositoryBase<UserPreferences, UserId>(db), IUserPreferencesRepository
{
    private const int MaxUpsertAttempts = 5;

    public async Task<Result<UserPreferences>> UpsertAsync(
        UserId userId,
        Func<Result<UserPreferences>> create,
        Func<UserPreferences, Result> change,
        CancellationToken ct = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            HashSet<object> trackedBefore = new(
                Db.ChangeTracker.Entries().Select(entry => entry.Entity), ReferenceEqualityComparer.Instance);

            UserPreferences? preferences = await GetByIdAsync(userId, ct);
            bool isNew = preferences is null;
            if (preferences is null)
            {
                Result<UserPreferences> created = create();
                if (created.IsFailure)
                {
                    return created;
                }

                preferences = created.Value;
            }

            Result changed = change(preferences);
            if (changed.IsFailure)
            {
                return Result.Failure<UserPreferences>(changed.Error);
            }

            if (isNew)
            {
                await AddAsync(preferences, ct);
            }

            try
            {
                await Db.SaveChangesAsync(ct);
                return Result.Success(preferences);
            }
            catch (DbUpdateException ex) when (attempt < MaxUpsertAttempts
                && (ex is DbUpdateConcurrencyException || DatabaseExceptionClassifier.IsUniqueConstraintViolation(ex)))
            {
                // Lost a race. Forget the stale row and what the failed save
                // queued with it (outbox events), then retry on the saved one.
                foreach (EntityEntry entry in Db.ChangeTracker.Entries().ToList())
                {
                    if (ReferenceEquals(entry.Entity, preferences) || !trackedBefore.Contains(entry.Entity))
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            }
        }
    }

    public async Task DeleteByUserIdAsync(Guid userId, CancellationToken ct = default)
    {
        UserPreferences? preferences = await Set
            .FirstOrDefaultAsync(prefs => prefs.Id == new UserId(userId), ct);
        if (preferences is not null)
        {
            Set.Remove(preferences);
        }
    }
}
