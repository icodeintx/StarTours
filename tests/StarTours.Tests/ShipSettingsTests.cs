using Microsoft.Data.Sqlite;
using StarTours.Application;
using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public async Task Ship_name_is_locked_per_game_and_navigation_preferences_survive_universe_resets()
    {
        using var store = Store(); var clock = new FixedClock(Now);
        var state = await LandAtStart(new NavigationService(store, clock));
        var service = new ShipSettingsService(store, clock);
        var updated = await service.Save(new(state.GameId, "  Coastal   Wanderer  ", false));
        Assert.Equal("Coastal Wanderer", updated.Ship.CustomName);
        Assert.Equal("Courier", updated.Ship.Name);
        Assert.False(updated.Ship.CenterMapOnArrival); Assert.True(updated.Ship.NameAssigned);
        Assert.Equal("ship_name_locked", (await Assert.ThrowsAsync<GameRuleException>(() => service.Save(new(state.GameId, "Impostor", true)))).Code);
        Assert.False(await store.Read(game => game.Player.CenterMapOnArrival));
        await service.Save(new(state.GameId, null, true));
        await service.Save(new(state.GameId, null, false));
        Assert.Equal(state.Credits, updated.Credits); Assert.Equal(state.Capacity, updated.Capacity);
        using var reopened = Store();
        Assert.Equal("Coastal Wanderer", (await new NavigationService(reopened, clock).State(default)).Ship.CustomName);
        using var other = new SqliteGameStore(Database, 250, 1992, clock, "other");
        var otherState = await new NavigationService(other, clock).State(default);
        Assert.Equal("", otherState.Ship.CustomName); Assert.True(otherState.Ship.CenterMapOnArrival);
        await store.Update(game => { game.Player.Credits = 100000; return 0; });
        var yard = new ShipyardService(store, clock);
        var quote = await yard.Quote(new(state.GameId, "purchase", "hauler", 1));
        var purchased = await yard.Buy(new(state.GameId, Guid.NewGuid(), quote.Action, quote.HullId, quote.Quantity,
            quote.ExpectedHull, quote.ExpectedCapacity, quote.ExpectedTotal));
        Assert.Equal("Coastal Wanderer", purchased.Ship.CustomName); Assert.False(purchased.Ship.CenterMapOnArrival);
        var reset = await store.Reset(new(state.GameId, 250, "RESET"), Now);
        Assert.Equal("", reset.Ship.CustomName); Assert.False(reset.Ship.NameAssigned); Assert.False(reset.Ship.CenterMapOnArrival);
        Assert.Equal("courier", reset.Ship.HullId);
        var restored = await new NavigationService(store, clock).State(default);
        Assert.Equal(reset.Ship, restored.Ship);
        var stale = await Assert.ThrowsAsync<GameRuleException>(() => service.Save(new(state.GameId, "Old universe", true)));
        Assert.Equal("game_changed", stale.Code);
        var renamed = await service.Save(new(reset.GameId, "New Expedition", true));
        Assert.Equal("New Expedition", renamed.Ship.CustomName); Assert.True(renamed.Ship.NameAssigned);
        Assert.True(renamed.Ship.CenterMapOnArrival);
    }

    [Fact]
    public Task Missing_ship_name_is_rejected_before_registration() => Invalid_ship_names_cannot_change_saved_preferences(null);

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("This ship name is longer than thirty two characters")]
    [InlineData("Bad\nName")]
    [InlineData("Bad\tName")]
    public async Task Invalid_ship_names_cannot_change_saved_preferences(string? name)
    {
        using var store = Store(); var clock = new FixedClock(Now);
        var gameId = await store.Read(game => game.Universe.Id);
        var service = new ShipSettingsService(store, clock);

        var error = await Assert.ThrowsAsync<GameRuleException>(() => service.Save(new(gameId, name, false)));
        Assert.Equal("invalid_ship_name", error.Code);
        Assert.Equal("", await store.Read(game => game.Player.ShipName));
        Assert.False(await store.Read(game => game.Player.ShipNameAssigned));
        Assert.True(await store.Read(game => game.Player.CenterMapOnArrival));
    }

    [Fact]
    public async Task Schema_nine_upgrade_keeps_game_and_dealer_state_and_defaults_ship_preferences()
    {
        Guid id;
        using (var store = Store()) id = await store.Update(game =>
        {
            game.Player.Credits = 12345;
            game.Bargaining[(1, "equipment")] = new(1, "equipment", 2, Now.AddMinutes(5));
            return game.Universe.Id;
        });
        using (var connection = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE vessel_state; DROP TABLE npc_vessels; DROP TABLE pilot_settings; ALTER TABLE player_state DROP COLUMN ship_name; ALTER TABLE player_state DROP COLUMN ship_name_assigned; DELETE FROM schema_versions WHERE version>=10;";
            command.ExecuteNonQuery();
        }
        using var upgraded = Store();
        var state = await new NavigationService(upgraded, new FixedClock(Now)).State(default);
        Assert.Equal(id, state.GameId); Assert.Equal(12345, state.Credits);
        Assert.Equal("", state.Ship.CustomName); Assert.True(state.Ship.CenterMapOnArrival);
        Assert.Equal(2, await upgraded.Read(game => game.Bargaining[(1, "equipment")].Refusals));
        Assert.Single(Directory.GetFiles(Path.Combine(directory, "backups"), "schema-9-before-11-*.db"));
    }
}
