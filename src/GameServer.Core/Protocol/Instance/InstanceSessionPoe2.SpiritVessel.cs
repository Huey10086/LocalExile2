using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Forgotten Warden's meta gem needs an item socket panel and a shape-changing actor.
// Until both are verified, explicitly mirror an equipped skill by slot, without
// moving the gem, writing sockets to the save or emitting an unknown actor.
public sealed partial class InstanceSessionPoe2
{
    private const string VesselEffect = "SpiritVesselPlayer";
    // 1.0.1 MonsterVarieties 3050, MonsterTypes 1679. The monster has no own skill.
    private static readonly Poe2Monsters.Variety VesselBody = new("Metadata/Monsters/Companions/SpiritVessel", 3050,
        [], LifeMultiplier: 210, DamageMultiplier: 210, AttackSpeed: 1000, MinimumAttackDistance: 6,
        MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3, MaxAgroRange: 105, DamageSpread: 0, Critical: 5);

    private sealed record VesselCopy(byte Slot, Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat);
    private readonly Dictionary<string, double> _vesselReady = [];
    private sealed record VesselState(Item Armour, int Tier, Minion Ally, List<VesselCopy> Skills)
    {
        public int Next;
    }
    private VesselState? _spiritVessel;
    private double _vesselRevive;
    private int _dismissedVesselLife;

    private void DismissVessel()
    {
        if (_spiritVessel is not { } active) return;
        _dismissedVesselLife = active.Ally.Life;
        _spiritVessel = null;
    }

    private VesselCopy? VesselCopyAt(byte slot, int tier)
    {
        if (SkillSlotClosed(slot) || !_gems.TryGetValue(slot, out var source)) return null;
        var g = source.Gem;
        // Only the first melee impact. Projectile patterns, channel upkeep,
        // corpse/charge/rage requirements and warcries need their own handlers.
        if (!g.Is("Shapeshift") || !g.Is("Melee") || !g.Is("Attack") || !g.Is("Hit") ||
            !(g.Is("Bear") || g.Is("Wolf") || g.Is("Wyvern")) || g.Is("ConsumesCharges") || g.Is("ConsumesRage")
            || g.Is("Channel") || g.Is("Channelled") || g.Is("ConsumesCorpse") || g.Is("TargetsDestructibleCorpses")
            || g.Name.StartsWith("[DNT", StringComparison.Ordinal)
            || !MeetsGemRequirements(g, source.Level)) return null;
        int level = Math.Min(tier, source.Level);
        return g.At(level)?.Combat is { Hits: [{ Multiplier: > -10000 }, ..] } c ? new(slot, g, level, c) : null;
    }

    private bool VesselGrant(out int tier, out Poe2Gems.Combat? combat)
    {
        const byte row = Poe2Equipment.BodyArmourRow;
        tier = 0;
        combat = null;
        if (!Poe2Build.Is101 || !HasGrant(row, VesselEffect) || _playerLife <= 0 ||
            _gemTable.FindEffect(VesselEffect) is not { } gem || CompanionsFull((byte)(FirstModSkillSlot + row), gem)
            || _activePersistent.ContainsKey((byte)(FirstModSkillSlot + row))) return false;
        tier = EquippedLevel(gem, UsableLevel(gem, GrantedGemLevel(Equipment[row].Items.First().Item.ItemLevel)));
        combat = gem.At(tier)?.Combat;
        return combat is { Reservation: 0 };
    }

