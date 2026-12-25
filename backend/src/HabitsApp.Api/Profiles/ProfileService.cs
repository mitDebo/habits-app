using HabitsApp.Api.Data;
using HabitsApp.Api.Outcomes;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HabitsApp.Api.Profiles;

// The rules for a user's profile: creating it on first visit, and changing its settings.
public sealed class ProfileService(HabitsDbContext db, TimeProvider clock)
{
    // The profile as of right now: its settings plus "today" in its time zone.
    public sealed record ProfileSnapshot(
        string TimeZone,
        string WeekStart,
        string DateFormat,
        string ShortDateFormat,
        DateOnly Today
    );

    // Any subset of the settings; a null field is left as it is.
    public sealed record SettingsChange(
        string? TimeZone,
        string? WeekStart,
        string? DateFormat,
        string? ShortDateFormat
    );

    private const string TimeZoneMessage = "Must be an IANA time zone name, such as America/New_York.";

    // First visit: create the profile if it's missing (with the browser's time zone and the defaults),
    // then return it. Returns the existing profile unchanged if there is one.
    public async Task<Outcome<ProfileSnapshot>> EnsureAsync(Guid userId, string? timeZone, CancellationToken ct)
    {
        if (!ProfileRules.IsValidTimeZone(timeZone))
            return Outcome<ProfileSnapshot>.Invalid(new Dictionary<string, string[]> { ["timeZone"] = [TimeZoneMessage] });

        var profile = await db.Profiles.FindAsync([userId], ct);
        if (profile is null)
        {
            var now = clock.GetUtcNow();
            profile = new Profile
            {
                UserId = userId,
                TimeZone = timeZone!,
                WeekStart = ProfileRules.WeekStarts[0],
                DateFormat = ProfileRules.DateFormats[0],
                ShortDateFormat = ProfileRules.ShortDateFormats[0],
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Profiles.Add(profile);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Two first visits raced (e.g. two tabs) and the other one won: use its row.
                db.ChangeTracker.Clear();
                profile = await db.Profiles.SingleAsync(p => p.UserId == userId, ct);
            }
        }

        return Snapshot(profile);
    }

    // Change only the settings sent. Any invalid field rejects the whole change.
    public async Task<Outcome<ProfileSnapshot>> UpdateAsync(Guid userId, SettingsChange change, CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([userId], ct);
        if (profile is null)
            return Outcome<ProfileSnapshot>.NotFound();

        var errors = new Dictionary<string, string[]>();
        if (change.TimeZone is not null && !ProfileRules.IsValidTimeZone(change.TimeZone))
            errors["timeZone"] = [TimeZoneMessage];
        if (change.WeekStart is not null && !ProfileRules.WeekStarts.Contains(change.WeekStart))
            errors["weekStart"] = [$"Must be one of: {string.Join(", ", ProfileRules.WeekStarts)}."];
        if (change.DateFormat is not null && !ProfileRules.DateFormats.Contains(change.DateFormat))
            errors["dateFormat"] = [$"Must be one of: {string.Join(", ", ProfileRules.DateFormats)}."];
        if (change.ShortDateFormat is not null && !ProfileRules.ShortDateFormats.Contains(change.ShortDateFormat))
            errors["shortDateFormat"] = [$"Must be one of: {string.Join(", ", ProfileRules.ShortDateFormats)}."];
        if (errors.Count > 0)
            return Outcome<ProfileSnapshot>.Invalid(errors);

        profile.TimeZone = change.TimeZone ?? profile.TimeZone;
        profile.WeekStart = change.WeekStart ?? profile.WeekStart;
        profile.DateFormat = change.DateFormat ?? profile.DateFormat;
        profile.ShortDateFormat = change.ShortDateFormat ?? profile.ShortDateFormat;
        profile.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);

        return Snapshot(profile);
    }

    private ProfileSnapshot Snapshot(Profile profile) =>
        new(profile.TimeZone, profile.WeekStart, profile.DateFormat, profile.ShortDateFormat,
            ProfileRules.Today(clock.GetUtcNow(), profile.TimeZone));
}
