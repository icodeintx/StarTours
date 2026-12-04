using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;

namespace StarTours.Infrastructure;

/// <summary>Navigation milestone: per-account progression against shared universe and market data.</summary>
public sealed partial class SqliteGameStore(string filePath, int sectorCount, int seed, TimeProvider clock, string playerId = "local", UniverseCache? universeCache = null) : IGameStore, IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private Universe? cachedUniverse;

    private SqliteConnection Open()
    {
        SqliteRuntime.Initialize();
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        { DataSource = filePath, ForeignKeys = true, DefaultTimeout = 10, Pooling = false }.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA busy_timeout=10000;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private void Initialize(SqliteConnection connection)
    {
        var migrating = true;
        // Snapshot existing saves before schema changes, including committed WAL contents.
        using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='schema_versions'";
            if (Convert.ToInt32(exists.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                using var current = connection.CreateCommand();
                current.CommandText = "SELECT COALESCE(MAX(version),0) FROM schema_versions";
                var existingVersion = Convert.ToInt32(current.ExecuteScalar(), CultureInfo.InvariantCulture);
                migrating = existingVersion < 11;
                if (existingVersion is > 0 and < 11)
                    CreateSnapshot(connection, $"schema-{existingVersion}-before-11");
            }
        }
        // SQLite requires foreign keys disabled outside a transaction when rebuilding a referenced table.
        // All keys are verified before commit and enforcement is restored before accepting game operations.
        if (migrating) { using var pragma = connection.CreateCommand(); pragma.CommandText = "PRAGMA foreign_keys=OFF"; pragma.ExecuteNonQuery(); }
        using var transaction = connection.BeginTransaction(deferred: false);
        using var tableCheck = Command(connection, transaction, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='schema_versions'");
        var version = 0;
        if (Convert.ToInt32(tableCheck.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
        {
            using var current = Command(connection, transaction, "SELECT COALESCE(MAX(version),0) FROM schema_versions");
            version = Convert.ToInt32(current.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        if (version > 11) throw new InvalidDataException("This save was created by a newer game version.");
        string[] migrations = ["001_Navigation.sql", "002_PlanetLanding.sql", "003_PlanetTrading.sql", "004_Shipyard.sql", "005_Progression.sql", "006_Accounts.sql", "007_PlanetProducts.sql", "008_TenCommodityEconomy.sql", "009_DealerBargaining.sql", "010_PilotSettings.sql", "011_Fleet.sql"];
        for (var index = version; index < migrations.Length; index++)
        {
            using var resource = typeof(SqliteGameStore).Assembly.GetManifestResourceStream($"StarTours.Infrastructure.Migrations.{migrations[index]}")
                ?? throw new InvalidOperationException("A database migration is missing.");
            using var reader = new StreamReader(resource);
            Execute(connection, transaction, reader.ReadToEnd());
        }
        using var check = Command(connection, transaction, "SELECT COUNT(*) FROM active_game");
        if (Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            var game = GameDocument.Create(sectorCount, seed, clock.GetUtcNow());
            InsertUniverse(connection, transaction, game.Universe);
            SavePlayer(connection, transaction, game);
            Execute(connection, transaction, "INSERT INTO active_game VALUES(1, $id)", ("$id", game.Universe.Id.ToString()));
        }
        var universe = LoadUniverse(connection, transaction);
        using var pilotCheck = Command(connection, transaction, "SELECT COUNT(*) FROM player_state WHERE game_id=$id AND player_id=$pilot", ("$id", universe.Id.ToString()));
        if (Convert.ToInt32(pilotCheck.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
        {
            var starter = new Player { EnergyAt = clock.GetUtcNow(), Vessel = new() { ProtectionUntil = clock.GetUtcNow().AddHours(2) } };
            starter.AddEvent(clock.GetUtcNow(), "Navigation online. Welcome to Sol Anchorage, Captain.");
            SavePlayer(connection, transaction, new GameDocument { Universe = universe, Player = starter, PlayerId = playerId });
        }
        EnsureVessels(connection, transaction);
        if (migrating)
        {
            using var keys = Command(connection, transaction, "PRAGMA foreign_key_check");
            using var rows = keys.ExecuteReader();
            if (rows.Read()) throw new InvalidDataException("Save migration failed foreign key verification; the transaction was rolled back.");
        }
        transaction.Commit();
        if (migrating) { using var pragma = connection.CreateCommand(); pragma.CommandText = "PRAGMA foreign_keys=ON"; pragma.ExecuteNonQuery(); }
    }

    public async Task<T> Read<T>(Func<GameDocument, T> read, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = Open();
            Initialize(connection);
            using var transaction = connection.BeginTransaction(deferred: true);
            var result = read(Load(connection, transaction));
            transaction.Commit();
            return result;
        }
        finally { gate.Release(); }
    }

    public async Task<T> Update<T>(Func<GameDocument, T> update, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = Open();
            Initialize(connection);
            // Acquire SQLite's write reservation before reading or validating a mutation.
            using var transaction = connection.BeginTransaction(deferred: false);
            var document = Load(connection, transaction);
            var previousSector = document.Player.Sector;
            var previousReceipts = document.CommandReceipts.Keys.ToHashSet();
            var previousTrades = document.Trades.Select(x => x.RequestId).ToHashSet();
            var result = update(document);
            // Combat retreat, escape-pod recovery, and navigation can all change location.
            // Never persist the previous planet's markets under the arrival sector.
            if (document.Player.Sector != previousSector) document.Markets.Clear();
            SavePlayer(connection, transaction, document);
            SaveContacts(connection, transaction, document);
            Execute(connection, transaction, """
                INSERT INTO pilot_settings VALUES($pilot,$center)
                ON CONFLICT(player_id) DO UPDATE SET center_map_on_arrival=$center
                """, ("$center", document.Player.CenterMapOnArrival ? 1 : 0));
            SaveMarkets(connection, transaction, document);
            SaveMarketNotes(connection, transaction, document);
            foreach (var trade in document.Trades.Where(x => !previousTrades.Contains(x.RequestId)))
                Execute(connection, transaction, """
                    INSERT INTO trade_ledger(game_id,player_id,request_id,sector,commodity,side,quantity,total,credits_after,happened_at)
                    VALUES($game,$pilot,$request,$sector,$commodity,$side,$quantity,$total,$credits,$at)
                    """, ("$game", document.Universe.Id.ToString()), ("$request", trade.RequestId.ToString()), ("$sector", trade.Sector),
                    ("$commodity", trade.Commodity), ("$side", trade.Side), ("$quantity", trade.Quantity), ("$total", trade.Total),
                    ("$credits", trade.CreditsAfter), ("$at", trade.At.ToString("O")));
            foreach (var receipt in document.CommandReceipts.Where(x => !previousReceipts.Contains(x.Key)))
                Execute(connection, transaction, "INSERT INTO command_receipts(game_id,player_id,request_id,destination,action,fingerprint) VALUES($game,$pilot,$request,$destination,$action,$fingerprint)",
                    ("$game", document.Universe.Id.ToString()), ("$request", receipt.Key.ToString()), ("$destination", receipt.Value.Destination),
                    ("$action", receipt.Value.Action), ("$fingerprint", receipt.Value.Fingerprint));
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return result;
        }
        finally { gate.Release(); }
    }

    public async Task<GameView> Reset(ResetRequest request, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (request.Confirmation != "RESET") throw new GameRuleException("confirmation_required", "Type RESET to confirm a fresh start.");
        if (request.SectorCount is not (250 or 1000 or 10000)) throw new GameRuleException("invalid_size", "Choose 250, 1,000, or 10,000 sectors.");
        await gate.WaitAsync(cancellationToken);
        try
        {
            using var connection = Open();
            Initialize(connection);
            GameDocument old;
            using (var read = connection.BeginTransaction(deferred: true))
            { old = Load(connection, read); read.Commit(); }
            if (old.Universe.Id != request.GameId) throw new GameRuleException("game_changed", "This universe has already changed.");

            GameDocument replacement;
            do { replacement = GameDocument.Create(request.SectorCount, RandomNumberGenerator.GetInt32(int.MaxValue), now); }
            while (replacement.Universe.Seed == old.Universe.Seed ||
                replacement.Universe.Sectors.Length == old.Universe.Sectors.Length &&
                replacement.Universe.Sectors.Zip(old.Universe.Sectors).All(pair => pair.First.Neighbors.SequenceEqual(pair.Second.Neighbors)));

            // SQLite's backup API includes committed WAL data; copying only the .db file is unsafe.
            CreateSnapshot(connection, old.Universe.Id.ToString("N"));

            using var transaction = connection.BeginTransaction(deferred: false);
            using var active = Command(connection, transaction, "SELECT game_id FROM active_game WHERE singleton=1");
            if (active.ExecuteScalar()?.ToString() != request.GameId.ToString())
                throw new GameRuleException("game_changed", "This universe has already changed.");
            var standings = new StandingsView(old.Universe.Id, true, now, RankPilots(connection, transaction, old.Universe.Id));
            replacement.Player.CenterMapOnArrival = old.Player.CenterMapOnArrival;
            Execute(connection, transaction, "INSERT INTO final_standings VALUES($id,$snapshot)",
                ("$id", old.Universe.Id.ToString()), ("$snapshot", System.Text.Json.JsonSerializer.Serialize(standings)));
            InsertUniverse(connection, transaction, replacement.Universe);
            SavePlayer(connection, transaction, replacement);
            Execute(connection, transaction, "UPDATE active_game SET game_id=$id WHERE singleton=1", ("$id", replacement.Universe.Id.ToString()));
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            cachedUniverse = replacement.Universe;
            if (universeCache is not null) universeCache.Snapshot = replacement.Universe;
            return NavigationService.View(replacement, now);
        }
        finally { gate.Release(); }
    }

    private void CreateSnapshot(SqliteConnection connection, string tag)
    {
        var backupPath = Path.Combine(Path.GetDirectoryName(filePath)!, "backups", $"{tag}-{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backupPath, Pooling = false }.ToString());
        backup.Open();
        connection.BackupDatabase(backup);
        using var check = backup.CreateCommand();
        check.CommandText = "PRAGMA integrity_check";
        if (check.ExecuteScalar()?.ToString() != "ok") throw new IOException("Database snapshot verification failed.");
    }

    private Universe LoadUniverse(SqliteConnection connection, SqliteTransaction transaction)
    {
        using var active = Command(connection, transaction, "SELECT game_id FROM active_game WHERE singleton=1");
        var id = Guid.Parse((string)(active.ExecuteScalar() ?? throw new InvalidDataException("No active game.")));
        if (cachedUniverse?.Id != id && universeCache?.Snapshot is { } shared && shared.Id == id) cachedUniverse = shared;
        if (cachedUniverse?.Id != id)
        {
            using var game = Command(connection, transaction, "SELECT seed,generation_version,started_at FROM games WHERE id=$id", ("$id", id.ToString()));
            using var row = game.ExecuteReader();
            if (!row.Read()) throw new InvalidDataException("The active game is missing.");
            var universeSeed = row.GetInt32(0);
            var version = row.GetInt32(1);
            var start = DateTimeOffset.Parse(row.GetString(2), CultureInfo.InvariantCulture);
            row.Close();
            var neighbors = new Dictionary<int, List<int>>();
            using (var edges = Command(connection, transaction, "SELECT source,destination FROM connections WHERE game_id=$id ORDER BY source,destination", ("$id", id.ToString())))
            using (var links = edges.ExecuteReader())
                while (links.Read())
                {
                    var source = links.GetInt32(0);
                    if (!neighbors.TryGetValue(source, out var list)) neighbors[source] = list = [];
                    list.Add(links.GetInt32(1));
                }
            var sectors = new List<Sector>();
            var products = new Dictionary<int, List<PlanetProduct>>();
            using (var select = Command(connection, transaction, "SELECT sector,commodity,sells_to_player,rate FROM planet_products WHERE game_id=$id ORDER BY sector,commodity", ("$id", id.ToString())))
            using (var rows = select.ExecuteReader())
                while (rows.Read())
                {
                    var sectorNumber = rows.GetInt32(0);
                    if (!products.TryGetValue(sectorNumber, out var entries)) products[sectorNumber] = entries = [];
                    entries.Add(new(rows.GetString(1), rows.GetInt32(2) == 1, rows.GetInt32(3)));
                }
            using (var select = Command(connection, transaction, "SELECT number,name,planet_name,x,y FROM sectors WHERE game_id=$id ORDER BY number", ("$id", id.ToString())))
            using (var items = select.ExecuteReader())
                while (items.Read())
                {
                    var number = items.GetInt32(0);
                    Planet? planet = null;
                    if (!items.IsDBNull(2))
                    {
                        if (!products.TryGetValue(number, out var entries) || entries.Count == 0)
                            throw new InvalidDataException("A planet has no configured products.");
                        planet = new(items.GetString(2), entries.ToArray());
                    }
                    sectors.Add(new(number, items.GetString(1), neighbors[number].ToArray(), planet, items.GetDouble(3), items.GetDouble(4)));
                }
            cachedUniverse = new Universe(id, universeSeed, version, start, sectors.ToArray());
            if (universeCache is not null) universeCache.Snapshot = cachedUniverse;
        }

        return cachedUniverse;
    }

    private GameDocument Load(SqliteConnection connection, SqliteTransaction transaction, bool contacts = true)
    {
        var universe = LoadUniverse(connection, transaction);
        var id = universe.Id;
        using var selectPlayer = Command(connection, transaction, "SELECT sector,credits,capacity,energy,energy_at,landed,hull_id,tutorial_flags,tutorial_dismissed,ship_name,ship_name_assigned FROM player_state WHERE game_id=$id AND player_id=$pilot", ("$id", id.ToString()));
        using var playerRow = selectPlayer.ExecuteReader();
        if (!playerRow.Read()) throw new InvalidDataException("Player state is missing. Reopen the pilot store after a reset.");
        var player = new Player { Sector = playerRow.GetInt32(0), Credits = playerRow.GetInt64(1), Capacity = playerRow.GetInt32(2),
            Energy = playerRow.GetInt32(3), EnergyAt = DateTimeOffset.Parse(playerRow.GetString(4), CultureInfo.InvariantCulture), Landed = playerRow.GetInt32(5) == 1, HullId = playerRow.GetString(6), TutorialFlags = playerRow.GetInt32(7), TutorialDismissed = playerRow.GetInt32(8) == 1, ShipName = playerRow.GetString(9), ShipNameAssigned = playerRow.GetInt32(10) == 1, Discovered = [] };
        playerRow.Close();
        using (var settings = Command(connection, transaction, "SELECT center_map_on_arrival FROM pilot_settings WHERE player_id=$pilot"))
        using (var row = settings.ExecuteReader())
            if (row.Read()) player.CenterMapOnArrival = row.GetInt32(0) == 1;
        using (var select = Command(connection, transaction, "SELECT sector FROM discoveries WHERE game_id=$id AND player_id=$pilot", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read()) player.Discovered.Add(rows.GetInt32(0));
        using (var select = Command(connection, transaction, "SELECT happened_at,message FROM player_events WHERE game_id=$id AND player_id=$pilot ORDER BY sequence", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read()) player.Events.Add(new PlayerEvent(DateTimeOffset.Parse(rows.GetString(0), CultureInfo.InvariantCulture), rows.GetString(1)));
        var document = new GameDocument { Universe = universe, Player = player, PlayerId = playerId };
        using (var select = Command(connection, transaction, "SELECT sector,commodity,state FROM dealer_bargaining WHERE game_id=$id AND player_id=$pilot", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read())
            document.Bargaining.Add((rows.GetInt32(0), rows.GetString(1)), JsonSerializer.Deserialize<DealerBargaining>(rows.GetString(2))
                ?? throw new InvalidDataException("Dealer bargaining state is missing."));
        using (var select = Command(connection, transaction, "SELECT request_id,destination,action,fingerprint FROM command_receipts WHERE game_id=$id AND player_id=$pilot", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read()) document.CommandReceipts.Add(Guid.Parse(rows.GetString(0)), new CommandReceipt(rows.GetInt32(1), rows.GetString(2), rows.GetString(3)));
        using (var select = Command(connection, transaction, "SELECT commodity,quantity FROM cargo WHERE game_id=$id AND player_id=$pilot", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read()) player.Cargo.Add(rows.GetString(0), rows.GetInt32(1));
        if (universe.GetSector(player.Sector).Planet is { } planet)
        {
            var managed = universe.GenerationVersion >= 5;
            document.Markets = MarketRules.Create(planet, managed ? universe.StartedAt : clock.GetUtcNow(), managed,
                unchecked(universe.Seed ^ player.Sector), player.Sector == 1 || player.Sector == universe.GetSector(1).Neighbors.Min());
            using var select = Command(connection, transaction, "SELECT commodity,sells_to_player,stock,capacity,base_price,revision,updated_at FROM markets WHERE game_id=$id AND sector=$sector",
                ("$id", id.ToString()), ("$sector", player.Sector));
            using var rows = select.ExecuteReader();
            while (rows.Read())
            {
                var commodity = rows.GetString(0);
                if (!document.Markets.TryGetValue(commodity, out var configured) || configured.SellsToPlayer != (rows.GetInt32(1) == 1))
                    throw new InvalidDataException("A saved market does not match its planet's configured products.");
                document.Markets[commodity] = new Market(commodity, rows.GetInt32(1) == 1,
                    rows.GetInt32(2), rows.GetInt32(3), rows.GetInt32(4), rows.GetInt64(5), DateTimeOffset.Parse(rows.GetString(6), CultureInfo.InvariantCulture), configured.Rate, managed);
            }
            document.Markets = PlanetEconomy.Advance(document.Markets, clock.GetUtcNow());
        }
        using (var select = Command(connection, transaction, "SELECT request_id,sector,commodity,side,quantity,total,credits_after,happened_at FROM trade_ledger WHERE game_id=$id AND player_id=$pilot ORDER BY sequence DESC LIMIT 20", ("$id", id.ToString())))
        using (var rows = select.ExecuteReader()) while (rows.Read()) document.Trades.Add(new TradeRecord(Guid.Parse(rows.GetString(0)), rows.GetInt32(1),
            rows.GetString(2), rows.GetString(3), rows.GetInt32(4), rows.GetInt64(5), rows.GetInt64(6), DateTimeOffset.Parse(rows.GetString(7), CultureInfo.InvariantCulture)));
        LoadFleet(connection, transaction, document, contacts);
        return document;
    }

    private void InsertUniverse(SqliteConnection connection, SqliteTransaction transaction, Universe universe)
    {
        var id = universe.Id.ToString();
        Execute(connection, transaction, "INSERT INTO games VALUES($id,$seed,$version,$at,$count)", ("$id", id), ("$seed", universe.Seed),
            ("$version", universe.GenerationVersion), ("$at", universe.StartedAt.ToString("O")), ("$count", universe.Sectors.Length));
        using var sector = Command(connection, transaction, "INSERT INTO sectors(game_id,number,name,x,y,planet_name) VALUES($game,$number,$name,$x,$y,$planet)",
            ("$game", id), ("$number", 0), ("$name", ""), ("$x", 0.0), ("$y", 0.0), ("$planet", DBNull.Value));
        sector.Prepare();
        foreach (var item in universe.Sectors)
        {
            sector.Parameters["$number"].Value = item.Number;
            sector.Parameters["$name"].Value = item.Name;
            sector.Parameters["$planet"].Value = (object?)item.Planet?.Name ?? DBNull.Value;
            sector.Parameters["$x"].Value = item.X;
            sector.Parameters["$y"].Value = item.Y;
            sector.ExecuteNonQuery();
            if (item.Planet is { } planet)
            {
                foreach (var product in planet.Products)
                    Execute(connection, transaction, "INSERT INTO planet_products VALUES($game,$sector,$commodity,$sells,$rate)",
                        ("$game", id), ("$sector", item.Number), ("$commodity", product.Commodity), ("$sells", product.SellsToPlayer ? 1 : 0), ("$rate", product.Rate));
                if (universe.GenerationVersion >= 5)
                    SaveMarkets(connection, transaction, new GameDocument { Universe = universe, Player = new Player { Sector = item.Number },
                        Markets = MarketRules.Create(planet, universe.StartedAt, true, unchecked(universe.Seed ^ item.Number),
                            item.Number == 1 || item.Number == universe.GetSector(1).Neighbors.Min()) });
            }
        }
        using var edge = Command(connection, transaction, "INSERT INTO connections VALUES($game,$source,$destination)", ("$game", id), ("$source", 0), ("$destination", 0));
        edge.Prepare();
        foreach (var item in universe.Sectors)
            foreach (var neighbor in item.Neighbors)
            {
                edge.Parameters["$source"].Value = item.Number;
                edge.Parameters["$destination"].Value = neighbor;
                edge.ExecuteNonQuery();
            }
    }

    private void SavePlayer(SqliteConnection connection, SqliteTransaction transaction, GameDocument game)
    {
        var id = game.Universe.Id.ToString();
        var player = game.Player;
        Execute(connection, transaction, """
            INSERT INTO player_state(game_id,player_id,sector,credits,capacity,energy,energy_at,landed,hull_id,tutorial_flags,tutorial_dismissed,ship_name,ship_name_assigned) VALUES($id,$pilot,$sector,$credits,$capacity,$energy,$at,$landed,$hull,$flags,$dismissed,$shipName,$named)
            ON CONFLICT(game_id,player_id) DO UPDATE SET sector=$sector,credits=$credits,capacity=$capacity,energy=$energy,energy_at=$at,landed=$landed,hull_id=$hull,tutorial_flags=$flags,tutorial_dismissed=$dismissed,ship_name=$shipName,ship_name_assigned=$named
            """, ("$id", id), ("$sector", player.Sector), ("$credits", player.Credits), ("$capacity", player.Capacity), ("$energy", player.Energy), ("$at", player.EnergyAt.ToString("O")), ("$landed", player.Landed ? 1 : 0), ("$hull", player.HullId), ("$flags", player.TutorialFlags), ("$dismissed", player.TutorialDismissed ? 1 : 0), ("$shipName", player.ShipName), ("$named", player.ShipNameAssigned ? 1 : 0));
        SaveVessel(connection, transaction, game);
        using var discovery = Command(connection, transaction, "INSERT OR IGNORE INTO discoveries VALUES($id,$pilot,$sector)", ("$id", id), ("$sector", 0));
        discovery.Prepare();
        foreach (var number in player.Discovered) { discovery.Parameters["$sector"].Value = number; discovery.ExecuteNonQuery(); }
        Execute(connection, transaction, "DELETE FROM player_events WHERE game_id=$id AND player_id=$pilot", ("$id", id));
        for (var i = 0; i < player.Events.Count; i++)
            Execute(connection, transaction, "INSERT INTO player_events VALUES($id,$pilot,$seq,$at,$message)",
                ("$id", id), ("$seq", i), ("$at", player.Events[i].At.ToString("O")), ("$message", player.Events[i].Message));
        foreach (var item in player.PendingEvents)
            Execute(connection, transaction, """
                INSERT INTO event_history(game_id,player_id,sequence,happened_at,message)
                SELECT $id,$pilot,COALESCE(MAX(sequence),0)+1,$at,$message FROM event_history WHERE game_id=$id AND player_id=$pilot
                """, ("$id", id), ("$at", item.At.ToString("O")), ("$message", item.Message));
        Execute(connection, transaction, "DELETE FROM cargo WHERE game_id=$id AND player_id=$pilot", ("$id", id));
        foreach (var item in player.Cargo)
            Execute(connection, transaction, "INSERT INTO cargo VALUES($id,$pilot,$commodity,$quantity)", ("$id", id), ("$commodity", item.Key), ("$quantity", item.Value));
        foreach (var dealer in game.Bargaining.Values)
            Execute(connection, transaction, """
                INSERT INTO dealer_bargaining VALUES($id,$pilot,$sector,$commodity,$state)
                ON CONFLICT(game_id,player_id,sector,commodity) DO UPDATE SET state=$state
                """, ("$id", id), ("$sector", dealer.Sector), ("$commodity", dealer.Commodity), ("$state", JsonSerializer.Serialize(dealer)));
    }

    private void SaveMarkets(SqliteConnection connection, SqliteTransaction transaction, GameDocument game)
    {
        foreach (var market in game.Markets.Values)
            Execute(connection, transaction, """
                INSERT INTO markets VALUES($game,$sector,$commodity,$sells,$stock,$capacity,$price,$revision,$at)
                ON CONFLICT(game_id,sector,commodity) DO UPDATE SET
                    stock=$stock,revision=$revision,updated_at=$at
                """, ("$game", game.Universe.Id.ToString()), ("$sector", game.Player.Sector), ("$commodity", market.Commodity),
                ("$sells", market.SellsToPlayer ? 1 : 0), ("$stock", market.Stock), ("$capacity", market.Capacity),
                ("$price", market.BasePrice), ("$revision", market.Revision), ("$at", market.UpdatedAt.ToString("O")));
    }

    private SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        if (sql.Contains("$pilot", StringComparison.Ordinal) && !command.Parameters.Contains("$pilot")) command.Parameters.AddWithValue("$pilot", playerId);
        return command;
    }

    private void Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    { using var command = Command(connection, transaction, sql, parameters); command.ExecuteNonQuery(); }
    public void Dispose() => gate.Dispose();
}