    private IReadOnlyList<byte[]> VesselOrder(string arg, double now)
    {
        static byte[][] Say(string text) => [InstanceShopPoe2.ChatLine(text)];
        if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            DismissVessel();
            return Say("Spirit Vessel dismissed.");
        }
        if (!VesselGrant(out int tier, out var combat)) return Say("Equip Forgotten Warden with a free companion slot.");
        int slots = Poe2GrantedSkillItems.SupportSockets(tier);
        if (arg.Length == 0)
        {
            var eligible = _gems.Keys.Order().Select(k => VesselCopyAt(k, tier)).OfType<VesselCopy>().Select(x => $"{x.Slot + 1} {x.Gem.Name}");
            string state = _spiritVessel is { } existing ? $"Life {existing.Ally.Life}/{existing.Ally.MaximumLife}. " : "";
            return Say($"{state}/vessel <slots> or /vessel off. Up to {slots} different melee skills (server only): " +
                string.Join(", ", eligible.DefaultIfEmpty("none")));
        }
        if (_spiritVessel is not null) return Say("Use /vessel off before changing the selection.");
        if (now < _vesselRevive) return Say("Spirit Vessel is reviving.");
        var selected = new List<VesselCopy>();
        foreach (string part in arg.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (selected.Count >= slots || !byte.TryParse(part, out byte n) || n == 0 ||
                VesselCopyAt((byte)(n - 1), tier) is not { } copy || selected.Any(c => c.Gem.Effect.Id == copy.Gem.Effect.Id))
                return Say("Choose distinct supported skill slots listed by /vessel.");
            selected.Add(copy);
        }
        if (selected.Count == 0) return Say("Choose at least one skill.");
        int level = MinionLevelOf(combat!);
        // Older stages do not index this variety. Read the same level's shared
        // DefaultMonsterStats through the session's provider, never its attack or life.
        var stats = MinionTypeAt(VesselBody.Id, level)?.LevelStats ?? MinionTypeAt(Poe2Squire.Variety, level)?.LevelStats;
        if (stats is null || stats.Level != level || Poe2Monsters.BareHandOf(VesselBody, stats) is not { } attack)
            return Say("No matching Spirit Vessel level data.");
        var at = Walk.Cell(now);
        double baseLife = Poe2Monsters.MinionLife(VesselBody, stats);
        if (Poe2PassiveStats.Enabled && PassiveStat("companions_gain_your_strength") != 0)
            baseLife += 2 * Math.Max(0, CurrentSheet().Strength);
        var life = (uint)Math.Max(1, Math.Round(baseLife *
            MinionIncrease("minion_maximum_life_+%", PassiveStat("companion_maximum_life_+%") / 100.0), MidpointRounding.AwayFromZero));
        var actor = new MonsterObjectPoe2(at.X, at.Y, life, MonsterObjectPoe2.BaseComponents);
        var skill = _gemTable.FindEffect(VesselEffect)!;
        int more = skill.Effect.Stat(combat!, 0, "damage_+%_final_per_skill_socketed_into_minion_gem");
        var ally = new Minion
        {
            Monster = new(VesselBody.Id, VesselBody.Row, (byte)level, actor, VesselBody, stats, attack),
            Walk = new MonsterWalk(at.X, at.Y, 1), Life = (int)life, Persistent = true, Companion = true,
            SkillId = ModSkillId(Poe2Equipment.BodyArmourRow), SummonedAt = now, FreeAt = now + MinionRiseSeconds,
            SupportDamageMore = 1 + more * selected.Count / 100.0, Expires = double.PositiveInfinity
        };
        // A dead vessel still waits for _vesselRevive above and returns at full life.
        if (_dismissedVesselLife > 0) ally.Life = Math.Min(_dismissedVesselLife, ally.MaximumLife);
        _dismissedVesselLife = 0;
        _spiritVessel = new(Equipment[Poe2Equipment.BodyArmourRow].Items.First().Item, tier, ally, selected);
        return Say("Spirit Vessel linked to " + string.Join(", ", selected.Select(x => x.Gem.Name)) + " (server only).");
    }

    private VesselState? VesselAt(double now)
    {
        if (_spiritVessel is not { } v) return null;
        if (!ReferenceEquals(v.Armour, Equipment[Poe2Equipment.BodyArmourRow].Items.FirstOrDefault()?.Item) ||
            !VesselGrant(out int tier, out _) || tier != v.Tier ||
            v.Skills.Any(x => VesselCopyAt(x.Slot, tier) is not { } copy || copy.Gem.Effect.Id != x.Gem.Effect.Id || copy.Level != x.Level))
        {
            DismissVessel();
            return null;
        }
        var m = v.Ally;
        if (m.Life <= 0)
        {
            if (now < _vesselRevive) return null;
            m.Life = m.MaximumLife;
            m.RevivedAt = now;
            m.FreeAt = now + MinionRiseSeconds;
        }
        m.Walk.Place(Walk.Cell(now), now);
        return v;
    }

    private void VesselTick(double now)
    {
        if (_spiritVessel is not { } v || now < v.Ally.NextDecision) return;
        var m = v.Ally;
        m.NextDecision = now + MinionDecisionSeconds;
        if (VesselAt(now) is null || now < m.FreeAt || m.Monster.Attack is not { } attack) return;
        var at = Walk.Cell(now);
        int target = MistTarget(at, MinionChase, now, preferCull: false);
        if (target < 0) return;
        int n = v.Skills.Count;
        for (int k = 0; k < n; k++)
        {
            int index = (v.Next + k) % n;
            var copy = v.Skills[index];
            if (now < _vesselReady.GetValueOrDefault(copy.Gem.Effect.Id)) continue;
            v.Next = (index + 1) % n;
            var c = copy.Combat;
            // UniqueSpiritVesselMonsterModAttackSpeed1 grants 25% attack speed.
            double seconds = Math.Max(0.05, AttacksPoe2.AttackSeconds(attack.AttackMs, c) / (MinionSpeedMore(m, now) + 0.25));
            var aim = MonsterCell(target, now);
            double travel = Math.Max(0, Distance(at, aim) - attack.Reach) / VesselBody.MovementSpeed;
            m.FreeAt = now + travel + seconds;
            _vesselReady[copy.Gem.Effect.Id] = now + travel + c.CooldownMs / 1000.0;
            Schedule(now + travel + seconds * ContactPoint, t =>
            {
                if (VesselAt(t) != v || m.Life <= 0 || !ShotLineClear(Walk.Cell(t), aim)) return [];
                var sent = new List<byte[]>();
                var hit = c.Hits[0];
                double r = hit.Radius > 0 ? AreaCells(hit.Radius) * MinionReach(m) : attack.Reach;
                m.Walk.Place(aim, t);
                for (int j = 0; j < _monsters.Count; j++)
                {
                    if ((hit.Radius <= 0 && j != target) || !MonsterTargetable(j, t) || !InArea(j, aim, r, t) ||
                        !ShotLineClear(aim, MonsterCell(j, t))) continue;
                    double whole = _random.Next(attack.MinimumDamage, attack.MaximumDamage + 1) * (1 + hit.Multiplier / 10000.0);
                    double left = whole;
                    var parts = new DamagePoe2();
                    foreach (var (type, name) in new[] { (DamageType.Fire, "fire"), (DamageType.Cold, "cold"), (DamageType.Lightning, "lightning"), (DamageType.Chaos, "chaos") })
                    {
                        int percent = copy.Gem.Effect.Stat(c, 0, $"active_skill_base_physical_damage_%_to_convert_to_{name}");
                        double converted = Math.Clamp(whole * percent / 100.0, 0, left);
                        left -= converted;
                        parts += DamagePoe2.Of(type, converted);
                    }
                    m.Elements = left > 0 ? Poe2SkillKinds.Element.Physical : Poe2SkillKinds.Element.None;
                    if (parts.Chaos > 0) m.Elements |= Poe2SkillKinds.Element.Chaos;
                    m.Casting = parts.Total > 0 ? parts + DamagePoe2.Of(DamageType.Physical, left) : null;
                    try { sent.AddRange(MinionDamagesMonster(m, j, WholeHit(whole), t)); }
                    finally { m.Casting = null; }
                }
                return sent;
            });
            return;
        }
    }
}
