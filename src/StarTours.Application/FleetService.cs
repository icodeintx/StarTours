using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarTours.Domain;

namespace StarTours.Application;

public sealed record FleetRequest(Guid GameId, Guid RequestId, string Action, int Sector, Guid VesselId,
    string Item = "", long Quantity = 0, string Target = "", string Order = "retreat", int RetreatAt = 30);
public sealed record ShipContact(string Id, Guid VesselId, string Name, string Hull, string Threat, bool Npc, bool Protected);
public sealed record FleetView(Guid GameId, Guid VesselId, int Sector, long Bank, long Credits, int Fighters, int Marines,
    int Shields, int Armor, int Sensors, int Cloak, int Charge, bool Cloaked, int Integrity, bool Destroyed,
    string Order, int RetreatAt, DateTimeOffset? ProtectionUntil, DateTimeOffset? RecoveryUntil, DateTimeOffset? DockedUntil,
    int FighterCapacity, int MarineCapacity, int Slots, int MaximumSlots, int Signature, bool AtTerra,
    IReadOnlyList<MilitaryItem> Items, ShipContact[] Contacts);

public sealed class FleetService(IGameStore store, TimeProvider clock)
{
    public Task<FleetView> State(CancellationToken ct = default) => store.Read(g => View(g, clock.GetUtcNow()), ct);
    private static int PassiveRoll(GameDocument g, Player target, DateTimeOffset now) =>
        SHA256.HashData(Encoding.UTF8.GetBytes($"{g.Universe.Id}:{g.Player.Vessel.Id}:{target.Vessel.Id}:{now.ToUnixTimeSeconds() / 300}"))[0] % 100;
    public static bool Visible(GameDocument game, string id, Player target, DateTimeOffset now) =>
        !target.Vessel.Destroyed && target.Sector == game.Player.Sector &&
        (target.Vessel.IsCloaked(now)
            ? game.Player.Vessel.Scans.TryGetValue(id, out var scan) && scan.VesselId == target.Vessel.Id && scan.Sector == target.Sector && scan.Until > now
                ? scan.Detected : CombatRules.Detects(game.Player, target, now, false, PassiveRoll(game, target, now))
            : true);

    public static FleetView View(GameDocument g, DateTimeOffset now)
    {
        var p = g.Player; var v = p.Vessel;
        var contacts = g.Contacts.Where(c => Visible(g, c.Key, c.Value, now)).Select(c =>
        {
            var other = c.Value;
            var ratio = (double)(other.Vessel.Fighters + other.Vessel.Shields * 10 + 1) / (v.Fighters + v.Shields * 10 + 1);
            return new ShipContact(c.Key, other.Vessel.Id, other.ShipName.Length > 0 ? other.ShipName : "Unnamed vessel", other.Hull.Name,
                ratio > 1.8 ? "Formidable" : ratio > .7 ? "Uncertain" : "Lighter defenses", c.Key.StartsWith("npc:", StringComparison.Ordinal), other.Vessel.Protected(now));
        }).ToArray();
        return new(g.Universe.Id, v.Id, p.Sector, v.Bank, p.Credits, v.Fighters, v.Marines, v.Shields, v.Armor, v.Sensors,
            v.Cloak, v.ChargeAt(now), v.IsCloaked(now), v.Integrity, v.Destroyed, v.Order, v.RetreatAt,
            v.ProtectionUntil > now ? v.ProtectionUntil : null, v.RecoveryUntil > now ? v.RecoveryUntil : null,
            v.DockedUntil > now ? v.DockedUntil : null, p.Hull.FighterCapacity, p.Hull.MarineCapacity, v.Slots,
            p.Hull.EquipmentSlots, p.Hull.Signature, p.Landed && p.Sector == 1, MilitaryCatalog.All, contacts);
    }

