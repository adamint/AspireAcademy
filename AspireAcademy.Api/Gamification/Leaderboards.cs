using AspireAcademy.Api.Data;

namespace AspireAcademy.Api.Gamification;

// Leaderboards are precomputed documents instead of live queries. A timer refreshes them while the API
// is awake, and a request for a stale board refreshes it on the spot, which covers scale-to-zero.
public sealed class LeaderboardService(IAcademyStore store, TimeProvider time, ILogger<LeaderboardService> logger)
{
    public const string Weekly = "weekly";
    public const string AllTime = "all-time";
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);
    const int Size = 50;

    public async Task<LeaderboardDoc> GetAsync(string period, CancellationToken ct = default)
    {
        var board = await store.GetLeaderboardAsync(period, ct);
        var now = time.GetUtcNow();
        var stale = board is null
            || now - board.ComputedAt > MaxAge
            || (period == Weekly && board.WeekStart != Progression.WeekStart(DateOnly.FromDateTime(now.UtcDateTime)));
        return stale ? await ComputeAsync(period, ct) : board!;
    }

    public async Task RefreshAllAsync(CancellationToken ct = default)
    {
        await ComputeAsync(Weekly, ct);
        await ComputeAsync(AllTime, ct);
    }

    public async Task<LeaderboardDoc> ComputeAsync(string period, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var week = Progression.WeekStart(DateOnly.FromDateTime(now.UtcDateTime));
        var weekly = period == Weekly;
        var users = await store.TopUsersAsync(weekly, week, Size, ct);
        var board = new LeaderboardDoc
        {
            Id = period,
            ComputedAt = now,
            WeekStart = weekly ? week : null,
            Entries = users
                .Select((u, i) => new LeaderboardEntry(i + 1, u.Login, u.AvatarUrl, weekly ? u.WeeklyXp : u.Xp, Progression.LevelFor(u.Xp)))
                .ToList(),
        };
        await store.SaveLeaderboardAsync(board, ct);
        logger.LogInformation("Computed {Period} leaderboard with {Count} entries", period, board.Entries.Count);
        return board;
    }
}

public sealed class LeaderboardRefresher(LeaderboardService leaderboards, ILogger<LeaderboardRefresher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(LeaderboardService.MaxAge / 2);
        do
        {
            try
            {
                await leaderboards.ComputeAsync(LeaderboardService.Weekly, stoppingToken);
                await leaderboards.ComputeAsync(LeaderboardService.AllTime, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Leaderboard refresh failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
