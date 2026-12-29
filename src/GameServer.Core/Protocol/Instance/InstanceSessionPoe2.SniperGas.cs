using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Skeletal Sniper's Command, Gas Arrow (GasShotSkeletonSniperMinion, build 27491293): its arrow hits an area with
/// (100 + BaseMultiplier) % of the Sniper's damage and leaves a cloud (set 2) that grows, whose Necrotic Poison is dealt "as though
/// Hitting" with that set's damage; a Detonator skill of the player ends the cloud with set 3's hit, all Fire, as wide as the cloud is
/// then (as the player's clouds, InstanceSessionPoe2.GasClouds.cs). The arrow falls at the action's contact (ours: the flight's
/// time is not in the data).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string GasGrowth = "active_skill_ground_effect_radius_+%_final_per_second";

    private sealed class MinionGas(Minion by, (int X, int Y) cell, double units, double perSecond, double most, double since, double until)
    {
        public Minion By { get; } = by;
        public (int X, int Y) Cell { get; } = cell;
        public double Until { get; private set; } = until;
        public (int Min, int Max) Poison, Blast;
        public Poe2SkillKinds.Element Element = Poe2SkillKinds.Element.Physical;
        public bool Command = true;     // else the ground of a dead husk, no attack
        private double _since = since;
        public double UnitsFirst => units;
        public (double PerSecond, double Most) Grows => (perSecond, most);
        // The ground its client object is.
        public string Key = "";

        // Area units, before the minions' area of effect.
        public double Units(double now) => units * (1 + Math.Min(most, perSecond * (now - _since)));
    }

    private readonly List<MinionGas> _minionGas = [];

    /// <summary>The Snipers' gas clouds: their cell and their radius (cells) at <paramref name="now"/>.</summary>
    public IReadOnlyList<((int X, int Y) Cell, double Radius)> MinionGasClouds(double now)
    {
        lock (_lock) return [.. _minionGas.Where(c => now < c.Until).Select(c => (c.Cell, AreaCells(c.Units(now)) * MinionReach(c.By)))];
    }

    private IEnumerable<byte[]> GasShot(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        // A Flame Wall on the arrow's way adds to its hit as to her other shots; not to the cloud, which is no projectile.
        var (from, roll) = (MinionCell(by, now), RollIn(skill.Damage));
        var sent = CommandHits(by, aim, skill.Stat("active_skill_base_area_of_effect_radius"), Poe2SkillKinds.Element.Physical,
            () => roll() + FlameWallAddedToShot(by, from, aim, now), now);
        if (skill.Skill.Further is not [var gas, ..] sets || (by.Monster.Attack ?? by.Monster.Ranged) is not { } attack) return sent;
        double seconds = gas.Stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0;
        double most = gas.Stats.GetValueOrDefault(GasGrowth + "_max");
        (int, int) Of(int multiplier) => (Round(attack.MinimumDamage * (1 + multiplier / 10_000.0)), Round(attack.MaximumDamage * (1 + multiplier / 10_000.0)));
        var cloud = new MinionGas(by, aim, skill.Stat("active_skill_base_secondary_area_of_effect_radius"), gas.Stats.GetValueOrDefault(GasGrowth) / 100.0, most / 100, now, now + seconds)
        {
            Poison = Of(gas.Multiplier), Blast = sets.Count > 1 ? Of(sets[1].Multiplier) : default,
        };
        sent.AddRange(LayMinionGas(cloud, now));
        return sent;

        static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
    }

    /// <summary>The GroundEffectTypes kind of a gas cloud (row 43, toxic_cloud.ao): what the client shows of one. Which of its eight arts a
    /// skill has no stat names, so variation 0 (inferred; not seen live).</summary>
    public const string GasGround = "PoisonCloud";

    private int _minionGasSerial;

    // A minion's cloud from now on: what stands in it is poisoned at once and at each tick; the client gets it as a ground effect that
    // grows as it does and does nothing itself.
    private List<byte[]> LayMinionGas(MinionGas cloud, double now)
    {
        _minionGas.Add(cloud);
        if (cloud.By.Supports is { } supports) AddResidue(supports, cloud.Cell, t => AreaCells(cloud.Units(t)) * MinionReach(cloud.By), now, cloud.Until, _ => _minionGas.Contains(cloud));
        if (cloud.By.Supports is { } riddled && cloud.By.SkillId != 0)
            RiddleWithVipers(cloud.By.SkillId, riddled, cloud.Cell, t => _minionGas.Contains(cloud) && t < cloud.Until ? AreaCells(cloud.Units(t)) * MinionReach(cloud.By) + AreaSlack : null, now);
        for (double after = PoisonCloudTickSeconds; now + after <= cloud.Until + 1e-6; after += PoisonCloudTickSeconds)
            Schedule(now + after, t => _minionGas.Contains(cloud) ? GasPoisons(cloud, t) : []);
        Schedule(cloud.Until, _ => { _minionGas.Remove(cloud); return []; });
        cloud.Key = $"minion-gas:{++_minionGasSerial}";
        List<byte[]> sent = [.. AddGround(new GroundSpecPoe2(GasGround, 0, (cloud.Cell.X, cloud.Cell.Y), AreaCells(cloud.UnitsFirst) * MinionReach(cloud.By),
            cloud.Until - now, Hostile: false, Dot: [], Key: cloud.Key) { Grows = cloud.Grows }, now)];
        sent.AddRange(GasPoisons(cloud, now));
        return sent;
    }

    private List<byte[]> GasPoisons(MinionGas cloud, double now)
    {
        var sent = new List<byte[]>();
        var m = cloud.By;
        var mods = m.Supports ?? new SkillModifiers();
        double radius = AreaCells(cloud.Units(now)) * MinionReach(m) + AreaSlack;
        var (own, types) = (m.Elements, m.OwnTypes);
        (m.Elements, m.OwnTypes, m.Commanded) = (cloud.Element, false, cloud.Command);
        try
        {
            for (int i = 0; i < _monsters.Count; i++)
            {
                if (!MonsterAlive(i) || !InArea(i, cloud.Cell, radius, now)) continue;
                Provoke(i, m.Id);
                var hit = MinionParts(m, (AilmentRandom.Next(cloud.Poison.Min, cloud.Poison.Max + 1) + (cloud.Command ? PresenceAddedDamage(m, now) : 0)) * MinionDamageMoreOn(m, i, now) * CompanionGains(m, i, now), now);
                hit = WithHitSupports(m, i, hit, now);
                sent.AddRange(AddPoison(i, GasPoison, (hit.Physical + hit.Chaos) * Poe2AilmentConstants.PoisonPercentPerMinute / 100 / 60 * mods.AilmentEffectOf(AilmentPoe2.Poison)
                    * (1 + MinionStat(m, "minion_base_damaging_ailment_effect_+%") / 100.0), Poe2AilmentConstants.PoisonSeconds * mods.AilmentDurationOf(AilmentPoe2.Poison), 1, null, now));
            }
        }
        finally { (m.Elements, m.OwnTypes, m.Commanded) = (own, types, false); }
        return sent;
    }

    // The area of a Detonator skill touches the Snipers' clouds.
    private IEnumerable<byte[]> DetonateMinionGas((int X, int Y) centre, double radius, double now)
    {
        var lit = _minionGas.Where(c => now < c.Until && Distance(c.Cell, centre) <= radius + AreaCells(c.Units(now)) * MinionReach(c.By)).ToList();
        _minionGas.RemoveAll(lit.Contains);
        foreach (var ground in _grounds.Where(g => lit.Any(c => c.Key == g.Spec.Key)).ToList())
            foreach (var msg in EndGround(ground, now, fade: false)) yield return msg;
        foreach (var cloud in lit)
            foreach (var msg in CommandHits(cloud.By, cloud.Cell, cloud.Units(now), Poe2SkillKinds.Element.Fire, RollIn(cloud.Blast), now)) yield return msg;
    }
}
