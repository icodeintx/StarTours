namespace StarTours.Domain;

public sealed class VesselState
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long Bank { get; set; }
    public int Fighters { get; set; }
    public int Marines { get; set; }
    public int Shields { get; set; }
    public int Armor { get; set; }
    public int Sensors { get; set; }
    public int Cloak { get; set; }
    public int CloakCharge { get; set; }
    public int CloakElapsedSeconds { get; set; }
    public DateTimeOffset? CloakedAt { get; set; }
    public int Integrity { get; set; } = 100;
    public bool Destroyed { get; set; }
    public string Order { get; set; } = "retreat";
    public int RetreatAt { get; set; } = 30;
    public DateTimeOffset ProtectionUntil { get; set; }
    public DateTimeOffset? RecoveryUntil { get; set; }
    public DateTimeOffset? DockedUntil { get; set; }
    public DateTimeOffset? LastAttackAt { get; set; }
    public DateTimeOffset? LastRaidAt { get; set; }
    public Dictionary<string, ScanContact> Scans { get; set; } = [];
    public int Slots => Shields + Armor + Sensors + Cloak;
    private int ChargeSecondsAt(DateTimeOffset now) => Math.Max(0, CloakCharge * 900 - CloakElapsedSeconds -
        (CloakedAt is { } since ? (int)Math.Min(100_000, Math.Max(0, (now - since).TotalSeconds)) : 0));
    public int ChargeAt(DateTimeOffset now) => (ChargeSecondsAt(now) + 899) / 900;
    public bool IsCloaked(DateTimeOffset now) => Cloak > 0 && CloakedAt is not null && ChargeAt(now) > 0 && !Destroyed;
    public void Decloak(DateTimeOffset now) { var seconds = ChargeSecondsAt(now); CloakCharge = (seconds + 899) / 900; CloakElapsedSeconds = CloakCharge * 900 - seconds; CloakedAt = null; }
    public bool Protected(DateTimeOffset now) => ProtectionUntil > now || RecoveryUntil > now || DockedUntil > now;
}

public sealed record ScanContact(Guid VesselId, int Sector, DateTimeOffset Until, bool Detected);
public sealed record MilitaryItem(string Id, string Name, long Price, string Description);

public static class MilitaryCatalog
{
    public static IReadOnlyList<MilitaryItem> All { get; } = Array.AsReadOnly<MilitaryItem>([
        new("fighters", "Fighters", 150, "Attack squadrons and automatic ship defense."),
        new("marines", "Marines", 100, "Boarding troops and resistance to cargo capture."),
        new("shields", "Shield generator level", 4_000, "Reduces incoming damage. Uses one equipment slot per level; maximum level 3."),
        new("armor", "Armor reinforcement level", 3_000, "Protects hull integrity. Uses one equipment slot per level; maximum level 3."),
        new("sensors", "Sensor array level", 5_000, "Improves detection of cloaked ships. Uses one equipment slot per level; maximum level 3."),
        new("cloak", "Cloaking device level", 8_000, "Conceals a stationary ship; larger hulls are harder to hide. One slot per level; maximum level 3."),
        new("charge", "Cloak power cell", 50, "Each cell supplies 15 minutes of concealment. Maximum reserve 96 cells (24 hours)."),
        new("repair", "Hull repair point", 40, "Restores one percent of hull integrity at Terra.")
    ]);

    public static MilitaryItem Get(string id) => All.FirstOrDefault(i => i.Id == id)
        ?? throw new GameRuleException("unknown_equipment", "Choose an item from Terra's outfitter.");

    public static bool Fits(Player player, ShipHull hull) => player.Vessel.Fighters <= hull.FighterCapacity &&
        player.Vessel.Marines <= hull.MarineCapacity && player.Vessel.Slots <= hull.EquipmentSlots;
}

public static class CombatRules
{
    public static void RequireOperational(Player player)
    {
        if (player.Vessel.Destroyed) throw new GameRuleException("ship_destroyed", "Your ship was destroyed. Commission a replacement at Terra.");
    }

    public static bool Detects(Player observer, Player target, DateTimeOffset now, bool active, int roll)
    {
        if (!target.Vessel.IsCloaked(now)) return true;
        var chance = Math.Clamp(12 + target.Hull.Signature * 5 + observer.Vessel.Sensors * 15 - target.Vessel.Cloak * 18 + (active ? 20 : 0), 3, 90);
        return roll < chance;
    }