    public Task<FleetView> Execute(FleetRequest request, CancellationToken ct = default) => store.Update(g =>
    {
        var now = clock.GetUtcNow(); var p = g.Player; var v = p.Vessel;
        if (g.Universe.Id != request.GameId) throw new GameRuleException("game_changed", "A new universe has begun. Refresh your ship.");
        if (request.RequestId == Guid.Empty) throw new GameRuleException("invalid_request", "A request ID is required.");
        var fingerprint = JsonSerializer.Serialize(request with { RequestId = Guid.Empty });
        if (g.CommandReceipts.TryGetValue(request.RequestId, out var receipt))
        {
            if (receipt.Action != "fleet" || receipt.Fingerprint != fingerprint) throw new GameRuleException("request_reused", "That request ID belongs to another order.");
            return View(g, now);
        }
        if (g.CommandReceipts.Count >= 50_000) throw new GameRuleException("receipt_limit", "This game's command limit has been reached.");
        if (p.Sector != request.Sector || v.Id != request.VesselId) throw new GameRuleException("ship_changed", "Your ship or location changed. Refresh before ordering.");
        if (request.Action != "replace") CombatRules.RequireOperational(p);
        p.RecoverEnergy(now);
        switch (request.Action)
        {
            case "deposit":
            case "withdraw":
                Terra(p); Amount(request.Quantity);
                if (request.Action == "deposit") { Pay(p, request.Quantity); v.Bank = checked(v.Bank + request.Quantity); }
                else { if (v.Bank < request.Quantity) throw new GameRuleException("insufficient_bank", "Your bank balance is too low."); v.Bank -= request.Quantity; p.Credits = checked(p.Credits + request.Quantity); }
                p.AddEvent(now, $"Terra bank: {request.Action} {request.Quantity:N0} CR."); break;
            case "buy":
                Terra(p); Amount(request.Quantity);
                var item = MilitaryCatalog.Get(request.Item);
                var q = checked((int)request.Quantity);
                switch (item.Id)
                {
                    case "fighters": Limit(v.Fighters, q, p.Hull.FighterCapacity); break;
                    case "marines": Limit(v.Marines, q, p.Hull.MarineCapacity); break;
                    case "charge": if (v.Cloak == 0) throw new GameRuleException("cloak_required", "Install a cloaking device first."); Limit(v.ChargeAt(now), q, 96); break;
                    case "repair": if (q > 100 - v.Integrity) throw new GameRuleException("repair_limit", "Choose only the hull repairs you need."); break;
                    default:
                        var current = item.Id switch { "shields" => v.Shields, "armor" => v.Armor, "sensors" => v.Sensors, _ => v.Cloak };
                        Limit(current, q, 3); Limit(v.Slots, q, p.Hull.EquipmentSlots); break;
                }
                Pay(p, checked(item.Price * q)); v.Decloak(now);
                switch (item.Id)
                {
                    case "fighters": v.Fighters += q; break; case "marines": v.Marines += q; break;
                    case "shields": v.Shields += q; break; case "armor": v.Armor += q; break;
                    case "sensors": v.Sensors += q; break; case "cloak": v.Cloak += q; break;
                    case "charge": v.CloakCharge += q; break; case "repair": v.Integrity += q; break;
                }
                p.AddEvent(now, $"Terra outfitter: purchased {q} {item.Name} for {item.Price * q:N0} CR."); break;
            case "orders":
                if (request.Order is not ("hold" or "retreat" or "surrender") || request.RetreatAt is < 10 or > 90)
                    throw new GameRuleException("invalid_orders", "Choose hold, retreat, or surrender and a retreat threshold from 10 to 90 percent.");
                v.Order = request.Order; v.RetreatAt = request.RetreatAt; break;
            case "cloak":
                if (p.Landed || v.Cloak == 0 || v.ChargeAt(now) == 0) throw new GameRuleException("cloak_unavailable", "Launch with a cloaking device and power cells before cloaking.");
                v.Decloak(now); v.CloakedAt = now; break;
            case "decloak": v.Decloak(now); break;
            case "dock":
                Terra(p); if (request.Quantity is < 1 or > 7) throw new GameRuleException("invalid_docking", "Choose one to seven days of safe docking.");
                if (v.DockedUntil > now) throw new GameRuleException("already_docked", "Safe docking is already active. Launch to end it.");
                Pay(p, checked(request.Quantity * DockPrice(p.Hull))); v.DockedUntil = now.AddDays(request.Quantity);
                p.AddEvent(now, $"Terra safe docking reserved until {v.DockedUntil:O}. Launching ends the reservation."); break;
            case "scan":
                Space(p); SpendEnergy(p, 2);
                foreach (var pair in g.Contacts.Where(c => c.Value.Sector == p.Sector && !c.Value.Vessel.Destroyed))
                {
                    if (v.Scans.TryGetValue(pair.Key, out var existing) && existing.Until > now && existing.Sector == p.Sector && existing.VesselId == pair.Value.Vessel.Id) continue;
                    v.Scans[pair.Key] = new(pair.Value.Vessel.Id, p.Sector, now.AddMinutes(5), Visible(g, pair.Key, pair.Value, now) || CombatRules.Detects(p, pair.Value, now, true, RandomNumberGenerator.GetInt32(100)));
                    pair.Value.AddEvent(now, "An active sensor sweep was detected in your sector."); g.ChangedContacts.Add(pair.Key);
                }
                foreach (var key in v.Scans.Where(s => s.Value.Until <= now).Select(s => s.Key).ToArray()) v.Scans.Remove(key);
                p.AddEvent(now, "Active sensor sweep complete. Detection results remain stable for five minutes."); break;
            case "attack":
                Space(p);
                if (v.Fighters == 0) throw new GameRuleException("fighters_required", "Buy fighters at Terra before initiating combat.");
                if (v.LastAttackAt > now.AddSeconds(-30)) throw new GameRuleException("attack_cooldown", "Weapons are cooling down. Wait 30 seconds.");
                if (!g.Contacts.TryGetValue(request.Target, out var target) || !Visible(g, request.Target, target, now)) throw new GameRuleException("target_missing", "That ship is no longer detected in your sector.");
                if (request.Item != target.Vessel.Id.ToString()) throw new GameRuleException("target_changed", "The target ship changed. Scan again.");
                if (target.Vessel.Protected(now)) throw new GameRuleException("target_protected", "That captain has temporary protection or safe docking.");
                SpendEnergy(p, 5); target.RecoverEnergy(now);
                v.ProtectionUntil = now; v.RecoveryUntil = null; v.DockedUntil = null;
                CombatRules.Resolve(p, target, g.Universe, now, RandomNumberGenerator.GetInt32(100), RandomNumberGenerator.GetInt32(100));
                g.ChangedContacts.Add(request.Target); break;
            case "replace":
                Terra(p);
                if (!v.Destroyed) throw new GameRuleException("replacement_unavailable", "Your ship is still operational.");
                // A bank reserve funds rebuilding; a broke captain receives one basic recovery package per loss.
                var funds = v.Bank; var cost = ShipCatalog.Get("courier").Price;
                if (funds >= cost) { funds -= cost; p.Credits = 0; } else p.Credits = 1_000;
                p.Vessel = new() { Bank = funds, ProtectionUntil = now.AddHours(2) };
                p.HullId = "courier"; p.Capacity = 20; p.Energy = 100; p.EnergyAt = now; p.ShipName = ""; p.ShipNameAssigned = false;
                p.AddEvent(now, funds == v.Bank ? "Emergency Courier commissioned with 1,000 CR working capital. Register its permanent name." : "Replacement Courier commissioned from bank reserves. Register its permanent name."); break;
            default: throw new GameRuleException("invalid_action", "Choose a fleet action.");
        }
        g.CommandReceipts.Add(request.RequestId, new(p.Sector, "fleet", fingerprint));
        return View(g, now);
    }, ct);

