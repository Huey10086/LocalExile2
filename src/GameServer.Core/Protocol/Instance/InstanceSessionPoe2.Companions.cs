using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Companions: "a type of Reviving Minion", so summoning, spirit and reviving are the persistent minions'
/// (InstanceSessionPoe2.MinionSkills.cs). Here: how many there may be, the packs, and the player's companion stats.</summary>
public sealed partial class InstanceSessionPoe2
{
    private const string CreatesCompanion = "CreatesCompanion";

    // The client's stats of the companions that are out; nothing in it works them out.
    private static uint ActiveCompanionsKey => Poe2Build.Stat(0x5463);
    private static readonly (string Stat, uint Size, uint Count)[] PackKeys =
        [("skill_wolf_pack_size", Poe2Build.Stat(0x56c9), Poe2Build.Stat(0x56cb)), ("skill_hyena_cackle_size", Poe2Build.Stat(0x5f5c), Poe2Build.Stat(0x5f5d)), ("skill_werewolf_pack_size", Poe2Build.Stat(0x6ea0), Poe2Build.Stat(0x6ea1))];

    /// <summary>How many companions a pack skill keeps out, 0 for another skill. A pack costs its Spirit once and counts as one.</summary>
    public static int PackSize(Poe2Gems.Combat combat) =>
        PackKeys.Sum(p => PackSize(combat, p.Stat));

    // It grows with the level, so it is in the level's stat set.
    private static int PackSize(Poe2Gems.Combat combat, string stat) => combat.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0;

    /// <summary>The client's virtual_gameplay_max_companions_allowed (0x1427b2d80). Client 1.0.1 has no can_have_unlimited_pack_companions
    /// any more (Poe2Build.StatsGone101): Packleader's own stat says "any number of different Packs" too, and only packs pass it.</summary>
    public static int MaximumCompanions(IReadOnlyDictionary<string, int> stats) => !Poe2PassiveStats.Enabled ? 1
        : stats.GetValueOrDefault("can_have_unlimited_companions") != 0 || stats.GetValueOrDefault("can_have_unlimited_pack_companions") != 0
            || stats.GetValueOrDefault("you_have_packleader_buff") != 0 ? 100
        : stats.GetValueOrDefault("can_have_2_companions") != 0 || Poe2PassiveStats.Has(stats, Poe2PassiveStats.TrustedKinship) ? 2 : 1;

    private static bool CountsAsCompanion(Poe2Gems.Gem gem) => gem.Effect.Is(CreatesCompanion) && gem.Effect.Id != Poe2SkillKinds.WildProtector;

    private static bool IsPack(Poe2Gems.Gem gem) => gem.At(1)?.Combat is { } combat && PackSize(combat) > 0;

    // Whether there is no room for this slot's companion beside the others that are on: the limit, or one of the same type (every text
    // that raises the limit says "of different types"; that the type is the skill's monster is ours).
    private bool CompanionsFull(byte slot, Poe2Gems.Gem gem, bool onlyBefore = false)
    {
        if (gem.Effect.Is(CreatesCompanion) && Packleader && !IsPack(gem)) return true;     // InstanceSessionPoe2.Packleader.cs
        if (!CountsAsCompanion(gem)) return false;
        // "Can have up to one Unique Tamed Beast summoned".
        if (gem.Effect.Id == TamedBeastEffect && TamedUnique(slot) && _activePersistent.Any(a => a.Key != slot && (!onlyBefore || a.Key < slot)
            && GemOf(a.Value.SkillId)?.Gem.Effect.Id == TamedBeastEffect && TamedUnique(a.Key))) return true;
        var others = _activePersistent.Where(a => a.Key != slot && (!onlyBefore || a.Key < slot))
            .Select(a => SkillKind(a.Value.SkillId)).Where(k => k is { } on && CountsAsCompanion(on.Gem)).Select(k => k!.Value.Info.Variety).ToList();
        return others.Count >= MaximumCompanions(PassiveStatBag()) || others.Contains(gem.Effect.Id == TamedBeastEffect ? TamedIn(slot)?.Id : Poe2SkillKinds.Of(gem.Effect.Id)?.Variety);
    }

    /// <summary>A stat of the player's for its companions; 0 for another minion.</summary>
    private int CompanionStat(Minion m, string stat) => m.Companion && Poe2PassiveStats.Enabled ? PassiveStatBag().GetValueOrDefault(stat) : 0;

