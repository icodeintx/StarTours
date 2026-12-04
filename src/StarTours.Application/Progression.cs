using StarTours.Domain;

namespace StarTours.Application;

public sealed record HistoryItem(long Sequence, DateTimeOffset At, string Message);
public sealed record EventPage(Guid GameId, HistoryItem[] Items, long? NextBefore);
public sealed record Standing(int Rank, string Pilot, long Credits, long CargoValue, long HullValue, long UpgradeValue, decimal NetWorth, string PilotId = "local", long Bank = 0, long MilitaryValue = 0);
public sealed record StandingsView(Guid GameId, bool Archived, DateTimeOffset ValuedAt, Standing[] Entries);
public sealed record TutorialPreference(Guid GameId, bool Dismissed);
public sealed record TutorialStep(string Title, bool Complete);
public sealed record TutorialTrade(string Commodity, string Side, int Quantity, long EstimatedTotal);
public sealed record TutorialView(bool Dismissed, bool Complete, TutorialStep[] Steps, string Instruction, TutorialTrade? Trade);

public static class ProgressionRules
{
    public static Standing Value(Player player)
    {
        // Fixed book values keep rankings independent of location, market timing, or negotiation.
        long cargo = player.Cargo.Sum(item => (long)item.Value * CommodityCatalog.Get(item.Key).ExportPrice);
        var hull = player.Hull;
        long upgrades = (long)Math.Max(0, player.Capacity - hull.StartingHolds) * hull.HoldPrice;
        var v = player.Vessel;
        long military = v.Fighters * 150L + v.Marines * 100L + v.Shields * 4000L + v.Armor * 3000L + v.Sensors * 5000L + v.Cloak * 8000L;
        var hullValue = v.Destroyed ? 0 : hull.Price;
        if (v.Destroyed) upgrades = 0;
        return new(1, "Local Captain", player.Credits, cargo, hullValue, upgrades,
            (decimal)player.Credits + v.Bank + cargo + hullValue + upgrades + military, Bank: v.Bank, MilitaryValue: military);
    }

    public static void RecordTrade(GameDocument game, string commodity, string side)
    {
        var player = game.Player;
        var neighbor = game.Universe.GetSector(1).Neighbors.Min();
        var flags = player.TutorialFlags;
        if (flags == 1 && player.Sector == 1 && commodity == "equipment" && side == "buy") flags = 3;
        else if (flags == 3 && player.Sector == neighbor && commodity == "equipment" && side == "sell" &&
            player.Cargo.GetValueOrDefault("equipment") == 0) flags = 7;
        else if (flags == 7 && player.Sector == neighbor && commodity == "ore" && side == "buy") flags = 15;
        else if (flags == 15 && player.Sector == 1 && commodity == "ore" && side == "sell" &&
            player.Cargo.GetValueOrDefault("ore") == 0) flags = 31;
        player.TutorialFlags = flags;
    }

    public static TutorialView Tutorial(GameDocument game, DateTimeOffset now)
    {
        var p = game.Player;
        var neighbor = game.Universe.GetSector(1).Neighbors.Min();
        string[] titles = ["Land on Terra", "Buy machinery on Terra", $"Sell machinery in sector {neighbor}",
            $"Buy ore in sector {neighbor}", "Return to Terra and sell ore", "Buy holds or a replacement ship"];
        var steps = titles.Select((title, i) => new TutorialStep(title, (p.TutorialFlags & (1 << i)) != 0)).ToArray();
        var next = Array.FindIndex(steps, x => !x.Complete);
        var target = next is 2 or 3 ? neighbor : 1;
        var instruction = next < 0 ? "First route complete. Explore, trade, and grow your ship." :
            p.Sector != target ? $"Launch if landed, then travel to sector {target} using known connections. Other routes also remain available." :
            !p.Landed ? $"Land on the planet in sector {target}." : next switch
            {
                1 => "Buy a small load of machinery. Request an offer, bargain if you like, then accept.",
                2 => "Sell your machinery here to free the holds for ore. This step completes when all machinery is sold.",
                3 => "Buy ore for the return trip to Terra.",
                4 => "Sell all your ore on Terra to finish the round trip.",
                5 => "Open Shipyard and preview cargo holds or a replacement hull. Confirm when ready.",
                _ => "Land on Terra to begin."
            };
        TutorialTrade? trade = null;
        if (next is >= 1 and <= 4 && p.Sector == target && p.Landed)
        {
            var commodity = next <= 2 ? "equipment" : "ore";
            var side = next is 1 or 3 ? "buy" : "sell";
            if (game.Markets.TryGetValue(commodity, out var stored))
            {
                var market = stored.At(now);
                // Keep initial purchases small, but clear the pilot's actual load on the sale legs.
                var maximum = MarketRules.Maximum(p, market);
                var quantity = side == "sell" ? maximum : Math.Min(5, maximum);
                if (quantity > 0) trade = new(commodity, side, quantity, market.Total(quantity));
                else instruction += side == "buy" ? " Free holds, earn credits, or wait for stock before requesting an offer." : " You need this cargo and available planetary demand; replenish the cargo or wait for demand.";
            }
        }
        return new(p.TutorialDismissed, next < 0, steps, instruction, trade);
    }
}

public sealed class ProgressionService(IGameStore store, TimeProvider clock)
{
    public Task<GameView> SetTutorial(TutorialPreference request, CancellationToken ct = default) => store.Update(game =>
    {
        if (request.GameId != game.Universe.Id) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your guide.");
        game.Player.TutorialDismissed = request.Dismissed;
        return NavigationService.View(game, clock.GetUtcNow());
    }, ct);
}