    public static long DockPrice(ShipHull hull) => 100 + hull.StartingHolds * 5L;
    private static void Terra(Player p) { if (!p.Landed || p.Sector != 1) throw new GameRuleException("terra_required", "Land on Terra for banking, military supplies, repairs, or safe docking."); }
    private static void Space(Player p) { if (p.Landed) throw new GameRuleException("ship_landed", "Launch before scanning or attacking."); }
    private static void Amount(long q) { if (q is < 1 or > 1_000_000_000) throw new GameRuleException("invalid_quantity", "Choose a positive whole quantity up to 1,000,000,000."); }
    private static void Pay(Player p, long cost) { if (p.Credits < cost) throw new GameRuleException("insufficient_credits", "You do not have enough carried credits."); p.Credits -= cost; }
    private static void Limit(int current, int q, int maximum) { if (current + (long)q > maximum) throw new GameRuleException("equipment_limit", "That order exceeds this ship's capacity."); }
    private static void SpendEnergy(Player p, int amount) { if (p.Energy < amount) throw new GameRuleException("no_energy", $"This action needs {amount} energy. Automatic defense still works without energy."); p.Energy -= amount; }

    public static bool Raid(GameDocument g, DateTimeOffset now)
    {
        var p = g.Player; var v = p.Vessel;
        if (p.Sector == 1 || v.Destroyed || v.Protected(now) || v.LastRaidAt > now.AddMinutes(-30)) return false;
        var raider = g.Contacts.FirstOrDefault(c => c.Key.StartsWith("npc:pirate:", StringComparison.Ordinal) && c.Value.Sector == p.Sector && !c.Value.Vessel.Destroyed && c.Value.Vessel.Fighters > 0 && !c.Value.Vessel.Protected(now));
        if (raider.Value is null) return false;
        v.LastRaidAt = now;
        if (!CombatRules.Detects(raider.Value, p, now, true, RandomNumberGenerator.GetInt32(100))) return true;
        p.RecoverEnergy(now); raider.Value.RecoverEnergy(now);
        CombatRules.Resolve(raider.Value, p, g.Universe, now, RandomNumberGenerator.GetInt32(100), RandomNumberGenerator.GetInt32(100));
        g.ChangedContacts.Add(raider.Key); return true;
    }
}
