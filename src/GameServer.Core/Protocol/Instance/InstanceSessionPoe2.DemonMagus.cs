using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The companions that use the skills socketed in their gem: Demon Magus and Keeper of the Flame.
/// <para>Demon Magus (build 27491293): "Summon a Reviving Demon Magus which casts socketed Spells." A companion that casts the spells of its gem at an
/// enemy up to its variety's attack distance away. The player pays half their mana cost (<c>parent_pays_for_me</c>,
/// <c>active_skill_minion_mana_cost_+%_final</c> -50) and without it the Magus waits. A spell deals its gem's damage as the companion's:
/// with what the player's stats give minions and the gem's supports, not with the player's own spell damage, and 15 % more for each skill
/// socketed (<c>damage_+%_final_per_skill_socketed_into_minion_gem</c>).</para>
/// <para>Keeper of the Flame: "will use socketed Quarterstaff Skills", for no mana (<c>attacks_do_not_cost_mana</c>) and 20 % more damage for each skill
/// socketed. A skill's share is of the Keeper's own base damage (its level's, it has no attack without a skill), over its own attack time. Not built: skills that build on a condition, a Combo or
/// a channel, the steps and dashes of its attacks, and Flame Training (<c>melee_attack_hits_grant_owner_chayulas_teachings</c>: 4 % of attack damage
/// gained as chaos for each of up to five, by the node Shared Teachings; how long it lasts is not in the data read here).</para>
/// <para>Inferred: the skills in turn, by socket, and nothing when none is ready; a Magus goes nearer when a spell does not reach; each spell takes its own cast time over the companion's speed, and comes at ContactPoint of it.
/// A remnant that its spell leaves is its own: with Selfless Remnants the player has it, within the companion's Presence of 4 m. What an infusion does for the companion itself is not known.
/// Not built: a channelled spell. A spell's damage over time, area, duration and number of projectiles still count the player's modifiers.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Neither variety has GrantedEffects: they do nothing but what their gem holds. This only says from where they do it.
    private static Poe2Monsters.Attack? AttackOf(Minion m) => m.Monster.Attack
        ?? (m.Magus ? new Poe2Monsters.Attack(0, 0, 1000, Math.Max(1, m.Monster.Variety?.MaximumAttackDistance ?? 1), 0, 0)
        : IsCasterSpectre(m) ? new Poe2Monsters.Attack(0, 0, 1000, (int)m.Monster.Kit!.Moves.Where(x => x.SkillId == m.Monster.Kit.RangedSkillId || Poe2MonsterSkills.SpectreSpell(x)).Min(x => x.MaxCells), 0, 0) : null);

    // A spectre without an attack of its own: its spells are all it does (SpectreActs), its everyday bolt among them.
    private static bool IsCasterSpectre(Minion m) => m is { Companion: false, Monster: { Attack: null, Variety.Spectre: not 0, Kit: { } kit } } && kit.Moves.Any(Poe2MonsterSkills.SpectreSpell);

    // SupportDemonMagusPlayer's ActiveSkillTypes, allowed and excluded.
    private static bool FitsMagus(Poe2Gems.Effect e) => e.Is("Spell") && !e.Is("InbuiltTrigger") && !e.Is("CreatesMinion") && !e.Is("Meta") && !e.Is("HasUsageCondition")
        && !e.Is("Triggered") && !e.Is("Persistent") && !e.Is("UsedByProxy");

    private IEnumerable<uint> SocketedIn(uint metaSkill) => _socketedSkills.Keys.Where(id => (id & ~0xf00u) == metaSkill).Order();

    // ChayulaCloneSupport allows Melee; the rest is what is built.
    private static bool FitsKeeper(Poe2Gems.Gem g) => g.Is("Melee") && g.Is("Attack") && g.Weapons?.Contains(QuarterstaffClass) == true && !g.Is("Channel") && !g.Is("Meta")
        && !g.Is("HasUsageCondition") && !g.Is("ActiveBlock") && !(g.Effect.Sets is [var set, ..] && set.Stats.ContainsKey(NeedsCombo));

    private List<uint> MagusSpells(uint metaSkill)
    {
        bool keeper = GemOf(metaSkill)?.Gem.Effect.Id == Poe2SkillKinds.KeeperOfTheFlame;
        return [.. SocketedIn(metaSkill).Where(id => SocketedGemOf(id)?.Gem is { } g && (keeper ? FitsKeeper(g) : FitsMagus(g.Effect)))];
    }

    // ---- the remnants of its spells ----

    private Minion? MagusWith(uint skillId) => _socketedSkills.ContainsKey(skillId) ? _minions.FirstOrDefault(m => m.Magus && m.SkillId == (skillId & ~0xf00u)) : null;

    // Its own remnants: "Remnants you create can be collected from any distance" (infusions_have_infinite_pickup_range) and Selfless Remnants' "affect Allies in
    // your Presence instead of you when collected" are said to who uses the skill, so it collects them, and the player is an ally in its
    // Presence (inferred, and what the guides say). The player's stats for "Remnants you create" do not count, the gem's supports do.
    private void LeaveMagusRemnant((int X, int Y) cell, double seconds, uint skillId, double now, Func<double, IEnumerable<byte[]>> collect, bool anywhere, int chance)
    {
        var skill = SkillStatBag(skillId);
        uint gem = skillId & ~0xf00u;
        bool selfless = skill.GetValueOrDefault("remnants_affect_allies_in_presence_instead") != 0;
        IEnumerable<byte[]> Gives(double at) => selfless && _playerLife > 0 && _minions.FirstOrDefault(m => m is { Magus: true, Life: > 0 } && m.SkillId == gem) is { } magus
            && Distance(MinionCell(magus, at), Walk.Cell(at)) <= AreaCells(PresenceRadius) ? collect(at) : [];
        for (int n = 1 + Chances(chance + skill.GetValueOrDefault("chance_%_to_create_additional_remnant")); n > 0; n--)
            _remnants.Add(new(cell, skill.GetValueOrDefault("remnant_delay_X_ms") / 1000.0, now + seconds, anywhere, Gives, skill.GetValueOrDefault("remnant_pickup_range_+%"), Id: ++_lastRemnant, By: gem));
    }

    private IEnumerable<byte[]> MagusCollects(Remnant r, double now)
    {
        if (_minions.FirstOrDefault(m => m is { Magus: true, Life: > 0 } && m.SkillId == r.By) is not { } magus
            || !r.Anywhere && Distance(MinionCell(magus, now), r.Cell) > RemnantPickupCells * Math.Max(0, 100 + r.RangePercent) / 100.0) return [];
        _remnants.Remove(r);
        if (r.Delay <= 0) return r.Collect(now);
        Schedule(now + r.Delay, r.Collect);
        return [];
    }

    // The skills of its gem that the client's object has, sent again when the sockets have changed.
    private byte[]? TeachMagus(Minion m)
    {
        List<GrantedSkillPoe2> now = [.. MagusSpells(m.SkillId).Select(id => _socketedSkills[id])];
        List<GrantedSkillPoe2> changed = [.. now.Where(r => m.Taught.FirstOrDefault(t => t.Id == r.Id) is not { } had || !SameRecord(had, r))];
        List<uint> gone = [.. m.Taught.Select(t => t.Id).Where(id => now.All(r => r.Id != id))];
        m.Taught = now;
        if (changed.Count + gone.Count > 0) m.CastReach = null;
        return changed.Count + gone.Count == 0 ? null : InstanceGemsPoe2.ActorSkills(m.Id, changed, gone);
    }

    // The next of its spells that it can cast at the monster now, begun; null when there is none.
    private List<byte[]>? MagusCasts(Minion m, int target, (int X, int Y) at, double now)
    {
        var spells = MagusSpells(m.SkillId);
        for (int n = 0; n < spells.Count; n++)
        {
            if (MagusCast(m, spells[(m.Turn + n) % spells.Count], target, at, now) is not { } sent) continue;
            m.Turn = (m.Turn + n + 1) % spells.Count;
            return sent;
        }
        return null;
    }

    private List<byte[]>? MagusCast(Minion m, uint id, int target, (int X, int Y) at, double now)
    {
        if (!_socketedSkills.TryGetValue(id, out var record) || SocketedGemOf(id) is not { } inner) return null;
        var aimed = MonsterCell(target, now);
        var cast = CastOf(record, inner.Gem.Effect.Id, 0, MonsterId(target), (0, 0), now, repeat: false, null, origin: at) with { Sequence = NextActionSequence(m.Id), Caster = m.Id };
        if (!CooldownReady(cast, now)) return null;
        if (inner.Gem.Is("Attack")) return KeeperStrikes(m, cast, inner.Gem, target, at, now);
        if (SpellDefOf(cast) is not { Main: { } main } def || IsChannel(def)) return null;
        if (Distance(at, aimed) > SpellActionRange(def))
        {
            m.CastReach = Math.Max(1, (int)Math.Min(m.CastReach ?? int.MaxValue, SpellActionRange(def)));
            return null;
        }
        var paid = Array.Empty<byte[]>();
        int percent = 100 + (GemOf(m.SkillId)?.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("active_skill_minion_mana_cost_+%_final") ?? 0);
        if (!SpendPools(id, out paid, percent: percent)) return null;
        StartCooldown(cast);
        def = SupportMechanicsPoe2.WithDuration(def, cast.DurationMore);
        double seconds = Math.Max(0.05, (inner.Gem.Effect.CastMs > 0 ? inner.Gem.Effect.CastMs / 1000.0 : 1) / MinionSpeedMore(m, now));
        var spell = new SpellCast(cast, def, 1, SpellSupports(cast).Area);
        m.FreeAt = now + seconds;
        CountCast(m);
        Schedule(now + seconds * ContactPoint, t =>
        {
            if (FindMinion(m.Id) is not { Life: > 0 }) return [];
            var to = MonsterAlive(target) ? MonsterCell(target, t) : aimed;
            var leaves = spell with { Cast = cast with { Aim = (to.X - at.X, to.Y - at.Y), Monster = MonsterAlive(target) ? target : null } };
            // "Fire Spells you or your Meta Minions use": Raging Spirits' and Spirits of Solerai's.
            return [.. SpiritsOnRelease(leaves, t), .. ManifestSolerai(leaves, t), .. SpellLands(leaves, main, at, to, t)];
        });
        return [InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, aimed.X, aimed.Y, id, MonsterActionFlags, MonsterId(target), cast.Sequence), .. paid];
    }

    // An attack of its gem at the monster in its reach, with its own damage and attack time. Its variety's distance is in cells, a weapon's in units.
    private List<byte[]>? KeeperStrikes(Minion m, SkillCastPoe2 cast, Poe2Gems.Gem gem, int target, (int X, int Y) at, double now)
    {
        if (m.Monster.Variety is not { } variety || Poe2Monsters.BareHandOf(variety, m.Monster.LevelStats) is not { } own || cast.Combat is not { Hits: { Count: > 0 } hits } combat || AttacksPoe2.ShapeOf(gem, combat) is not { } shape
            || shape is AttackShapePoe2.Ammo or AttackShapePoe2.Rain or AttackShapePoe2.Projectile) return null;
        StartCooldown(cast);
        var weapon = new AttackPoe2(own.MinimumDamage, own.MaximumDamage, own.AttackMs, (int)Math.Ceiling(own.Reach * UnitsPerCell));
        double seconds = Math.Max(0.05, AttacksPoe2.AttackSeconds(own.AttackMs, InstanceGemsPoe2.SupportedCombat(gem, cast.Level, cast.Supports)) / MinionSpeedMore(m, now));
        var use = new AttackUse(cast.SkillId, gem, combat, weapon, SupportsPoe2.Modifiers(gem, cast.Supports), false) { Sequence = cast.Sequence, Actor = m.Id, Companion = m.Id };
        StrikeFor(use, gem, combat, hits, weapon, shape, target, at, now, seconds);
        m.FreeAt = now + seconds;
        CountCast(m);
        var aimed = MonsterCell(target, now);
        return [InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, aimed.X, aimed.Y, cast.SkillId, MonsterActionFlags, MonsterId(target), cast.Sequence)];
    }

    // The hit of such an attack: the set's conversion of the physical damage, then as any hit of that companion.
    private List<byte[]> CompanionStrikeHit(Minion m, AttackUse use, int set, int i, int minimum, int maximum, (int X, int Y) from, double now)
    {
        double whole = Roll((minimum, Math.Max(minimum, maximum))), left = whole;
        var parts = new DamagePoe2(0, 0, 0, 0, 0);
        foreach (var (type, name) in new[] { (DamageType.Fire, "fire"), (DamageType.Cold, "cold"), (DamageType.Lightning, "lightning"), (DamageType.Chaos, "chaos") })
        {
            double turned = Math.Min(left, whole * use.Value(set, $"active_skill_base_physical_damage_%_to_convert_to_{name}") / 100.0);
            left -= turned;
            parts += DamagePoe2.Of(type, turned);
        }
        parts += DamagePoe2.Of(DamageType.Physical, left);
        parts = use.Modifiers.Apply(parts, conditions: MinionHitConditions(m, i, now));
        return CompanionDeals(m, parts, i, from, InstanceSkillsPoe2.MeleeHitFlags, now);
    }

    // Of all it deals, its own attack included (MinionDamageMoreOn).
    private double PerSocketedSkill(Minion m) =>
        !m.Magus ? 1 : 1 + (GemOf(m.SkillId)?.Gem.Effect.Sets?[0].Stats.GetValueOrDefault("damage_+%_final_per_skill_socketed_into_minion_gem") ?? 0) * SocketedIn(m.SkillId).Count() / 100.0;

    // The hit of a companion's spell: the gem's damage by type, then as any hit of that companion.
    private List<byte[]> CompanionSpellHit(Minion m, SpellCast c, SpellPayload part, int i, (double X, double Y) from, double now)
    {
        var rolled = part.Hit.Select(h => (h.Type, Amount: (double)Roll((h.Minimum, h.Maximum)))).Where(h => h.Amount > 0).ToList();
        if (rolled.Count == 0) return [];
        var parts = DamagePoe2.From(t => rolled.Where(r => TypeOf(r.Type) == t).Sum(r => r.Amount));
        if (c.Cast.Gem is { } gem) parts = SupportsPoe2.Modifiers(gem, c.Cast.Supports).Apply(parts, conditions: MinionHitConditions(m, i, now), pierced: _hitPierced, area: part.Flags.Contains("is_area_damage"));
        return CompanionDeals(m, parts, i, ((int)from.X, (int)from.Y), SpellHitFlags(rolled.Select(r => r.Type).Distinct()), now);
    }

    private List<byte[]> CompanionDeals(Minion m, DamagePoe2 parts, int i, (int X, int Y) from, ushort flags, double now)
    {
        if (parts.Total <= 0 || !MonsterAlive(i)) return [];
        var had = m.Casting;
        m.Casting = parts;
        try
        {
            Provoke(i, m.Id);
            var at = MonsterCell(i, now);
            return [TrackHit(InstanceSkillsPoe2.ActionHit(m.Id, MonsterId(i), flags, InstanceSkillsPoe2.HitAngle(at.X - from.X, at.Y - from.Y)), i, now),
                .. MinionDamagesMonster(m, i, WholeHit(parts.Total), now)];
        }
        finally { m.Casting = had; }
    }
}
