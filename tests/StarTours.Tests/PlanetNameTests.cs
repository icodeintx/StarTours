using StarTours.Domain;
using StarTours.Infrastructure;
using Xunit;

namespace StarTours.Tests;

public sealed partial class NavigationTests
{
    [Fact]
    public void Planet_name_catalog_is_large_unique_and_reserves_Terra()
    {
        Assert.True(PlanetNames.Catalog.Count >= 10_000);
        Assert.Equal(PlanetNames.Catalog.Count, PlanetNames.Catalog.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(PlanetNames.Catalog, name => name.Equals("Terra", StringComparison.OrdinalIgnoreCase));
        Assert.All(PlanetNames.Catalog, name =>
        {
            Assert.InRange(name.Length, 3, 24);
            Assert.All(name, letter => Assert.True(char.IsAsciiLetter(letter)));
        });
    }

    [Theory]
    [InlineData(250)]
    [InlineData(1_000)]
    [InlineData(10_000)]
    public void Planet_names_are_unique_seeded_and_independent_of_sector_labels(int count)
    {
        foreach (var seed in new[] { 0, 1992, -1, int.MinValue, int.MaxValue })
        {
            var world = UniverseGenerator.Generate(count, seed, Now);
            var again = UniverseGenerator.Generate(count, seed, Now);
            var names = world.Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name).ToArray();
            Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(names, again.Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name));
            Assert.Equal("Terra", world.GetSector(1).Planet!.Name);
            Assert.All(names.Skip(1), name => Assert.Contains(name, PlanetNames.Catalog));
            Assert.All(names, name => Assert.DoesNotContain(name, char.IsDigit));
        }
        Assert.NotEqual(UniverseGenerator.Generate(count, 1992, Now).Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name),
            UniverseGenerator.Generate(count, 1993, Now).Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name));
    }

    [Fact]
    public async Task Saved_planet_names_are_not_regenerated_when_reopening_with_another_seed()
    {
        string[] names; Guid id;
        using (var store = Store())
        {
            id = await store.Read(game => game.Universe.Id);
            names = await store.Read(game => game.Universe.Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name).ToArray());
        }
        using var reopened = new SqliteGameStore(Path.Combine(directory, "game.db"), 10_000, 8675309, new FixedClock(Now));
        Assert.Equal(id, await reopened.Read(game => game.Universe.Id));
        Assert.Equal(names, await reopened.Read(game => game.Universe.Sectors.Where(s => s.Planet is not null).Select(s => s.Planet!.Name).ToArray()));
    }

    [Fact]
    public async Task Generation_three_worlds_keep_their_existing_planet_names()
    {
        int planetSector; Guid id;
        using (var store = Store())
            (planetSector, id) = await store.Read(game => (game.Universe.Sectors.First(s => s.Number > 1 && s.Planet is not null).Number, game.Universe.Id));
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(directory, "game.db")};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE games SET generation_version=3 WHERE id=$id; UPDATE sectors SET planet_name='Vega 23' WHERE game_id=$id AND number=$sector";
            command.Parameters.AddWithValue("$id", id.ToString());
            command.Parameters.AddWithValue("$sector", planetSector);
            command.ExecuteNonQuery();
        }
        using var reopened = Store();
        Assert.Equal(3, await reopened.Read(game => game.Universe.GenerationVersion));
        Assert.Equal("Vega 23", await reopened.Read(game => game.Universe.GetSector(planetSector).Planet!.Name));
        Assert.Equal(id, await reopened.Read(game => game.Universe.Id));
    }
}
