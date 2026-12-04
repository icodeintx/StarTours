using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "StarTours.Tests", Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(250, 1992)]
    [InlineData(1_000, -24)]
    [InlineData(10_000, 0)]
    public void Generated_graph_is_connected_bounded_reproducible_and_bidirectional(int count, int seed)
    {
        var first = UniverseGenerator.Generate(count, seed, Now);
        var again = UniverseGenerator.Generate(count, seed, Now);
        var visited = new HashSet<int>();
        var pending = new Queue<int>([1]);
        while (pending.TryDequeue(out var number))
        {
            if (!visited.Add(number)) continue;
            var sector = first.GetSector(number);
            Assert.InRange(sector.Neighbors.Length, 1, 4);
            Assert.DoesNotContain(number, sector.Neighbors);
            Assert.Equal(sector.Neighbors, again.GetSector(number).Neighbors);
            foreach (var neighbor in sector.Neighbors)
            {
                Assert.Contains(number, first.GetSector(neighbor).Neighbors);
                pending.Enqueue(neighbor);
            }
        }
        Assert.Equal(count, visited.Count);
        Assert.Contains(first.GetSector(1).Neighbors, n => first.GetSector(n).Planet?.Products.Any(p => p.Commodity == "ore" && p.SellsToPlayer) == true);
    }

    [Fact]
    public void Different_seeds_change_connections()
    {
        var a = UniverseGenerator.Generate(250, 12, Now);
        var b = UniverseGenerator.Generate(250, 72, Now);
        Assert.Contains(a.Sectors.Zip(b.Sectors), pair => !pair.First.Neighbors.SequenceEqual(pair.Second.Neighbors));
    }

    [Fact]
    public void Jump_enforces_adjacency_and_preserves_energy_on_rejection()
    {
        var game = GameDocument.Create(250, 1992, Now);
        var disconnected = game.Universe.Sectors.First(x => x.Number != 1 && !game.Universe.GetSector(1).Neighbors.Contains(x.Number));
        var error = Assert.Throws<GameRuleException>(() => game.Player.Jump(game.Universe, disconnected.Number, Now));
        Assert.Equal("not_connected", error.Code);
        Assert.Equal(1, game.Player.Sector);
        Assert.Equal(100, game.Player.Energy);
        var next = game.Universe.GetSector(1).Neighbors[0];
        game.Player.Jump(game.Universe, next, Now);
        Assert.Equal(next, game.Player.Sector);
        Assert.Equal(99, game.Player.Energy);
        Assert.Contains(next, game.Player.Discovered);
    }

    [Fact]
    public void Energy_recovery_preserves_partial_intervals_and_does_not_bank_at_cap()
    {
        var player = new Player { Energy = 98, EnergyAt = Now };
        player.RecoverEnergy(Now.AddMinutes(7));
        Assert.Equal(99, player.Energy);
        Assert.Equal(Now.AddMinutes(5), player.EnergyAt);
        player.RecoverEnergy(Now.AddMinutes(11));
        Assert.Equal(100, player.Energy);
        Assert.Equal(Now.AddMinutes(11), player.EnergyAt);
        player.RecoverEnergy(Now.AddDays(1));
        player.Energy--;
        player.RecoverEnergy(Now.AddDays(1).AddSeconds(1));
        Assert.Equal(99, player.Energy);
    }

    [Fact]
    public void Map_is_bounded_and_unknown_sector_details_are_hidden()
    {
        var game = GameDocument.Create(10_000, 1992, Now);
        var view = NavigationService.View(game, Now);
        Assert.All(view.Map.Sectors.Where(x => !x.Visited), sector => { Assert.Null(sector.Name); Assert.Null(sector.Planet); });
        Assert.All(view.Map.Connections, edge => Assert.True(edge.From == 1 || edge.To == 1));
        game.Player.Discovered = game.Universe.Sectors.Select(x => x.Number).ToHashSet();
        view = NavigationService.View(game, Now);
        Assert.InRange(view.Map.Sectors.Length, 1, 80);
        Assert.True(view.Map.Truncated);
        Assert.All(game.Universe.GetSector(1).Neighbors, neighbor => Assert.Contains(view.Map.Sectors, x => x.Number == neighbor));
    }

    [Fact]
    public async Task Concurrent_retries_charge_one_jump_and_reopen_preserves_state()
    {
        using var store = Store();
        var service = new NavigationService(store, new FixedClock(Now));
        var state = await service.State(default);
        var request = new JumpRequest(state.GameId, Guid.NewGuid(), state.Sector.Neighbors[0]);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => service.Jump(request, default)));
        using var reopened = Store();
        var loaded = await new NavigationService(reopened, new FixedClock(Now)).State(default);
        Assert.Equal(99, loaded.Energy);
        Assert.Equal(request.Destination, loaded.Sector.Number);
        Assert.Equal(state.GameId, loaded.GameId);
        var error = await Assert.ThrowsAsync<GameRuleException>(() => service.Jump(request with { Destination = 1 }, default));
        Assert.Equal("request_reused", error.Code);
    }

    [Fact]
    public async Task Reset_changes_universe_and_size_backs_up_and_rejects_stale_requests()
    {
        using var store = Store();
        var service = new NavigationService(store, new FixedClock(Now));
        var state = await service.State(default);
        var request = new JumpRequest(state.GameId, Guid.NewGuid(), state.Sector.Neighbors[0]);
        await service.Jump(request, default);
        var fresh = await store.Reset(new ResetRequest(state.GameId, 1_000, "RESET"), Now, default);
        Assert.NotEqual(state.GameId, fresh.GameId);
        Assert.Equal(1_000, fresh.SectorCount);
        Assert.Equal(1, fresh.Sector.Number);
        Assert.Equal(100, fresh.Energy);
        Assert.Equal(1, fresh.DiscoveredCount);
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "*.db"));
        var error = await Assert.ThrowsAsync<GameRuleException>(() => service.Jump(request, default));
        Assert.Equal("game_changed", error.Code);
        await Assert.ThrowsAsync<GameRuleException>(() => store.Reset(new ResetRequest(state.GameId, 250, "RESET"), Now, default));
        Assert.Equal(fresh.GameId, (await service.State(default)).GameId);
    }

    [Fact]
    public async Task Failed_mutation_is_not_persisted_and_reset_requires_confirmation()
    {
        using var store = Store();
        var service = new NavigationService(store, new FixedClock(Now));
        var before = await service.State(default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.Update<int>(game =>
        {
            game.Player.Credits = 0;
            throw new InvalidOperationException("Injected failure");
        }));
        Assert.Equal(10_000, (await service.State(default)).Credits);
        await Assert.ThrowsAsync<GameRuleException>(() => store.Reset(new ResetRequest(before.GameId, 250, ""), Now, default));
        Assert.Equal(before.GameId, (await service.State(default)).GameId);
    }

    [Fact]
    public void Landing_gates_trade_and_travel_and_launch_restores_navigation_without_energy_cost()
    {
        var game = GameDocument.Create(250, 1992, Now);
        Assert.Equal("landing_required", Assert.Throws<GameRuleException>(() => game.Player.RequireTradeAccess(game.Universe)).Code);
        game.Player.Land(game.Universe, Now);
        Assert.True(game.Player.Landed);
        game.Player.RequireTradeAccess(game.Universe);
        Assert.True(NavigationService.View(game, Now).CanTrade);
        Assert.Equal("already_landed", Assert.Throws<GameRuleException>(() => game.Player.Land(game.Universe, Now)).Code);
        Assert.Equal("ship_landed", Assert.Throws<GameRuleException>(() => game.Player.Jump(game.Universe, game.Universe.GetSector(1).Neighbors[0], Now)).Code);
        Assert.Equal(100, game.Player.Energy);
        Assert.Equal(1, game.Player.Sector);
        game.Player.Launch(game.Universe, Now);
        Assert.False(game.Player.Landed);
        Assert.False(NavigationService.View(game, Now).CanTrade);
        Assert.Equal(100, game.Player.Energy);
        Assert.Equal("already_in_space", Assert.Throws<GameRuleException>(() => game.Player.Launch(game.Universe, Now)).Code);
        game.Player.Jump(game.Universe, game.Universe.GetSector(1).Neighbors[0], Now);
        Assert.Equal(99, game.Player.Energy);
    }

    [Fact]
    public void Empty_sectors_do_not_allow_landing_or_trade()
    {
        var game = GameDocument.Create(250, 1992, Now);
        game.Player.Sector = game.Universe.Sectors.First(x => x.Planet is null).Number;
        Assert.Equal("no_planet", Assert.Throws<GameRuleException>(() => game.Player.Land(game.Universe, Now)).Code);
        Assert.False(game.Player.Landed);
        Assert.Equal("landing_required", Assert.Throws<GameRuleException>(() => game.Player.RequireTradeAccess(game.Universe)).Code);
    }

    [Fact]
    public async Task Landing_persists_and_retries_do_not_reland_after_launch_or_reuse_a_jump_ID()
    {
        using var store = Store();
        var service = new NavigationService(store, new FixedClock(Now));
        var state = await service.State(default);
        var land = new FlightRequest(state.GameId, Guid.NewGuid(), state.Sector.Number);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => service.Land(land, default)));
        using var reopened = Store();
        var restored = await new NavigationService(reopened, new FixedClock(Now)).State(default);
        Assert.True(restored.Landed);
        Assert.True(restored.CanTrade);
        Assert.Equal(100, restored.Energy);
        Assert.Single(restored.Events, x => x.Message.StartsWith("Landed on", StringComparison.Ordinal));
        var launch = new FlightRequest(state.GameId, Guid.NewGuid(), state.Sector.Number);
        await service.Launch(launch, default);
        Assert.False((await service.Land(land, default)).Landed);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => service.Launch(land, default))).Code);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => service.Jump(new JumpRequest(state.GameId, land.RequestId, 1), default))).Code);
        await service.Land(land with { RequestId = Guid.NewGuid() }, default);
        var changed = await store.Reset(new ResetRequest(state.GameId, 250, "RESET"), Now, default);
        Assert.False(changed.Landed);
        Assert.Equal("game_changed", (await Assert.ThrowsAsync<GameRuleException>(() => service.Land(land, default))).Code);
    }

    [Fact]
    public async Task Flight_commands_reject_a_stale_sector_without_changing_ship_state()
    {
        using var store = Store();
        var service = new NavigationService(store, new FixedClock(Now));
        var state = await service.State(default);
        Assert.Equal("location_changed", (await Assert.ThrowsAsync<GameRuleException>(() => service.Land(
            new FlightRequest(state.GameId, Guid.NewGuid(), state.Sector.Neighbors[0]), default))).Code);
        Assert.False((await service.State(default)).Landed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public async Task Existing_database_upgrades_without_resetting_progress_or_connections(int legacyVersion)
    {
        // Initialize the native provider, then create an independent legacy schema fixture.
        using (var init = Store()) await init.Read(game => game.Universe.Id);
        var legacyPath = Path.Combine(directory, "legacy.db");
        var legacy = GameDocument.Create(250, 1992, Now);
        var id = legacy.Universe.Id.ToString();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacyPath};Pooling=False"))
        {
            connection.Open();
            using var transaction = connection.BeginTransaction();
            using var schema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.001_Navigation.sql")!;
            using var reader = new StreamReader(schema);
            void Sql(string sql, params object[] parameters)
            {
                using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql;
                for (var i = 0; i < parameters.Length; i++) command.Parameters.AddWithValue($"$p{i}", parameters[i]);
                command.ExecuteNonQuery();
            }
            Sql(reader.ReadToEnd());
            Sql("INSERT INTO games VALUES($p0,1992,1,$p1,250)", id, Now.ToString("O"));
            foreach (var item in legacy.Universe.Sectors)
            {
                Sql("INSERT INTO sectors VALUES($p0,$p1,$p2,$p3,$p4,$p5)", id, item.Number, item.Name,
                    item.Planet is null ? DBNull.Value : (item.Number == 1 ? "Industrial Exchange" : "Mining Exchange"), item.X, item.Y);
            }
            foreach (var item in legacy.Universe.Sectors)
                foreach (var neighbor in item.Neighbors) Sql("INSERT INTO connections VALUES($p0,$p1,$p2)", id, item.Number, neighbor);
            Sql("INSERT INTO active_game VALUES(1,$p0)", id);
            Sql("INSERT INTO player_state VALUES($p0,1,8123,20,73,$p1)", id, Now.ToString("O"));
            Sql("INSERT INTO discoveries VALUES($p0,1)", id);
            Sql("INSERT INTO jump_receipts VALUES($p0,$p1,1)", id, Guid.NewGuid().ToString());
            Sql("INSERT INTO player_events VALUES($p0,0,$p1,'Retained legacy event')", id, Now.ToString("O"));
            if (legacyVersion >= 2)
            {
                using var landingSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.002_PlanetLanding.sql")!;
                using var landingReader = new StreamReader(landingSchema);
                Sql(landingReader.ReadToEnd());
                Sql("UPDATE player_state SET landed=1 WHERE game_id=$p0", id);
            }
            if (legacyVersion >= 3)
            {
                using var tradingSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.003_PlanetTrading.sql")!;
                using var tradingReader = new StreamReader(tradingSchema);
                Sql(tradingReader.ReadToEnd());
                Sql("INSERT INTO cargo VALUES($p0,'ore',7)", id);
                Sql("UPDATE command_receipts SET fingerprint='preserved-trade-fingerprint' WHERE game_id=$p0", id);
                Sql("INSERT INTO markets VALUES($p0,1,'ore',0,193,200,35,7,$p1)", id, Now.ToString("O"));
                Sql("INSERT INTO trade_ledger(game_id,request_id,sector,commodity,side,quantity,total,credits_after,happened_at) VALUES($p0,$p1,1,'ore','sell',1,35,8123,$p2)", id, Guid.NewGuid().ToString(), Now.ToString("O"));
            }
            if (legacyVersion >= 4)
            {
                using var shipSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.004_Shipyard.sql")!;
                using var shipReader = new StreamReader(shipSchema);
                Sql(shipReader.ReadToEnd());
                Sql("UPDATE player_state SET hull_id='hauler',capacity=70 WHERE game_id=$p0", id);
            }
            if (legacyVersion >= 5)
            {
                using var progressionSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.005_Progression.sql")!;
                using var progressionReader = new StreamReader(progressionSchema);
                Sql(progressionReader.ReadToEnd());
                Sql("UPDATE player_state SET tutorial_flags=31,tutorial_dismissed=1 WHERE game_id=$p0", id);
                Sql("INSERT INTO event_history VALUES($p0,2,$p1,'Extended retained history')", id, Now.ToString("O"));
            }
            if (legacyVersion >= 6)
            {
                using var accountSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.006_Accounts.sql")!;
                using var accountReader = new StreamReader(accountSchema);
                Sql(accountReader.ReadToEnd());
                Sql("UPDATE markets SET base_price=41 WHERE game_id=$p0 AND sector=1 AND commodity='ore'", id);
                Sql("INSERT INTO markets VALUES($p0,1,'provisions',1,187,200,25,13,$p1)", id, Now.ToString("O"));
            }
            if (legacyVersion >= 7)
            {
                using var productsSchema = typeof(SqliteGameStore).Assembly.GetManifestResourceStream("StarTours.Infrastructure.Migrations.007_PlanetProducts.sql")!;
                using var productsReader = new StreamReader(productsSchema);
                Sql(productsReader.ReadToEnd());
            }
            transaction.Commit();
        }
        var legacyAccount = legacyVersion >= 6 ? new AccountService(legacyPath, new FixedClock(Now)).Bootstrap("LegacyCaptain") : null;
        using var upgraded = new SqliteGameStore(legacyPath, 250, 999, new FixedClock(Now));
        var service = new NavigationService(upgraded, new FixedClock(Now));
        var state = await service.State(default);
        Assert.Equal(legacy.Universe.Id, state.GameId);
        Assert.Equal(8123, state.Credits);
        Assert.Equal(73, state.Energy);
        Assert.Equal(legacyVersion >= 2, state.Landed);
        Assert.Equal("Terra", state.Sector.Planet?.Name);
        Assert.Contains(state.Sector.Planet!.Products, p => p.Commodity == "equipment" && p.SellsToPlayer);
        Assert.Equal(legacy.Universe.GetSector(1).Neighbors, state.Sector.Neighbors);
        Assert.Equal(legacyVersion >= 4 ? "hauler" : "courier", state.Ship.HullId);
        Assert.Equal(legacyVersion >= 4 ? 70 : 20, state.Capacity);
        var history = (await upgraded.Events(state.GameId, null, 20)).Items;
        Assert.Contains(history, item => item.Message == "Retained legacy event");
        Assert.Equal(legacyVersion >= 5 ? 2 : 1, history.Length);
        Assert.Equal(legacyVersion >= 5 ? 5 : legacyVersion >= 2 ? 1 : 0, state.Tutorial.Steps.Count(s => s.Complete));
        Assert.Equal(legacyVersion >= 5, state.Tutorial.Dismissed);
        if (legacyAccount is not null)
        {
            var accounts = new AccountService(legacyPath, new FixedClock(Now));
            Assert.True(Assert.Single(accounts.Accounts()).IsAdmin);
            Assert.Equal(legacyAccount.Account.Id, accounts.Login("LegacyCaptain", legacyAccount.Password)!.Account.Id);
            await upgraded.Read(game =>
            {
                Assert.Equal(41, game.Markets["ore"].BasePrice); Assert.Equal(7, game.Markets["ore"].Revision);
                Assert.True(game.Markets["provisions"].SellsToPlayer); Assert.Equal(187, game.Markets["provisions"].Stock);
                Assert.Equal(13, game.Markets["provisions"].Revision);
                Assert.Contains(game.Universe.GetSector(1).Planet!.Products, product => product.Commodity == "provisions" && product.SellsToPlayer);
                return 0;
            });
        }
        if (legacyVersion >= 3)
        {
            Assert.Equal(7, state.UsedHolds);
            Assert.Equal(193, state.Markets.Single(x => x.Commodity == "ore").Stock);
            await upgraded.Read(game =>
            {
                Assert.Single(game.Trades);
                Assert.Equal("preserved-trade-fingerprint", Assert.Single(game.CommandReceipts).Value.Fingerprint);
                return 0;
            });
        }
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), $"schema-{legacyVersion}-before-11-*.db"));
        if (!state.Landed) Assert.True((await service.Land(new FlightRequest(state.GameId, Guid.NewGuid(), 1), default)).Landed);
        using var again = new SqliteGameStore(legacyPath, 250, 999, new FixedClock(Now));
        Assert.True((await new NavigationService(again, new FixedClock(Now)).State(default)).Landed);
    }

    [Fact]
    public async Task Native_SQLite_is_new_enough_to_include_CVE_2025_6965_fix()
    {
        using var store = Store();
        await store.Read(game => game.Universe.Id);
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            { DataSource = Path.Combine(directory, "game.db"), Pooling = false }.ToString());
        await connection.OpenAsync();
        Assert.True(Version.Parse(connection.ServerVersion) >= new Version(3, 50, 2),
            $"Native SQLite {connection.ServerVersion} is older than the CVE-2025-6965 fix in 3.50.2.");
    }

    [Fact]
    public async Task Corrupted_save_is_not_overwritten()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "game.db");
        await File.WriteAllTextAsync(path, "invalid save");
        using var store = Store();
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => store.Read(game => game.Universe.Id));
        Assert.Equal("invalid save", await File.ReadAllTextAsync(path));
    }

    private SqliteGameStore Store() => new(Path.Combine(directory, "game.db"), 250, 1992, new FixedClock(Now));
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    public void Dispose()
    {
        // Only the unique test directory created by this fixture is eligible for removal.
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "StarTours.Tests")) + Path.DirectorySeparatorChar;
        var target = Path.GetFullPath(directory);
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory.");
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
    }
}
