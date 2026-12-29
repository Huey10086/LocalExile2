using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// The Hallowed Monarch. An opt-in item skill uses the existing nested gem, panel and targeted
// use path. No link-specific action or buff payload is sent. The command shares the same checks.
// Presence approximates range. Grace, cost, damage and defence come from the gem.
public sealed partial class InstanceSessionPoe2
{
    private const string Holyflame = "HolyflameLinkPlayer";
    private const string RareLinkDuration = "link_skills_grant_random_linked_minion_rare_monster_mods_on_kill_centiseconds";
    private sealed class HolyLink(Minion target, double start)
    {
        public readonly Minion Target = target;
        public readonly double Start = start;
        public double Paid = start;
        public double? Away;
        public readonly Dictionary<string, (double Until, Poe2MonsterRarity.Mod Mod)> Mods = [];
    }

    private readonly Dictionary<uint, HolyLink> _holyLinks = [];
    private readonly double[] _holyDebt = new double[5];
    private int _holyLow, _holyHigh;
    private double _holyTaken = 1;

    private (Poe2Gems.Gem Gem, int Level)? HolyGrant()
    {
        const byte row = Poe2Equipment.HelmRow;
        if (_playerLife <= 0 || !HasGrant(row, Holyflame) || _gemTable.FindEffect(Holyflame) is not { } gem) return null;
        if (ModSkillOf(row) is { } nested && nested.Gem.Effect.Id == Holyflame)
            return (nested.Gem, nested.Level);
        var helm = Equipment[row].Items.First().Item;
        return (gem, EquippedLevel(gem, UsableLevel(gem, GrantedGemLevel(helm.ItemLevel))));
    }

    private bool HolyTarget(Minion m, double now) => m.Life > 0 && !m.OnlyCommanded && m.DiesAt is null
        && m.Spike is null && m.TotemRadius <= 0 && !Undamageable(m, now)
        && GemOf(m.SkillId)?.Gem.Is("MinionsAreUndamagable") != true;

    private bool HolyNear(Minion m, double now) => Distance(MinionCell(m, now), Walk.Look(now)) <= PresenceCells();

    private IReadOnlyList<byte[]>? UseHolyflame(UseSkillPoe2 use, double now)
    {
        if (use.SkillId != ModSkillId(Poe2Equipment.HelmRow) ||
            ModSkillGem(use.SkillId) is not { } grant || grant.Gem.Effect.Id != Holyflame) return null;
        if (_playerLife <= 0 || LeavingTo is not null || _area?.Town == true || PlayerStunBlocks(now)
            || !Untried.Contains(Holyflame) || ItemSkillWithheld(Holyflame) || GemUnusable(use.SkillId, now)
            || InstanceHeldPoe2.IsContinuation(use) || use.TargetId is not uint id) return [];
        return BeginHolyLink(id, grant.Gem, grant.Level, now);
    }

