using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Eviscerate, the client's kill zone action (build 27491293, class table 0x14389fd50, settings of kill_zone.geal): the first
/// animation strikes nothing. At its end (0x141d4b3b0) the use has eviscerate_number_of_flickers_per_frenzy_charges_consumed strikes for each
/// Frenzy Charge it consumed (0x141d4b6d0), each a teleport and a strike at
/// eviscerate_attack_speed_+%_final_while_flickering (0x141d4b460). The first goes to the enemy the use named; every other (0x141d4bf90) to
/// one within the zone round the place where the flickering began, picked by weight with the client's own generator: 10, 20, 50 and 100
/// by rarity, a quarter less for each strike at it and never under 10 (0x141d4b5b0, 0x141d4b9f0). With none there the last one is
/// struck again if it lives, else the use ends. A kill adds 1, 2 or 3 strikes by rarity (0x141d4af10) and widens the zone
/// (0x141d4b4f0). Each strike deals skill_kill_zone_damage_+%_final_per_flicker more damage for each one before it (its text). At the
/// end the player is back where the flickering began (0x141d4bd80).
/// <para>Ours: the order in which the enemies are rolled for is the server's, the client's is that of its own grid; so the client may
/// show another enemy than the one the server strikes when there are several.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EviscerateEffect = "EvisceratePlayer";

    /// <summary>kill_zone.geal: the weights by rarity, what each strike takes off one in percent, and the least.</summary>
    internal static readonly int[] KillZoneWeights = [10, 20, 50, 100];
    internal const int KillZoneWeightLoss = 25, KillZoneLeastWeight = 10;

    private double _noFrenzyUntil = double.NegativeInfinity;      // cannot_gain_frenzy_charges_during_skill

    private sealed class KillZone
    {
        public required AttackUse Use;
        public (int X, int Y) Centre;
        public double Each;
        public int Left, Done, Kills, Variation = -1;
        public int? First, Last;
        public readonly Dictionary<int, int> Weights = [];
        public readonly List<int> Killed = [];     // since the last strike, by this skill
        public readonly List<int> Struck = [];
    }

    private KillZone? _killZone;

    /// <summary>The enemies the last Eviscerate struck, in their order.</summary>
    internal IReadOnlyList<int> KillZoneStruck { get { lock (_lock) return _killZone?.Struck.ToArray() ?? []; } }

    // The Frenzy Charges a use consumes, all of them.
    private int TakeFrenzies(Poe2Gems.Gem gem, uint skillId, double now)
    {
        if (gem.Effect.Id != EviscerateEffect || ConsumesNoCharges(skillId)) return 0;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Frenzy, int.MaxValue, now, out int taken, GemModifiers(skillId).Stat(KeepsCharges)));
        return taken;
    }

    // The strikes after the first animation, which ends at `start`: how long those known now take.
    private double BeginKillZone(AttackUse use, int? named, double start, double seconds, double now)
    {
        var zone = _killZone = new()
        {
            Use = use, First = named, Each = seconds / Math.Max(0.01, 1 + use.Value(0, "eviscerate_attack_speed_+%_final_while_flickering") / 100.0),
            Left = TakeFrenzies(use.Gem, use.SkillId, now) * use.Value(0, "eviscerate_number_of_flickers_per_frenzy_charges_consumed"),
        };
        ScheduleAction(start, t =>
        {
            zone.Centre = Walk.Cell(t);
            FlickerInZone(zone, t);
        }, cancellable: true);
        if (NoFrenzy(zone)) _noFrenzyUntil = start + zone.Left * zone.Each;
        return zone.Left * zone.Each;
    }

    private static bool NoFrenzy(KillZone zone) => zone.Use.Has(0, "cannot_gain_frenzy_charges_during_skill");

    private double ZoneCells(KillZone zone) => AreaCells(zone.Use.Value(0, "eviscerate_base_zone_radius")
        * (1 + Math.Min(zone.Use.Value(0, "eviscerate_radius_+%_per_kill_maximum"), zone.Kills * zone.Use.Value(0, "eviscerate_radius_+%_per_kill")) / 100.0));

    private void FlickerInZone(KillZone zone, double now)
    {
        if (_playerLife <= 0 || _killZone != zone) return;
        // Those that died by this skill since the last strike.
        foreach (int i in zone.Killed)
        {
            zone.Kills++;
            zone.Left += zone.Use.Value(0, _monsters[i].Object.Rarity switch
            {
                MonsterRarity.Normal => "eviscerate_additional_flickers_from_normal_kills", MonsterRarity.Magic => "eviscerate_additional_flickers_from_magic_kills",
                _ => "eviscerate_additional_flickers_from_rare_and_unique_kills",
            });
        }
        zone.Killed.Clear();
        if (zone.Left <= 0 || NextInZone(zone, now) is not int next)
        {
            CarryPlayer(zone.Use.Way, zone.Centre, now);
            (_attackFreeAt, _noFrenzyUntil) = (now, now);
            return;
        }
        zone.Weights[next] = Math.Max(KillZoneLeastWeight, (int)Math.Floor(WeightInZone(zone, next) * (100 - KillZoneWeightLoss) / 100.0));
        // The strike's animation is one of three, never the last one again, by the same generator.
        int[] variations = [.. Enumerable.Range(0, 3).Where(v => v != zone.Variation)];
        zone.Variation = variations[ZoneRandom(zone).Below((uint)variations.Length)];
        var cell = MonsterCell(next, now);
        CarryPlayer(zone.Use.Way, DashEnd(Walk.Cell(now), cell, zone.Use), now);
        var use = zone.Done == 0 ? zone.Use : Weaker(zone.Use, 1 + zone.Done * zone.Use.Value(0, "skill_kill_zone_damage_+%_final_per_flicker") / 100.0);
        var (min, max) = use.Damage(0);
        double contact = ZoneContact(zone);
        _skillHits.Add(new(now + contact, cell, next, StrikeRadius + StrikeSlack, true, min, max, use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0, null,
            use.Weapon.Range + StrikeSlack, Use: use, Set: 0));
        zone.Struck.Add(next);
        (zone.Last, zone.Left, zone.Done) = (next, zone.Left - 1, zone.Done + 1);
        double end = now + zone.Each;
        _attackFreeAt = Math.Max(_attackFreeAt, end + zone.Left * zone.Each);
        if (NoFrenzy(zone)) _noFrenzyUntil = Math.Max(_noFrenzyUntil, end + zone.Left * zone.Each);
        ScheduleAction(end, t => FlickerInZone(zone, t), cancellable: true);
    }

    // When a strike lands: the contact of the animation the client plays, the usual share without one.
    private double ZoneContact(KillZone zone) =>
        PlayerContacts(EviscerateEffect + "|strike" + (zone.Variation + 1), zone.Use.SkillId, zone.Each, _ => zone.Each) is [var first, ..] ? first : zone.Each * ContactPoint;

    private int WeightInZone(KillZone zone, int i) => zone.Weights.TryGetValue(i, out int weight) ? weight : KillZoneWeights[Math.Clamp((int)_monsters[i].Object.Rarity, 0, 3)];

    private Poe2TinyMt ZoneRandom(KillZone zone) => new(zone.Use.Sequence, 0, PlayerId, 0, 0, (uint)zone.Done, 0, 0);

    private int? NextInZone(KillZone zone, double now)
    {
        if (zone.Done == 0 && zone.First is int named && MonsterAlive(named)) return named;
        double radius = ZoneCells(zone);
        var there = Enumerable.Range(0, _monsters.Count).Where(i => MonsterAlive(i) && InArea(i, zone.Centre, radius, now)).ToList();
        if (there.Count == 0) return zone.Last is int last && MonsterAlive(last) ? last : null;
        long roll = ZoneRandom(zone).Below((uint)there.Sum(i => WeightInZone(zone, i)));
        foreach (int i in there)
            if ((roll -= WeightInZone(zone, i)) < 0) return i;
        return there[^1];
    }
}