    private IEnumerable<Minion> CompanionsInPresence(double now) => _minions.Where(m => m is { Companion: true, Life: > 0 } && Distance(MinionCell(m, now), Walk.Look(now)) <= PresenceCells());

    private (uint Key, int Value)[] _companionsTold = [];

    // What the client's panel refuses a companion by ("Cannot summon more companions", virtual_gameplay_number_of_active_companions
    // 0x1427b2b50: all of them, less each pack's size, plus the packs). By the skills that are on, so one that waits to revive counts.
    private IEnumerable<byte[]> CompanionCountMessages()
    {
        if (!Poe2Build.Is100) yield break;
        int all = 0;
        var packs = PackKeys.ToDictionary(p => p.Stat, _ => (Size: 0, Count: 0));
        foreach (var active in _activePersistent.Values)
        {
            if (SkillKind(active.SkillId) is not { } k || !CountsAsCompanion(k.Gem)) continue;
            all += MinionCount(k.Combat);
            foreach (var (stat, _, _) in PackKeys)
                if (PackSize(k.Combat, stat) is > 0 and var size) packs[stat] = (size, packs[stat].Count + 1);
        }
        (uint, int)[] now = [(ActiveCompanionsKey, all), .. PackKeys.SelectMany(p => new[] { (p.Size, packs[p.Stat].Size), (p.Count, packs[p.Stat].Count) })];
        if (now.SequenceEqual(_companionsTold) || _companionsTold.Length == 0 && all == 0) yield break;
        _companionsTold = now;
        foreach (var m in InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, now)) yield return m;
    }

    // ---- what the player's stats do for a companion's damage ----

    // virtual_companion_damage_+% (0x1427d8fa0).
    private static int CompanionDamageSum(IReadOnlyDictionary<string, int> s) => S(s, "companion_damage_+%")
        + S(s, "companion_damage_+%_per_socketed_idol") * S(s, Poe2Spirit.SocketedIdols);

    // A companion's increased damage, on the i-th monster when there is one: one sum with the minions' own (their texts).
    private int CompanionDamageIncrease(Minion m, int i, double now) => !m.Companion || !Poe2PassiveStats.Enabled ? 0 : CompanionDamageSum(PassiveStatBag())
        + PerAttribute(m, "minion_1%_damage_+%_per_X_player_strength", sheet => sheet.Strength)
        + (i >= 0 && CompanionStat(m, "companion_damage_+%_vs_immobilised_enemies") is not 0 and var held && MonsterImmobilised(i, now) ? held : 0)
        + (i >= 0 && CompanionStat(m, "companions_you_control_gain_damage_+%_against_enemies_marked_by_you") is not 0 and var marked && MonsterMarked(i, now) ? marked : 0);

    private bool MonsterMarked(int i, double now) => DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Mark);

    // "Companions deal {0}% more Damage for each different type of dead Companion you have": those that wait to revive.
    private double CompanionDamageMore(Minion m) => (1 + UniqueTamedStat(m, "tame_beasts_unique_damage_+%_final") / 100.0) * DeadCompanionsMore(m);

    private double DeadCompanionsMore(Minion m) => CompanionStat(m, "companion_damage_+%_final_from_idol_per_different_dead_companion") is not 0 and var each
        ? 1 + each * _reviving.Select(dead => dead.SkillId).Where(id => SkillKind(id) is { } k && k.Gem.Effect.Is(CreatesCompanion)).Distinct().Count() / 100.0 : 1;

    // The weapon's damage after local modifiers. A weapon with only physical damage stores the total alone.
    private static (int Low, int High) SharedWeaponRange(Poe2Items.WeaponValues weapon, DamageType type) => weapon.DamageByType is not { } w
        ? type == DamageType.Physical ? (weapon.MinimumDamage, weapon.MaximumDamage) : (0, 0)
        : type switch
        {
            DamageType.Physical => (w.PhysicalMinimum, w.PhysicalMaximum),
            DamageType.Fire => (w.FireMinimum, w.FireMaximum),
            DamageType.Cold => (w.ColdMinimum, w.ColdMaximum),
            DamageType.Lightning => (w.LightningMinimum, w.LightningMaximum),
            _ => (w.ChaosMinimum, w.ChaosMaximum),
        };

    // The Mórrigan's Balance gives companions this share even outside the player's presence.
    private DamagePoe2 CompanionWeaponParts(Poe2Items.WeaponValues weapon, int percent) => DamagePoe2.From(type =>
    {
        var (low, high) = SharedWeaponRange(weapon, type);
        return high <= 0 ? 0 : _random.Next(low, Math.Max(low, high) + 1) * percent / 100.0;
    });

    // One roll of any random element per hit. Each percentage applies to the original amount, never to another gain.
    private DamagePoe2 CompanionGainPercents(Minion m, double now)
    {
        if (!m.Companion) return default;
        int chaos = CompanionStat(m, "companion_%_damage_as_chaos"), cold = CompanionStat(m, "companion_%_damage_as_cold"),
            random = CompanionStatInPresence(m, "companions_in_presence_non_skill_base_all_damage_%_to_gain_as_random_element", now);
        int fire = 0, lightning = 0;
        if (m.Tamed is { } beast)
        {
            fire += beast["non_skill_base_all_damage_%_to_gain_as_fire"]; cold += beast["non_skill_base_all_damage_%_to_gain_as_cold"];
            lightning += beast["non_skill_base_all_damage_%_to_gain_as_lightning"]; chaos += beast["non_skill_base_all_damage_%_to_gain_as_chaos"];
        }
        if (random != 0)
            switch (_random.Next(3))
            {
                case 0: fire += random; break;
                case 1: cold += random; break;
                default: lightning += random; break;
            }
        return new(0, fire, cold, lightning, chaos);
    }

    // Without typed combat the old single hit still needs each gain weighted by its target's resistance.
    private double CompanionGains(Minion m, int i, double now)
    {
        var gains = CompanionGainPercents(m, now);
        if (gains == default || MonsterTakenMore(i, m.Elements, now) is not (> 0 and var own)) return 1;
        double extra = gains.Chaos * MonsterTakenMore(i, Poe2SkillKinds.Element.Chaos, now) + gains.Cold * MonsterTakenMore(i, Poe2SkillKinds.Element.Cold, now)
            + gains.Fire * MonsterTakenMore(i, Poe2SkillKinds.Element.Fire, now) + gains.Lightning * MonsterTakenMore(i, Poe2SkillKinds.Element.Lightning, now);
        return 1 + extra / 100 / own;
    }

    private int CompanionStatInPresence(Minion m, string stat, double now) =>
        CompanionStat(m, stat) is not 0 and var value && CompanionsInPresence(now).Contains(m) ? value : 0;

    private bool IsWildProtector(Minion m) => GemOf(m.SkillId)?.Gem.Effect.Id == Poe2SkillKinds.WildProtector;

    // ---- its life before the player's ----

    // "{0}% of Damage from Hits is taken from your Damageable Companion's Life before you", "... from Deflected Hits ...", and Sacred
    // Unity's by the Wild Protector alone, Loyalty's by the companions of the skill it supports: of the hit as the player would take it, before every pool of the player. No more than the
    // life it has. With several companions the nearest one takes it (ours).
    private List<byte[]> CompanionTakes(ref int damage, double now)
    {
        var sent = new List<byte[]>();
        if (damage <= 0 || !Poe2PassiveStats.Enabled) return sent;
        var stats = PassiveStatBag();
        int any = S(stats, "companion_takes_%_damage_before_you") + (_hitDeflected ? S(stats, "companion_takes_%_damage_from_deflected_hits_before_you") : 0),
            bear = S(stats, "ascendancy_bear_companion_takes_%_damage_before_you");
        int spectres = S(stats, "damage_removed_from_spectres_before_life_or_es_%");   // "{0}% of Damage from Hits is taken from your Spectres' Life before you"
        var player = Walk.Cell(now);
        int hit = damage;
        if (any > 0 && VesselAt(now) is { } vessel && !_minions.Any(m => m.Companion && m.Life > 0 && !m.Untargetable &&
            !m.Ridden && m.DiesAt is null && !Undamageable(m, now)))
        {
            var ally = vessel.Ally;
            int share = Math.Min(Math.Min(ally.Life, damage), (int)Math.Round(hit * any / 100.0, MidpointRounding.AwayFromZero));
            damage -= share;
            ally.Life -= share;
            if (ally.Life <= 0)
            {
                ally.Recoups.Clear();
                ally.Leeches.Clear();
                ally.Owed = 0;
                _vesselRevive = now + ReviveSeconds / ReviveFaster(ally);
            }
            else if (share > 0)
            {
                ally.DamagedAt = now;
                MinionRecoups(ally, share);
            }
        }
        Func<Minion, int> loyal = m => m.Companion ? m.Supports?.Stat("support_loyalty_parent_damage_takes_%_from_companion_life") ?? 0 : 0;
        foreach (var of in new Func<Minion, int>[] { m => m.Companion ? any : 0, m => m.Companion && IsWildProtector(m) ? bear : 0,
            loyal, m => IsSpectre(m) ? spectres : 0 })
        {
            if (_minions.Where(m => m is { Life: > 0, Untargetable: false, Ridden: false, DiesAt: null } && !Undamageable(m, now) && of(m) > 0)
                .MinBy(m => Distance(MinionCell(m, now), player)) is not { } m) continue;
            int share = of(m);
            int taken = Math.Min(Math.Min(m.Life, damage), (int)Math.Round(hit * share / 100.0, MidpointRounding.AwayFromZero)), before = m.Life;
            if (taken <= 0) continue;
            damage -= taken;
            if (LoseLife(m, taken, now) > 0) m.DamagedAt = now;
            if (of == loyal) RecoupRedirected(m, taken, now);
            measure?.Emit("pool", now, null, m.Id, new { pool = "life", cause = "damage_before_player", before, after = m.Life, maximum = m.MaximumLife, owner = PlayerId });
            if (m.Life > 0) { sent.Add(InstanceCombatPoe2.LifeUpdate(m.Id, m.Life)); sent.AddRange(EmergencyAid(m, before, now)); continue; }
            _minionKilledAt = now;
            sent.AddRange(OnMinionKilled(m, now));
            sent.AddRange(Unsummon(_minions.IndexOf(m), now));
        }
        return sent;
    }

    // ---- its recovery ----

    // What gives companions life over a time: a flask one of them drank from (For), or the player's life leech (all of them, the largest
    // instance at a time, as the player's own).
    private sealed class CompanionRecovery
    {
        public uint For;
        public double PerSecond, SecondsLeft;
    }

    private readonly List<CompanionRecovery> _companionRecoveries = [];
    private double _companionRecoveryFrom = double.NaN;

    /// <summary>Emergency Aid (keystone_emergency_aid): "Your Companions use your Life Flasks when reaching Low Life". The flask's charges go,
    /// its recovery is the companion's; the first life flask with the charges is taken, and what the player's own use brings besides
    /// (rage, "used recently") does not happen (ours).</summary>
    private List<byte[]> EmergencyAid(Minion m, int before, double now)
    {
        double low = m.MaximumLife * LowLifeFraction;
        if (m.Life <= 0 || m.Life > low || before <= low || CompanionStat(m, "keystone_emergency_aid") == 0) return [];
        var stats = PlayerStatBag();
        foreach (var entry in _flasks.Items.OrderBy(e => e.X).ToList())
        {
            if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { Flask: { } flask } type || Poe2FlaskRules.KindOf(flask) == Poe2FlaskRules.Kind.Charm) continue;
            var use = Poe2FlaskRules.UseOf(flask, entry.Item.Quality, LocalFlaskStats(entry.Item, type), stats, PlayerOnLowLife, PlayerOnLowMana);
            if (use.Life <= 0 || entry.Item.Charges < use.PerUse) continue;
            int spent = Roll(stats.GetValueOrDefault("flasks_%_chance_to_not_consume_charges")) ? 0 : use.PerUse;
            if (_flasks.Replace(entry.Id, entry.Item with { Charges = entry.Item.Charges - spent }) is not { } change) continue;
            var sent = new List<byte[]> { change };
            if (HealAlly(m, use.Life * use.Instant) is { } healed) sent.Add(healed);
            double seconds = Math.Max(0.1, use.Seconds);
            if (use.Instant < 1) _companionRecoveries.Add(new() { For = m.Id, PerSecond = use.Life * (1 - use.Instant) / seconds, SecondsLeft = seconds });
            return sent;
        }
        return [];
    }

    // Each tick: the flasks drunk, the leech, and Sacred Unity's regeneration of the Wild Protector.
    private IEnumerable<byte[]> CompanionRecoveryTick(double now)
    {
        // Loss of the last companion must remove its bonuses as well.
        foreach (var message in TamedAurasTick(now)) yield return message;
        double dt = double.IsNaN(_companionRecoveryFrom) ? 0 : Math.Max(0, now - _companionRecoveryFrom);
        _companionRecoveryFrom = now;
        var companions = _minions.Where(m => m is { Companion: true, Life: > 0 }).ToList();
        if (companions.Count == 0) { _companionRecoveries.Clear(); yield break; }
        double Given(CompanionRecovery r) => r.PerSecond * Math.Min(dt, r.SecondsLeft);
        double leech = _companionRecoveries.Where(r => r.For == 0).Select(Given).DefaultIfEmpty(0).Max();
        foreach (var m in companions)
        {
            double life = leech + _companionRecoveries.Where(r => r.For == m.Id).Sum(Given);
            if (CompanionStat(m, "ascendancy_bear_companion_life_regeneration_rate_per_minute_%") is > 0 and var perMinute && IsWildProtector(m))
                life += m.MaximumLife * perMinute / 100.0 / 60 * dt;
            if (m.Tamed?["life_regeneration_rate_per_minute_%"] is > 0 and var regenerates) life += m.MaximumLife * regenerates / 100.0 / 60 * dt;
            if (life > 0 && HealAlly(m, life) is { } healed) yield return healed;
        }
        foreach (var r in _companionRecoveries) r.SecondsLeft -= dt;
        _companionRecoveries.RemoveAll(r => r.SecondsLeft <= 1e-9);
    }

    // ---- after its hit: Onslaught and Poison ----

    /// <summary>Onslaught (BuffDefinitions 228: "You have 20% increased Skill Speed and 10% increased movement speed").</summary>
    public const int OnslaughtSkillSpeed = 20, OnslaughtMovement = 10;

    /// <summary>How long it lasts where the text gives no time: what the like stats' texts say ("Gain Onslaught for 4 seconds on Kill").</summary>
    public const double OnslaughtSeconds = 4;

    // "Companions in your Presence have Onslaught while you are Shapeshifted" lasts as long as that holds, without the buff on it.
    private bool HasOnslaught(Minion m, double now) => OnslaughtOfLowWard(m, now) || TotemOnslaught(m, now) || m.Companion
        && (now < m.OnslaughtUntil || Shapeshifted && CompanionStatInPresence(m, "companions_in_presence_have_onslaught_while_you_are_shapeshifted", now) != 0);

    private IEnumerable<byte[]> GiveOnslaught(Minion m, double seconds, double now)
    {
        if (m.Life <= 0 || now + seconds <= m.OnslaughtUntil) return [];
        m.OnslaughtUntil = now + seconds;
        return m == _mistRaven || m == _spiritVessel?.Ally ? [] : ShowBuff(m.Id, "onslaught", seconds, now);
    }

    private IEnumerable<byte[]> AfterCompanionHit(Minion m, int i, int damage, bool marked, double now)
    {
        var sent = new List<byte[]>();
        GiveMinionRage(m, CompanionStatInPresence(m, "companions_in_presence_gain_x_rage_on_hit", now), now);
        if (marked && CompanionStat(m, "companions_gain_onslaught_on_hitting_enemies_marked_by_you_ms") is > 0 and var ms) sent.AddRange(GiveOnslaught(m, ms / 1000.0, now));
        if (!MonsterAlive(i))
        {
            if (CompanionStat(m, "companion_onslaught_on_kill_%") is > 0 and var chance && Roll(chance)) sent.AddRange(GiveOnslaught(m, OnslaughtSeconds, now));
        }
        // A monster's poison is as the player's without its stats: of the hit before the resistances, one at a time, the strongest.
        else if (CompanionStat(m, "companion_chance_to_poison_on_hit_%") is > 0 and var poisons && Roll(poisons) && (m.Elements & (Poe2SkillKinds.Element.Physical | Poe2SkillKinds.Element.Chaos)) != 0)
            sent.AddRange(AddPoison(i, "poison", (damage + PresenceAddedDamage(m, now)) * MinionDamageMoreOn(m, i, now) * Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60,
                Poe2AilmentConstants.PoisonSeconds, 1, null, now));
        return sent;
    }
}