    private IReadOnlyList<byte[]> HolyCommand(string arg, double now)
    {
        static byte[][] Say(string text) => [InstanceShopPoe2.ChatLine(text)];
        if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _holyLinks.Clear();
            return Say("Holyflame links removed.");
        }
        if (HolyGrant() is not { } own) return Say("Equip The Hallowed Monarch to use Holyflame Link.");
        if (arg.Length == 0)
        {
            var eligible = ActiveMinions(now).Where(m => HolyTarget(m, now) && HolyNear(m, now)).Take(12)
                .Select(m => $"{m.Id} {m.Monster.VarietyId.Split('/').Last()}{(_holyLinks.ContainsKey(m.Id) ? " *" : "")}");
            return Say("/holyflame <id> or /holyflame off. Nearby: " + string.Join(", ", eligible.DefaultIfEmpty("none")));
        }
        return uint.TryParse(arg, out uint id) ? BeginHolyLink(id, own.Gem, own.Level, now) : Say("Choose an id with /holyflame.");
    }

    private IReadOnlyList<byte[]> BeginHolyLink(uint id, Poe2Gems.Gem gem, int level, double now)
    {
        static byte[][] Say(string text) => [InstanceShopPoe2.ChatLine(text)];
        if (LeavingTo is not null || _area?.Town == true || _playerLife <= 0) return Say("Cannot link here.");
        if (ActiveMinions(now).FirstOrDefault(m => m.Id == id) is not { } target
            || !HolyTarget(target, now) || !HolyNear(target, now)) return Say("Choose a nearby damageable minion with /holyflame.");
        if (_holyLinks.ContainsKey(id)) return Say("Already linked.");
        if (_holyLinks.Values.Any(l => l.Start > now) || PlayerStunBlocks(now)) return Say("Cannot link yet.");
        _holyLinks[id] = new(target, now + gem.Effect.CastMs / 1000.0);
        return Say($"Linking {id} with Holyflame level {level}.");
    }

    private void HolyTick(double now, List<byte[]> sent)
    {
        if (_holyLinks.Count == 0) return;
        if (HolyGrant() is not { } own || own.Gem.At(own.Level)?.Combat is not { } combat || own.Gem.Effect.Sets is not [var set, ..])
        {
            _holyLinks.Clear();
            return;
        }
        int Value(string stat) => combat.Sets is [var row, ..] ? row.Stats.GetValueOrDefault(stat, combat.Stat(stat)) : combat.Stat(stat);
        int life = _maximumLife * set.Stats.GetValueOrDefault("flame_link_added_fire_attack_damage_from_life_%") / 100;
        _holyLow = life + Value("flame_link_minimum_fire_attack_damage");
        _holyHigh = life + Value("flame_link_maximum_fire_attack_damage");
        _holyTaken = Math.Max(0, 1 + Value("flame_link_minions_take_damage_+%_final") / 100.0);
        double grace = set.Stats.GetValueOrDefault("link_grace_period_ms_override") / 1000.0;
        var stats = PassiveStatBag();
        var granted = ModSkillGem(ModSkillId(Poe2Equipment.HelmRow));
        var supports = granted is { } g && g.Gem.Effect.Id == Holyflame ? SupportsOf(g.Slot) : null;
        var rate = ChannelCostPoe2.Of(own.Gem, own.Level, SupportsPoe2.Modifiers(own.Gem, supports, stats),
            stats, (_maximumMana, _maximumLife, _maximumEnergyShield));
        foreach (var link in _holyLinks.Values.ToArray())
        {
            var m = link.Target;
            if (HolyNear(m, now)) link.Away = null;
            else link.Away ??= now;
            if (m.Life <= 0 || m.DiesAt is not null || FindMinion(m.Id) != m || link.Away + grace <= now)
            {
                _holyLinks.Remove(m.Id);
                continue;
            }
            foreach (var key in link.Mods.Where(p => p.Value.Until <= now).Select(p => p.Key).ToList()) link.Mods.Remove(key);
            if (link.Paid >= now) continue;
            double seconds = now - link.Paid;
            link.Paid = now;
            int[] amounts = [rate.Mana, rate.Life, rate.EnergyShield, rate.Rage, rate.Ward];
            int[] there = [_playerMana, _playerLife - 1, _playerEnergyShield, _rage, _playerWard];
            int[] due = [.. amounts.Select((a, k) => (int)(_holyDebt[k] + a * seconds / 60 + 1e-9))];
            if (due.Where((d, k) => d > there[k]).Any())
            {
                _holyLinks.Remove(m.Id);
                sent.Add(InstanceShopPoe2.ChatLine($"Holyflame link to {m.Id} ended: insufficient resources."));
                continue;
            }
            for (int k = 0; k < due.Length; k++) _holyDebt[k] += amounts[k] * seconds / 60 - due[k];
            TakeRunning(ModSkillId(Poe2Equipment.HelmRow), due, now, sent);
        }
    }

    private bool HolyLinked(Minion m, double now) =>
        _holyLinks.TryGetValue(m.Id, out var link) && link.Target == m && now >= link.Start && m.Life > 0 && _playerLife > 0;

    private DamagePoe2 HolyAttack(Minion m, double now) => HolyLinked(m, now) && !CastsSpells(m)
        ? new(0, _random.Next(_holyLow, _holyHigh + 1), 0, 0, 0) : default;

    private void HolyRare(int i, double now)
    {
        if (_holyLinks.Count == 0 || _hitBy is not null || _monsters[i].Object.Rarity != MonsterRarity.Rare
            || _monsters[i].Rolled?.Affixes is not { Count: > 0 } mods || PassiveStat(RareLinkDuration) is not (> 0 and var duration)) return;
        var choices = _holyLinks.Values.Where(l => HolyLinked(l.Target, now)).ToArray();
        if (choices.Length == 0) return;
        var chosen = choices[ChargeRandom.Next(choices.Length)];
        foreach (var mod in mods)
            if (mod.AuraBuff is null || mod.AuraAllies) chosen.Mods[mod.Id] = (now + duration / 100.0, mod);
    }

    // Only transfer the affixes the minion can actually use. Never put them on the player.
    private int InheritedHitStat(Minion m, double now, string id) =>
        TamedHitStat(m, id) + HolyRareStat(m, now, id);

    private int HolyRareStat(Minion m, double now, string id)
    {
        if (!HolyLinked(m, now)) return 0;
        int total = 0;
        foreach (var active in _holyLinks[m.Id].Mods.Values)
            if (active.Until > now)
                foreach (var stat in active.Mod.Stats)
                    if (stat.Stat == id) total += stat.Min;
        return total;
    }

    private int AllyAreaModifier(Minion m, double now) =>
        TamedArea(m) + HolyRareStat(m, now, "rare_monster_mod_area_of_effect_+%_final");

    // Use the same distance ramp as the wild monster (Flown). A chain or fork
    // continues the distance already travelled, it does not start over at zero.
    private int HolyFarShot(Minion m, double now, double cells)
    {
        int most = HolyRareStat(m, now, "projectile_damage_+%_max_as_distance_travelled_increases");
        return most == 0 ? 0 : (int)Math.Round(most * Math.Clamp((cells / AreaCells(10) - FarShotFrom) / (FarShotTo - FarShotFrom), 0, 1));
    }

    private DamagePoe2 HolyRareDamage(Minion m, DamagePoe2 parts, double now)
    {
        if (!HolyLinked(m, now) || _holyLinks[m.Id].Mods.Count == 0) return parts;
        int Stat(string id) => HolyRareStat(m, now, id);
        double Gain(string type) => parts.Total * Stat($"non_skill_base_all_damage_%_to_gain_as_{type}") / 100;
        return new(parts.Physical * (1 + Stat("physical_damage_+%") / 100.0), parts.Fire + Gain("fire"),
            parts.Cold + Gain("cold"), parts.Lightning + Gain("lightning"), parts.Chaos + Gain("chaos"));
    }
}
