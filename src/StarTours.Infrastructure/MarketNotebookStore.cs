using System.Globalization;
using StarTours.Application;
using StarTours.Domain;
using Microsoft.Data.Sqlite;

namespace StarTours.Infrastructure;

public sealed partial class SqliteGameStore
{
    private void SaveMarketNotes(SqliteConnection connection, SqliteTransaction transaction, GameDocument game)
    {
        if (!game.Player.Landed || !game.Player.Discovered.Contains(game.Player.Sector)) return;
        foreach (var saved in game.Markets.Values)
        {
            var market = saved.At(clock.GetUtcNow());
            Execute(connection, transaction, """
                INSERT INTO market_notes VALUES($game,$pilot,$commodity,$sector,$side,$price,$stock,$capacity,$at)
                ON CONFLICT(game_id,player_id,commodity,sector) DO UPDATE SET
                  side=$side,unit_price=$price,stock=$stock,capacity=$capacity,recorded_at=$at
                """, ("$game", game.Universe.Id.ToString()), ("$commodity", market.Commodity), ("$sector", game.Player.Sector),
                ("$side", market.SellsToPlayer ? "buy" : "sell"), ("$price", market.PriceAt(market.Stock)),
                ("$stock", market.Stock), ("$capacity", market.Capacity), ("$at", clock.GetUtcNow().ToString("O")));
        }
    }

    public async Task<MarketNotePage> MarketNotes(Guid gameId, string commodity, int afterSector = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        _ = CommodityCatalog.Get(commodity);
        if (afterSector < 0 || limit is < 1 or > 100) throw new GameRuleException("invalid_page", "Choose a valid market notebook page.");
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open(); Initialize(connection);
            using var transaction = connection.BeginTransaction(deferred: true);
            if (LoadUniverse(connection, transaction).Id != gameId) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your navigation.");
            using var select = Command(connection, transaction, """
                SELECT n.sector,s.planet_name,n.side,n.unit_price,n.stock,n.capacity,n.recorded_at
                FROM market_notes n JOIN sectors s ON s.game_id=n.game_id AND s.number=n.sector
                JOIN discoveries d ON d.game_id=n.game_id AND d.player_id=n.player_id AND d.sector=n.sector
                WHERE n.game_id=$game AND n.player_id=$pilot AND n.commodity=$commodity AND n.sector>$after
                ORDER BY n.sector LIMIT $limit
                """, ("$game", gameId.ToString()), ("$commodity", commodity), ("$after", afterSector), ("$limit", limit + 1));
            var notes = new List<MarketNote>();
            using (var rows = select.ExecuteReader())
                while (rows.Read()) notes.Add(new(rows.GetInt32(0), rows.GetString(1), commodity, rows.GetString(2), rows.GetInt32(3),
                    rows.GetInt32(4), rows.GetInt32(5), DateTimeOffset.Parse(rows.GetString(6), CultureInfo.InvariantCulture)));
            var page = notes.Take(limit).ToArray();
            transaction.Commit();
            return new(gameId, commodity, page, notes.Count > limit ? page[^1].Sector : null);
        }
        finally { gate.Release(); }
    }
}