    // One server-side encounter; disconnecting cannot interrupt its settlement.
    public static string Resolve(Player attacker, Player defender, Universe universe, DateTimeOffset now, int attackRoll, int defenseRoll)
    {
        attacker.Vessel.Decloak(now); defender.Vessel.Decloak(now);
        var a = attacker.Vessel; var d = defender.Vessel;
        var attack = Math.Max(1, a.Fighters * (80 + attackRoll % 41) / 100);
        var defense = Math.Max(1, d.Fighters * (80 + defenseRoll % 41) / 100);
        var damage = Math.Clamp(attack * 65 / Math.Max(5, defense + d.Shields * 12 + d.Armor * 10), 3, 100);
        var returnDamage = d.Fighters == 0 ? 0 : Math.Clamp(defense * 45 / Math.Max(5, attack + a.Shields * 12 + a.Armor * 10), 2, 100);
        var lostAttackers = Math.Min(a.Fighters, Math.Max(d.Fighters > 0 ? 1 : 0, defense / 3));
        var lostDefenders = Math.Min(d.Fighters, Math.Max(1, attack / 2));
        a.Fighters -= lostAttackers; d.Fighters -= lostDefenders;
        a.Integrity = Math.Max(0, a.Integrity - returnDamage);
        d.Integrity = Math.Max(0, d.Integrity - damage);
        var surrendered = d.Order == "surrender";
        var retreated = !surrendered && d.Order == "retreat" && d.Integrity <= d.RetreatAt && defender.Energy >= defender.Hull.JumpEnergy;
        if (retreated)
        {
            defender.Sector = universe.GetSector(defender.Sector).Neighbors[0];
            defender.Discovered.Add(defender.Sector); defender.Energy -= defender.Hull.JumpEnergy;
            d.Integrity = Math.Max(1, d.Integrity);
        }
        var boarding = !retreated && (surrendered || attack > defense) && a.Integrity > 0 && a.Marines > d.Marines;
        var loot = 0; long credits = 0;
        if (boarding)
        {
            var percentage = 15 + attackRoll % 26;
            foreach (var commodity in defender.Cargo.Keys.Order(StringComparer.Ordinal).ToArray())
            {
                var loss = defender.Cargo[commodity] * percentage / 100;
                var taken = Math.Min(loss, attacker.Capacity - attacker.UsedHolds);
                defender.Cargo[commodity] -= loss;
                if (defender.Cargo[commodity] == 0) defender.Cargo.Remove(commodity);
                if (taken > 0) attacker.Cargo[commodity] = attacker.Cargo.GetValueOrDefault(commodity) + taken;
                loot += taken;
            }
            credits = defender.Credits / 10;
            defender.Credits -= credits; attacker.Credits = checked(attacker.Credits + credits);
            var casualties = Math.Min(d.Marines, Math.Max(1, a.Marines / 4));
            a.Marines = Math.Max(0, a.Marines - d.Marines / 4); d.Marines -= casualties;
            if (d.Shields > 0 && damage >= 40) d.Shields--;
        }
        if (surrendered) d.Integrity = Math.Max(1, d.Integrity);
        if (a.Integrity == 0) Destroy(attacker, now);
        if (d.Integrity == 0) Destroy(defender, now);
        a.LastAttackAt = now;
        d.RecoveryUntil = now.AddMinutes(15);
        var result = $"Battle: lost {lostAttackers} fighters; target lost {lostDefenders}. Recovered {loot} cargo and {credits:N0} CR. " +
            (d.Destroyed ? "Target destroyed." : retreated ? "Target retreated." : surrendered ? "Target surrendered cargo." : "Target survived.") +
            (a.Destroyed ? " Your ship was destroyed." : $" Your hull: {a.Integrity}%.");
        attacker.AddEvent(now, result);
        defender.AddEvent(now, $"Attacked by {attacker.ShipName}. Lost {lostDefenders} fighters, {credits:N0} CR, and cargo. " +
            (d.Destroyed ? "Ship destroyed; bank deposits are safe." : retreated ? "Automatic retreat completed." : $"Hull: {d.Integrity}%."));
        return result;
    }

    public static void Destroy(Player player, DateTimeOffset now)
    {
        var v = player.Vessel;
        v.LastAttackAt = now; v.Destroyed = true; v.Integrity = 0; v.Fighters = v.Marines = v.Shields = v.Armor = v.Sensors = v.Cloak = v.CloakCharge = 0;
        v.CloakedAt = null; v.DockedUntil = null;
        player.Cargo.Clear(); player.Credits = 0; player.Sector = 1; player.Landed = true;
        player.AddEvent(now, "Escape pod recovered at Terra. Commission a replacement ship; your bank account and discoveries remain.");
    }
}
