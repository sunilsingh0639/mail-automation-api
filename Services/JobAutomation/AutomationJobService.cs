using mail_automation.Data;
using mail_automation.Entities.JobAutomation;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace mail_automation.Services.JobAutomation;

public class AutomationJobService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<AutomationJobService> logger)
{
    // Tracks in-progress user IDs to prevent overlapping executions within the same process
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> _inProgress = new();

    /// <summary>
    /// Hangfire entry point — runs matching for all eligible users.
    /// Registered 5 times per day at IST: 09:00, 11:00, 13:00, 15:00, 17:00.
    /// Max 5 executions per user per day (one per scheduled slot).
    /// </summary>
    [DisableConcurrentExecution(timeoutInSeconds: 4 * 60 * 60)]
    public async Task RunScheduledMatchingAsync()
    {
        if (!configuration.GetValue("JobAutomation:Enabled", true))
            return;

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CareerMailerDbContext>();
        var matchingService = scope.ServiceProvider.GetRequiredService<IJobMatchingService>();
        var providerDiscovery = scope.ServiceProvider.GetRequiredService<IProviderJobDiscoveryService>();

        var ist = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        var todayIst = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ist).Date;

        // Load users with automation enabled, active, not deleted
        var eligibleSettings = await db.AutomationSettings
            .Where(x => x.IsEnabled && x.SetupCompleted)
            .Join(db.Users.Where(u => u.IsActive && !u.IsDeleted && u.Role == "User" && u.SmartJobAutomationEnabled),
                s => s.UserId, u => u.Id, (s, u) => s)
            .ToListAsync();

        logger.LogInformation("Scheduled automation run: {Count} eligible users.", eligibleSettings.Count);

        foreach (var setting in eligibleSettings)
        {
            var userId = setting.UserId;

            // Prevent overlapping execution for same user
            if (!_inProgress.TryAdd(userId, true))
            {
                logger.LogWarning("Skipping user {UserId} — execution already in progress.", userId);
                continue;
            }

            try
            {
                // Enforce max 5 executions per user per IST day
                var todayUtcStart = TimeZoneInfo.ConvertTimeToUtc(todayIst, ist);
                var todayUtcEnd = todayUtcStart.AddDays(1);
                var todayRuns = await db.AutomationLogs.CountAsync(x =>
                    x.UserId == userId &&
                    x.Event == "MatchRun" &&
                    x.CreatedDate >= todayUtcStart &&
                    x.CreatedDate < todayUtcEnd);

                if (todayRuns >= 5)
                {
                    logger.LogInformation("User {UserId} has reached 5 executions today. Skipping.", userId);
                    continue;
                }

                var discoveryResult = await providerDiscovery.DiscoverConnectedAsync(userId);
                if (!discoveryResult.Success)
                    logger.LogWarning("Scheduled provider discovery for user {UserId} completed with errors: {Error}",
                        userId, discoveryResult.ErrorMessage);

                var (matched, newDiscoveries) = await matchingService.RunMatchingAsync(userId, null);
                logger.LogInformation("User {UserId}: {Matched} matched, {New} new discoveries.", userId, matched, newDiscoveries);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Automation run failed for user {UserId}.", userId);
                try
                {
                    db.AutomationLogs.Add(new AutomationLog
                    {
                        UserId = userId,
                        Event = "Error",
                        Level = "Error",
                        Message = "Scheduled automation run failed.",
                        Details = ex.Message
                    });
                    await db.SaveChangesAsync();
                }
                catch { /* log failure must not cascade */ }
            }
            finally
            {
                _inProgress.TryRemove(userId, out _);
            }
        }
    }
}
