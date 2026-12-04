using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public void Cloak_toggling_cannot_refill_partial_power_and_better_sensors_or_larger_signatures_help_detection()
    {
        var ship = new Player { Vessel = new() { Cloak = 3, CloakCharge = 1, CloakedAt = Now } };
        ship.Vessel.Decloak(Now.AddMinutes(14));
        ship.Vessel.CloakedAt = Now.AddMinutes(14);
        Assert.False(ship.Vessel.IsCloaked(Now.AddMinutes(15)));
        ship.Vessel.CloakCharge = 96; ship.Vessel.CloakElapsedSeconds = 0; ship.Vessel.CloakedAt = Now;
        var weak = new Player(); var strong = new Player { Vessel = new() { Sensors = 3 } };
        var weakDetections = Enumerable.Range(0, 100).Count(r => CombatRules.Detects(weak, ship, Now, true, r));
        Assert.True(Enumerable.Range(0, 100).Count(r => CombatRules.Detects(strong, ship, Now, true, r)) > weakDetections);
        ship.HullId = "atlas";
        Assert.True(Enumerable.Range(0, 100).Count(r => CombatRules.Detects(weak, ship, Now, true, r)) > weakDetections);
    }

    [Fact]
    public void Automatic_defenses_and_retreat_work_without_an_online_captain_but_retreat_requires_energy()
    {
        var universe = UniverseGenerator.Generate(250, 1992, Now);
        Player Aggressor() => new() { Sector = 2, Vessel = new() { Fighters = 20, Order = "hold" } };
        var protectedHull = new Player { Sector = 2, Energy = 0, Vessel = new() { Shields = 3, Armor = 3, Order = "hold" } };
        CombatRules.Resolve(Aggressor(), protectedHull, universe, Now, 20, 20);
        Assert.False(protectedHull.Vessel.Destroyed); Assert.InRange(protectedHull.Vessel.Integrity, 1, 99);
        var escape = new Player { Sector = 2, Energy = 1, Vessel = new() { Order = "retreat" } };
        CombatRules.Resolve(Aggressor(), escape, universe, Now, 20, 20);
        Assert.NotEqual(2, escape.Sector); Assert.False(escape.Vessel.Destroyed); Assert.Equal(0, escape.Energy);
        var stranded = new Player { Sector = 2, Energy = 0, Vessel = new() { Order = "retreat" } };
        CombatRules.Resolve(Aggressor(), stranded, universe, Now, 20, 20);
        Assert.True(stranded.Vessel.Destroyed);
    }

    [Fact]
    public async Task Protected_targets_cannot_be_attacked_or_charged_and_docking_expires_with_time()
    {
        var clock = new AdvancingClock(Now);
        using var attacker = new SqliteGameStore(Database, 250, 1992, clock, "hunter");
        using var defender = new SqliteGameStore(Database, 250, 1992, clock, "docked");
        await attacker.Read(g => 0); await defender.Read(g => 0);
        await attacker.Update(g => { g.Player.Vessel.Fighters = 10; return 0; });
        await defender.Update(g => { g.Player.Landed = true; g.Player.Vessel.ProtectionUntil = Now.AddSeconds(-1); return 0; });
        var defenderService = new FleetService(defender, clock);
        await defenderService.Execute(await defender.Read(g => FleetOrder(g, "dock", 1)));
        var targetId = await defender.Read(g => g.Player.Vessel.Id);
        var request = await attacker.Read(g => FleetOrder(g, "attack", item: targetId.ToString(), target: "docked"));
        var attackService = new FleetService(attacker, clock);
        Assert.Equal("target_protected", (await Assert.ThrowsAsync<GameRuleException>(() => attackService.Execute(request))).Code);
        Assert.Equal(100, await attacker.Read(g => g.Player.Energy));
        Assert.Equal(10_000, await attacker.Read(g => g.Player.Credits));
        Assert.Equal(9800, (await defenderService.State()).Credits);
        clock.Now = Now.AddDays(1).AddSeconds(1);
        Assert.Null((await defenderService.State()).DockedUntil);
    }

    private static FleetRequest FleetOrder(GameDocument g, string action, long quantity = 0, string item = "", string target = "") =>
        new(g.Universe.Id, Guid.NewGuid(), action, g.Player.Sector, g.Player.Vessel.Id, item, quantity, target);

    [Theory]
    [InlineData("courier")]
    [InlineData("pathfinder")]
    [InlineData("hauler")]
    [InlineData("voyager")]
    [InlineData("merchant")]
    [InlineData("argosy")]
    [InlineData("leviathan")]
    [InlineData("atlas")]
    public async Task All_eight_hulls_preserve_every_commodity_military_supply_name_and_bank_on_purchase(string hull)
    {
        using var store = Store(); var clock = new FixedClock(Now);
        await LandAtStart(new NavigationService(store, clock));
        var before = await store.Update(g =>
        {
            g.Player.HullId = hull == "hauler" ? "courier" : "hauler";
            g.Player.Capacity = g.Player.Hull.StartingHolds + 5;
            g.Player.Credits = 2_000_000; g.Player.ShipName = "Permanent Identity"; g.Player.ShipNameAssigned = true;
            g.Player.CenterMapOnArrival = false;
            foreach (var c in CommodityCatalog.All) g.Player.Cargo[c.Id] = 2;
            g.Player.Vessel = new() { Bank = 7777, Fighters = 10, Marines = 5, Shields = 1, Armor = 1, Sensors = 1, Cloak = 1, CloakCharge = 40, Integrity = 73, Order = "hold" };
            return (g.Universe.Id, VesselId: g.Player.Vessel.Id);
        });
        var yard = new ShipyardService(store, clock);
        var quote = await yard.Quote(new(before.Id, "purchase", hull, 1)); var request = Order(quote);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => yard.Buy(request)));
        using var reopened = Store();
        await reopened.Read(g =>
        {
            Assert.Equal(hull, g.Player.HullId); Assert.Equal(ShipCatalog.Get(hull).StartingHolds + 5, g.Player.Capacity);
            Assert.Equal(2_000_000 - ShipCatalog.Get(hull).Price, g.Player.Credits);
            Assert.Equal(10, g.Player.Cargo.Count); Assert.All(g.Player.Cargo.Values, q => Assert.Equal(2, q));
            Assert.Equal(before.VesselId, g.Player.Vessel.Id); Assert.Equal(7777, g.Player.Vessel.Bank);
            Assert.Equal(10, g.Player.Vessel.Fighters); Assert.Equal(5, g.Player.Vessel.Marines);
            Assert.Equal(4, g.Player.Vessel.Slots); Assert.Equal(40, g.Player.Vessel.CloakCharge);
            Assert.Equal(73, g.Player.Vessel.Integrity); Assert.Equal("hold", g.Player.Vessel.Order);
            Assert.Equal("Permanent Identity", g.Player.ShipName); Assert.True(g.Player.ShipNameAssigned); Assert.False(g.Player.CenterMapOnArrival);
            return 0;
        });
    }

    [Fact]
    public async Task Smaller_hulls_refuse_excess_equipment_or_extra_holds_without_losing_anything()
    {
        using var store = Store(); var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        await store.Update(g => { g.Player.HullId = "atlas"; g.Player.Capacity = 400; g.Player.Credits = 50_000; g.Player.Vessel.Fighters = 21; return 0; });
        var yard = new ShipyardService(store, clock);
        Assert.Equal("equipment_would_not_fit", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Quote(new(state.GameId, "purchase", "courier", 1)))).Code);
        await store.Update(g => { g.Player.Vessel.Fighters = 20; g.Player.Capacity = 421; return 0; });
        Assert.Equal("upgrades_would_not_fit", (await Assert.ThrowsAsync<GameRuleException>(() => yard.Quote(new(state.GameId, "purchase", "courier", 1)))).Code);
        Assert.Equal(50_000, await store.Read(g => g.Player.Credits)); Assert.Equal("atlas", await store.Read(g => g.Player.HullId));
    }

    [Fact]
    public async Task Bank_and_outfitter_are_Terra_only_atomic_and_replay_safe()
    {
        using var store = Store(); var clock = new FixedClock(Now);
        var fleet = new FleetService(store, clock);
        var deposit = await store.Read(g => FleetOrder(g, "deposit", 5000));
        Assert.Equal("terra_required", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(deposit))).Code);
        await LandAtStart(new NavigationService(store, clock));
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => fleet.Execute(deposit)));
        var state = await fleet.State(); Assert.Equal(5000, state.Bank); Assert.Equal(5000, state.Credits);
        var fighters = await store.Read(g => FleetOrder(g, "buy", 10, "fighters"));
        await fleet.Execute(fighters); await fleet.Execute(fighters);
        state = await fleet.State(); Assert.Equal(10, state.Fighters); Assert.Equal(3500, state.Credits);
        Assert.Equal("request_reused", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(fighters with { Quantity = 9 }))).Code);
        var tooMany = fighters with { RequestId = Guid.NewGuid(), Quantity = 11 };
        Assert.Equal("equipment_limit", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(tooMany))).Code);
        Assert.Equal(3500, (await fleet.State()).Credits);
        await fleet.Execute(await store.Read(g => FleetOrder(g, "withdraw", 1000)));
        using var reopened = Store(); var after = await new FleetService(reopened, clock).State();
        Assert.Equal(4000, after.Bank); Assert.Equal(4500, after.Credits); Assert.Equal(10, after.Fighters);
        await store.Update(g => { g.Player.Sector = 2; return 0; });
        Assert.Equal("terra_required", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(awaitRequest()))).Code);
        FleetRequest awaitRequest() => tooMany with { Sector = 2, Quantity = 1 };
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(1_000_000_001)]
    public async Task Invalid_bank_amounts_never_move_money(long amount)
    {
        using var store = Store(); var clock = new FixedClock(Now); await LandAtStart(new NavigationService(store, clock));
        var fleet = new FleetService(store, clock);
        var request = await store.Read(g => FleetOrder(g, "deposit", amount));
        Assert.Equal("invalid_quantity", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(request))).Code);
        Assert.Equal(10_000, (await fleet.State()).Credits); Assert.Equal(0, (await fleet.State()).Bank);
    }

    [Fact]
    public async Task Cloak_power_depletes_offline_scans_are_cached_and_jump_breaks_concealment()
    {
        using var first = new SqliteGameStore(Database, 250, 1992, new FixedClock(Now), "scout");
        using var second = new SqliteGameStore(Database, 250, 1992, new FixedClock(Now), "hidden");
        await first.Read(g => 0); await second.Read(g => 0);
        await first.Update(g => { g.Player.Sector = 2; g.Player.Vessel.Sensors = 3; return 0; });
        await second.Update(g => { g.Player.Sector = 2; g.Player.Vessel.Cloak = 3; g.Player.Vessel.CloakCharge = 4; g.Player.Vessel.CloakedAt = Now; return 0; });
        var clock = new AdvancingClock(Now); var fleet = new FleetService(first, clock);
        var scan = await first.Read(g => FleetOrder(g, "scan")); await fleet.Execute(scan);
        var original = await first.Read(g => g.Player.Vessel.Scans["hidden"]);
        await fleet.Execute(scan with { RequestId = Guid.NewGuid() });
        Assert.Equal(original, await first.Read(g => g.Player.Vessel.Scans["hidden"]));
        Assert.Equal(2, await second.Read(g => g.Player.Vessel.ChargeAt(Now.AddMinutes(31))));
        Assert.False(await second.Read(g => g.Player.Vessel.IsCloaked(Now.AddHours(1))));
        var nav = new NavigationService(second, new FixedClock(Now));
        var destination = await second.Read(g => g.Universe.GetSector(2).Neighbors[0]);
        await nav.Jump(new(scan.GameId, Guid.NewGuid(), destination), default);
        Assert.False(await second.Read(g => g.Player.Vessel.IsCloaked(Now)));
        Assert.All(Enumerable.Range(0, 100), roll => Assert.True(CombatRules.Detects(new Player(), new Player(), Now, false, roll)));
    }

    [Fact]
    public async Task PvP_settles_both_offline_and_online_ships_once_and_never_loots_banked_money()
    {
        var clock = new FixedClock(Now);
        using var attacker = new SqliteGameStore(Database, 250, 1992, clock, "attacker");
        using var defender = new SqliteGameStore(Database, 250, 1992, clock, "defender");
        await attacker.Read(g => 0); await defender.Read(g => 0);
        await attacker.Update(g => { g.Player.Sector = 2; g.Player.HullId = "hauler"; g.Player.Capacity = 60; g.Player.Cargo["ore"] = 58; g.Player.Vessel.Fighters = 50; g.Player.Vessel.Marines = 20; g.Player.Vessel.ProtectionUntil = Now.AddHours(1); return 0; });
        var targetId = await defender.Update(g => { g.Player.Sector = 2; g.Player.Cargo["ore"] = 20; g.Player.Vessel.Bank = 9000; g.Player.Vessel.Order = "surrender"; g.Player.Vessel.ProtectionUntil = Now.AddSeconds(-1); return g.Player.Vessel.Id; });
        var request = await attacker.Read(g => FleetOrder(g, "attack", item: targetId.ToString(), target: "defender"));
        var fleet = new FleetService(attacker, clock);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fleet.Execute(request)));
        Assert.Equal(95, await attacker.Read(g => g.Player.Energy));
        Assert.Equal(11_000, await attacker.Read(g => g.Player.Credits));
        Assert.Equal(9000, await defender.Read(g => g.Player.Credits));
        Assert.Equal(9000, await defender.Read(g => g.Player.Vessel.Bank));
        Assert.InRange(await attacker.Read(g => g.Player.UsedHolds), 58, 60);
        Assert.InRange(await defender.Read(g => g.Player.UsedHolds), 12, 17);
        Assert.False(await defender.Read(g => g.Player.Vessel.Destroyed));
        Assert.True(await defender.Read(g => g.Player.Vessel.RecoveryUntil > Now));
        Assert.True(await attacker.Read(g => g.Player.Vessel.ProtectionUntil <= Now));
        Assert.Equal("attack_cooldown", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(request with { RequestId = Guid.NewGuid() }))).Code);
    }

    [Fact]
    public async Task Destruction_erases_onboard_assets_preserves_bank_and_replacement_has_new_identity()
    {
        using var store = Store(); var clock = new FixedClock(Now);
        var old = await store.Update(g =>
        {
            g.Player.ShipName = "Old Ship"; g.Player.ShipNameAssigned = true; g.Player.Credits = 25_000;
            g.Player.Vessel.Bank = 5000; g.Player.Vessel.Fighters = 10; g.Player.Vessel.Cloak = 1;
            g.Player.Cargo["ore"] = 10; g.Player.Discovered.Add(8);
            var id = g.Player.Vessel.Id; CombatRules.Destroy(g.Player, Now); return id;
        });
        Assert.Equal(0, await store.Read(g => g.Player.Credits)); Assert.Equal(0, await store.Read(g => g.Player.UsedHolds));
        var fleet = new FleetService(store, clock); var replacement = await store.Read(g => FleetOrder(g, "replace"));
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => fleet.Execute(replacement)));
        var state = await fleet.State(); Assert.Equal(2500, state.Bank); Assert.False(state.Destroyed); Assert.NotEqual(old, state.VesselId);
        Assert.Equal("", await store.Read(g => g.Player.ShipName)); Assert.False(await store.Read(g => g.Player.ShipNameAssigned));
        Assert.Contains(8, await store.Read(g => g.Player.Discovered)); Assert.Equal(0, state.Cloak);
        Assert.Equal("ship_changed", (await Assert.ThrowsAsync<GameRuleException>(() => fleet.Execute(replacement with { RequestId = Guid.NewGuid() }))).Code);
    }

    [Fact]
    public async Task NPC_raids_respect_protection_and_terra_and_defend_without_energy()
    {
        using var store = Store();
        await store.Update(g => { g.Player.Sector = 14; g.Player.Vessel.ProtectionUntil = Now.AddHours(1); return 0; });
        Assert.False(await store.Update(g => FleetService.Raid(g, Now)));
        await store.Update(g => { g.Player.Vessel.ProtectionUntil = Now.AddSeconds(-1); g.Player.Energy = 0; g.Player.Vessel.Fighters = 20; g.Player.Vessel.Shields = 1; return 0; });
        Assert.True(await store.Update(g => FleetService.Raid(g, Now)));
        Assert.False(await store.Update(g => FleetService.Raid(g, Now.AddSeconds(1))));
        Assert.True(await store.Read(g => g.Player.Events.Any(e => e.Message.StartsWith("Attacked by", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task Schema_ten_upgrade_has_verified_snapshot_and_retains_ship_cargo_and_identity()
    {
        using (var store = Store()) await store.Update(g => { g.Player.Cargo["medicine"] = 7; g.Player.ShipName = "Legacy"; g.Player.ShipNameAssigned = true; return 0; });
        using (var connection = new SqliteConnection($"Data Source={Database};Pooling=False"))
        { connection.Open(); using var cmd = connection.CreateCommand(); cmd.CommandText = "DROP TABLE vessel_state; DROP TABLE npc_vessels; DELETE FROM schema_versions WHERE version=11"; cmd.ExecuteNonQuery(); }
        using var reopened = Store();
        await reopened.Read(g => { Assert.Equal(7, g.Player.UsedHolds); Assert.Equal("Legacy", g.Player.ShipName); Assert.Equal(0, g.Player.Vessel.Bank); Assert.True(g.Player.Vessel.ProtectionUntil > Now); return 0; });
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "schema-10-before-11-*.db"));
    }
}
