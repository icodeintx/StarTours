namespace StarTours.Domain;

public sealed class Player
{
    public int Sector { get; set; } = 1;
    public bool Landed { get; set; }
    public long Credits { get; set; } = 10_000;
    public int Capacity { get; set; } = 20;
    public string HullId { get; set; } = "courier";
    public string ShipName { get; set; } = "";
    public bool ShipNameAssigned { get; set; }
    public bool CenterMapOnArrival { get; set; } = true;
    public VesselState Vessel { get; set; } = new();
    public ShipHull Hull => ShipCatalog.Get(HullId);
    public int Energy { get; set; } = 100;
    public DateTimeOffset EnergyAt { get; set; }
    public HashSet<int> Discovered { get; set; } = [1];
    public Dictionary<string, int> Cargo { get; set; } = new(StringComparer.Ordinal);
    public List<PlayerEvent> Events { get; set; } = [];
    public List<PlayerEvent> PendingEvents { get; } = [];
    public int TutorialFlags { get; set; }
    public bool TutorialDismissed { get; set; }
    public int UsedHolds => Cargo.Values.Sum();

    public void RecoverEnergy(DateTimeOffset now)
    {
        if (now <= EnergyAt) return;
        if (Energy >= 100) { EnergyAt = now; return; }
        var recovered = (int)Math.Min(100, Math.Floor((now - EnergyAt).TotalMinutes / Hull.RecoveryMinutes));
        if (recovered == 0) return;
        Energy = Math.Min(100, Energy + recovered);
        EnergyAt = Energy == 100 ? now : EnergyAt.AddMinutes(recovered * Hull.RecoveryMinutes);
    }

    public void Jump(Universe universe, int destination, DateTimeOffset now)
    {
        CombatRules.RequireOperational(this);
        if (Landed) throw new GameRuleException("ship_landed", "Launch from the planet before jumping to another sector.");
        RecoverEnergy(now);
        if (!universe.GetSector(Sector).Neighbors.Contains(destination))
            throw new GameRuleException("not_connected", "You can only jump to a connected sector.");
        if (Energy < Hull.JumpEnergy) throw new GameRuleException("no_energy", $"This ship needs {Hull.JumpEnergy} travel energy per jump. One energy returns every {Hull.RecoveryMinutes} minutes.");
        Sector = destination;
        Vessel.Decloak(now); Vessel.DockedUntil = null;
        Energy -= Hull.JumpEnergy;
        Discovered.Add(destination);
        AddEvent(now, $"Jump complete. Arrived in sector {destination}: {universe.GetSector(destination).Name}.");
    }

    public void Land(Universe universe, DateTimeOffset now)
    {
        CombatRules.RequireOperational(this);
        var planet = universe.GetSector(Sector).Planet
            ?? throw new GameRuleException("no_planet", "There is no planet to land on in this sector.");
        if (Landed) throw new GameRuleException("already_landed", "Your ship is already on the planet.");
        Landed = true;
        Vessel.Decloak(now);
        if (Sector == 1) TutorialFlags |= 1;
        AddEvent(now, $"Landed on {planet.Name}. Planetary exchange access available.");
    }

    public void Launch(Universe universe, DateTimeOffset now)
    {
        CombatRules.RequireOperational(this);
        if (!Landed) throw new GameRuleException("already_in_space", "Your ship is already in space.");
        var planet = universe.GetSector(Sector).Planet
            ?? throw new GameRuleException("no_planet", "There is no planet in this sector.");
        Landed = false;
        Vessel.DockedUntil = null;
        AddEvent(now, $"Launched from {planet.Name}. Ready for a sector jump.");
    }

    public void RequireTradeAccess(Universe universe)
    {
        CombatRules.RequireOperational(this);
        if (!Landed || universe.GetSector(Sector).Planet is null)
            throw new GameRuleException("landing_required", "Land on the planet before beginning trade negotiations.");
    }

    public void AddEvent(DateTimeOffset now, string message)
    {
        var item = new PlayerEvent(now, message);
        Events.Add(item);
        PendingEvents.Add(item);
        if (Events.Count > 100) Events.RemoveRange(0, Events.Count - 100);
    }
}

public sealed record PlayerEvent(DateTimeOffset At, string Message);
