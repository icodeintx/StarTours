using StarTours.Application;
using StarTours.Infrastructure;

namespace StarTours.Web;

// Offline ships use the same transactional combat rules as online ships.
public sealed class RaiderService(Func<string, SqliteGameStore> stores, TimeProvider clock,
    IGameNotifications notifications, ILogger<RaiderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var index = stores("local");
                foreach (var id in await index.ActivePilots(stoppingToken))
                {
                    using var pilot = stores(id);
                    var notice = await pilot.Update(game => FleetService.Raid(game, clock.GetUtcNow())
                        ? new CommitNotice(game.Universe.Id, id, game.Player.Sector, false,
                            game.ChangedContacts.Where(c => !c.StartsWith("npc:", StringComparison.Ordinal)).ToArray()) : null, stoppingToken);
                    if (notice is not null) await notifications.Committed(notice);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogError(error, "NPC encounter processing failed"); }
        }
    }
}
