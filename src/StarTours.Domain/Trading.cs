namespace StarTours.Domain;

public sealed record Market(string Commodity, bool SellsToPlayer, int Stock, int Capacity, int BasePrice,
    long Revision, DateTimeOffset UpdatedAt, int Rate = 1, bool Managed = false)
{
    public Market At(DateTimeOffset now)
    {
        if (Managed || now <= UpdatedAt) return this;
        if (Stock == Capacity) return this with { UpdatedAt = now };
        var recovered = (int)Math.Min(Capacity - Stock, Math.Floor((now - UpdatedAt).TotalMinutes));
        if (recovered == 0) return this;
        return this with { Stock = Stock + recovered, Revision = checked(Revision + recovered),
            UpdatedAt = Stock + recovered == Capacity ? now : UpdatedAt.AddMinutes(recovered) };
    }

    public int PriceAt(int remaining) => SellsToPlayer
        ? BasePrice + (Managed ? (Capacity - remaining) * BasePrice * 3 / (5 * Capacity)
            : (Capacity - remaining) * BasePrice / (2 * Capacity))
        : BasePrice - (Managed ? (Capacity - remaining) * BasePrice * 7 / (20 * Capacity)
            : (Capacity - remaining) * BasePrice / (3 * Capacity));

    public long Total(int quantity)
    {
        if (quantity is < 1 or > 1000) throw new GameRuleException("invalid_quantity", "Choose between 1 and 1,000 units.");
        if (quantity > Stock) throw new GameRuleException("market_empty", "The planet does not have enough supply or demand for that trade.");
        long total = 0;
        for (var i = 0; i < quantity; i++) total = checked(total + PriceAt(Stock - i));
        return total;
    }
}

public static class MarketRules
{
    public static readonly string[] Commodities = CommodityCatalog.All.Select(c => c.Id).ToArray();

    public static Dictionary<string, Market> Create(Planet planet, DateTimeOffset now, bool economy = false, int variation = 0, bool starter = false) => planet.Products.ToDictionary(
        product => product.Commodity, product =>
        {
            var commodity = product.Commodity;
            var sells = product.SellsToPlayer;
            var item = CommodityCatalog.Get(commodity);
            var price = sells ? item.ExportPrice : item.ImportPrice;
            var capacity = economy && !starter ? item.Storage : 200;
            var hash = unchecked((uint)variation * 2654435761u + (uint)Array.IndexOf(Commodities, commodity) * 2246822519u);
            if (economy && !starter) capacity = capacity * (85 + (int)(hash % 31)) / 100;
            if (economy && !starter) price = Math.Max(1, price * (90 + (int)(hash % 21)) / 100);
            var stock = economy && !starter ? capacity * (60 + (int)(hash % 26)) / 100 : capacity;
            return new Market(commodity, sells, stock, capacity, price, 0, now, product.Rate, economy);
        }, StringComparer.Ordinal);

    public static long Validate(Player player, Universe universe, Market market, string side, int quantity, long? settlementTotal = null)
    {
        player.RequireTradeAccess(universe);
        if (side is not ("buy" or "sell")) throw new GameRuleException("invalid_side", "Choose buy or sell.");
        if ((side == "buy") != market.SellsToPlayer)
            throw new GameRuleException("wrong_direction", market.SellsToPlayer ? "This planet sells that commodity." : "This planet buys that commodity.");
        var openingTotal = market.Total(quantity);
        var total = settlementTotal ?? openingTotal;
        if (total <= 0) throw new GameRuleException("invalid_price", "A trade must have a positive total price.");
        if (side == "buy")
        {
            if (quantity > player.Capacity - player.UsedHolds) throw new GameRuleException("cargo_full", "There are not enough empty cargo holds.");
            if (total > player.Credits) throw new GameRuleException("insufficient_credits", "You do not have enough credits for this purchase.");
        }
        else
        {
            if (quantity > player.Cargo.GetValueOrDefault(market.Commodity)) throw new GameRuleException("insufficient_cargo", "You do not have that much cargo to sell.");
            if (player.Credits > long.MaxValue - total) throw new GameRuleException("credit_limit", "This trade would exceed the credit limit.");
        }
        return total;
    }

    public static Market Execute(Player player, Universe universe, Market market, string side, int quantity, long? settlementTotal = null)
    {
        var total = Validate(player, universe, market, side, quantity, settlementTotal);
        var current = player.Cargo.GetValueOrDefault(market.Commodity);
        player.Credits = side == "buy" ? player.Credits - total : player.Credits + total;
        var remaining = side == "buy" ? current + quantity : current - quantity;
        if (remaining == 0) player.Cargo.Remove(market.Commodity); else player.Cargo[market.Commodity] = remaining;
        return market with { Stock = market.Stock - quantity, Revision = checked(market.Revision + 1) };
    }

    public static int Maximum(Player player, Market market)
    {
        var limit = Math.Max(0, Math.Min(market.Stock, market.SellsToPlayer ? player.Capacity - player.UsedHolds : player.Cargo.GetValueOrDefault(market.Commodity)));
        if (!market.SellsToPlayer) return limit;
        long total = 0;
        for (var i = 0; i < limit; i++)
        {
            total += market.PriceAt(market.Stock - i);
            if (total > player.Credits) return i;
        }
        return limit;
    }
}

public sealed record TradeRecord(Guid RequestId, int Sector, string Commodity, string Side, int Quantity,
    long Total, long CreditsAfter, DateTimeOffset At);
