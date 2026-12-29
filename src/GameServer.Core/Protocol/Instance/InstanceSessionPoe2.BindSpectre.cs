using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Bind Spectre: "Capture the spirit of a defeated monster, transforming this gem to instead allow you to summon the monster's ghost
/// as a Reviving Minion."
/// <list type="bullet">
/// <item>The corpse is consumed at the cast's release and the gem becomes "Spectre: {0}" (SkillGemSummonSpectre) in its slot, with its
/// level, quality and supports; the item names the monster (<see cref="Item.Tamed"/>, as a tamed beast's).</item>
/// <item>Which monsters: those not marked NotSpectre in MonsterVarieties, and of SpectreOverrides' those with a spectre
/// (data/poe2/monster-varieties.json "spectre"). Corpses of Unique monsters cannot be consumed (KeywordPopups Corpse).</item>
/// <item>The spectre is the monster, or its SpectreOverrides variety, at the gem's minion level, and comes and revives as the other
/// persistent minions; each reserves <see cref="SpectreSpirit"/>.</item>
/// </list>
/// A spectre uses its own playable direct attacks and spells, Soulrend and the Fabrication's curse aura. Summons, persistent grounds
/// and channelled skills are not started by the spectre AI.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BindSpectreEffect = "BindSpectrePlayer", SpectreEffect = "SummonSpectrePlayer";

    /// <summary>
    /// The Spirit one spectre reserves, by the monster's ExperienceMultiplier (percent): the client's 0x142b57100 (1.0, build 27491293),
    /// (it / 100) ^ 0.75 × 50, less 35 % up to 100, less an amount falling from 35 % to 0 from there to 180, at least 10.
    /// </summary>
    public static int SpectreSpirit(int experience)
    {
        float spirit = MathF.Pow(experience / 100f, 0.75f) * 50f;
        if (experience <= 100) spirit *= 0.65f;
        else if (experience <= 180) spirit *= (100 + Math.Clamp((int)(-35 + 35 * ((experience - 100f) / 80f)), -35, 0)) / 100f;
        return Math.Max(10, (int)spirit);
    }

    // Without a monster in the gem it summons nothing and costs nothing.
    private int SpectreIn(byte slot) => TamedIn(slot) is { } monster ? SpectreSpirit(monster.ExperienceMultiplier) : 0;

    // The corpse to bind: the one clicked, else the nearest to the aim, of those whose monster can be a spectre.
    private Corpse? PickSpectre(uint? target, (int X, int Y) at, double now)
    {
        var all = AllCorpses(now).Where(c => c.Index >= 0 && _monsters[c.Index].Variety is { Spectre: not 0 }).ToList();
        if (target is uint id && all.Find(c => c.Id == id) is { } clicked) return clicked;
        return all.Where(c => Distance(c.Cell, at) <= CorpsePickCells).MinBy(c => Distance(c.Cell, at));
    }

    private IEnumerable<byte[]> BindSpectre(uint skillId, Corpse corpse, double now)
    {
        byte slot = (byte)InstanceGemsPoe2.SlotOf(skillId);
        if (!UsableCorpse(corpse.Index) || _monsters[corpse.Index].Variety is not { Spectre: not 0 } variety
            || !_gems.TryGetValue(slot, out var g) || g.Gem.Effect.Id != BindSpectreEffect
            || _gemTable.Gems.FirstOrDefault(x => x.Effect.Id == SpectreEffect) is not { } spectre
            || _itemTypesByHash.GetValueOrDefault(spectre.Hash) is not { } type
            || GemInventory(slot).Items.FirstOrDefault(e => e.Item.TypeHash == g.Gem.Hash) is not { } held) return [];
        var sent = ConsumeCorpse(corpse, skillId, now).ToList();
        var item = SlotItem(slot);
        _gemItems[slot] = item with
        {
            TypeHash = spectre.Hash, Components = type.Components, VisualIdentity = type.VisualIdentity, GemExperience = spectre.ItemExperience(g.Level),
            Tamed = new(variety.Spectre, (byte)MonsterRarity.Normal, []),
        };
        _gems[slot] = (spectre.As(item, AddedGemQuality()), g.Level);
        sent.AddRange(RenewSlottedGem(held.Id, slot));
        sent.Add(SkillListUpdate([skillId]));
        GemsAndItemsChanged();
        return sent;
    }

    // A bound caster can have only a ranged action. Its attack values let it move and choose a target;
    // only a recorded, playable melee slot may be used for a fallback swing.
    private static Poe2Monsters.Attack? FightingAttack(Minion m) =>
        AttackOf(m) ?? m.SpectreRange;

    private static bool SpectreCanSwing(Minion m) => SpectreCanSwing(m.Monster);

    private static bool SpectreCanSwing(Poe2Monster monster) => monster is { Attack: { } attack, NoSwing: false }
        && (monster.Kit is not { } kit || (!kit.SuppressBasicSwing && !kit.BasicShot && !kit.BasicShape
            && attack.SkillId == kit.MeleeSkillId && (kit.Moves.Any(x => x.SkillId == attack.SkillId && x.Generic)
                || kit.Own?.Skill is { Role: "move", Active: "companion_bear_maul" })));

    // Only dash attacks whose full landing geometry is known. Keep the animation-checked Move as
    // the authority. CompanionMoves alone can contain a dropped clip.
    private static CompanionMove? SpectreLeap(Minion m, MonsterMove move) => SpectreLeap(m.Monster, move);

    // What a spectre may start of its own accord: no part, no command, nothing without a record, and nothing that belongs to its death.
    private static bool SpectreStarts(MonsterKit kit, MonsterMove x) => !x.Generic && !x.Channels && !x.EndsIt && x.SkillId != kit.Command?.SkillId
        && !kit.EndsUser.Contains(x.SkillId) && kit.Records.Any(r => r.Id == x.SkillId);

    // How far a shape that lies round its user or before it reaches; null when it takes nothing ahead at all. Its MaxCells is only
    // how far off a wild monster may be to begin it.
    private static int? SpectreShapeReach(Poe2Monster monster, MonsterMove x) => x is not { Kind: MonsterMoveKind.Area, Released: null, Geometry: { } shape } ? (int)x.MaxCells
        : Poe2GeometryAttack.StartsFrom(shape, null, monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1, null, 0, 40)?.Far;

    /// <summary>Whether a variety's skills give its spectre something to fight with by itself: a swing, or a move of its own that deals
    /// damage. Its curse aura and its damaging ground count too.
    /// Without any it keeps its plain attack (<see cref="Poe2MonsterSkills.Equip"/>), as before it carried skills.</summary>
    internal static bool SpectreFights(Poe2Monster monster) => SpectreCanSwing(monster) || monster.Kit is { } kit
        && (SpectreRevival(monster) is not null || IsVineSlam(kit)) || monster.Kit is { } moves && SpectreStrikesByMoves(monster, moves);

    private static bool IsVineSlam(MonsterKit kit) => kit.Own?.Skill is { Id: "GAFungusBehemothVineSlam", GeometryShape: not null };

    private static bool SpectreStrikesByMoves(Poe2Monster monster, MonsterKit kit) => kit.Moves.Any(x => SpectreStarts(kit, x)
        && (SpectreLeap(monster, x) is not null || IsFabricationAura(x) || !x.CarriesItself && IsSpectreGround(monster, x) && x.Ground!.Stat("ground_tar_art_variation") <= 0
            || !x.CarriesItself && (x.Damage.Max > 0 || IsSpectreSoulrend(x)) && x.Kind switch
        {
            MonsterMoveKind.Melee => monster.Attack is not null && kit.CompanionMoves.Any(o => o.SkillId == x.SkillId && o.Kind == CompanionMoveKind.Strike),
            MonsterMoveKind.Area => SpectreShapeReach(monster, x) is not null,
            MonsterMoveKind.Projectile or MonsterMoveKind.Mortar => x.Shot is { DealsNothing: false, Volley: not null },
            _ => false,
        }));

    // Whether a use begun now takes a target that stays: its shape from where the spectre stands, and its shot by the clip its next
    // action plays. A volley leaves from the clip's contact and flies on beside the line to the target, so it can pass a slender one.
    // One that has no swing to take instead shoots all the same.
    private bool SpectreTakes(Minion m, MonsterMove x, int target, (int X, int Y) at, (int X, int Y) aim, double now)
    {
        double scale = m.Monster.Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1;
        if (x is { Kind: MonsterMoveKind.Area, Released: null, Geometry: { } around } && !SpectreWavePart(m, x, out _, out _))
            return around.WithMoreArea(AllyAreaModifier(m, now)).Place(at, aim, scale) is { } cast
                && Poe2GeometryAttack.Steps(cast).Any(s => Poe2GeometryAttack.Contains(cast, aim, MonsterBody(target).TargetingSize, s.Band));
        if (x is not { Kind: MonsterMoveKind.Projectile, CarriesItself: false, Shot.Volley: { } original } || !SpectreCanSwing(m)) return true;
        var volley = TamedVolley(m, original);
        var swing = ClockedSwing(m.Monster, x.Animation, at, aim, (int)Math.Round(x.ActionSeconds * 1000), melee: false, UpcomingSequence(m.Id));
        int contacts = swing is { ContactsSeconds.Count: > 0 and var clip } ? clip : 1, fired = 0;
        for (int n = 0; n < contacts; n++)
        {
            var place = swing?.ContactsAt is { } places && n < places.Count && places[n] is { } p ? ((float X, float Y)?)(p.X * (float)scale, p.Y * (float)scale) : null;
            var flights = volley.Fly(at, aim, contacts, fired, place, ShotOpen());
            fired += flights.Count;
            if (flights.Any(f => ProjectileTouches(target, f.Start, Poe2Projectiles.StartRadius, now) || f.Cells.Any(c => ProjectileTouches(target, c, volley.CollisionRadius, now)))) return true;
        }
        return false;
    }

    // One that cannot swing has to come as near as its own shapes need.
    private static double SpectreStopsAt(Minion m, double swing)
    {
        if (SpectreCanSwing(m) || m.Monster.Kit is not { } kit) return swing;
        var reaches = kit.Moves.Where(x => SpectreStarts(kit, x) && x is { Kind: MonsterMoveKind.Area, CarriesItself: false, Damage.Max: > 0 })
            .Select(x => SpectreShapeReach(m.Monster, x)).OfType<int>().ToList();
        return reaches.Count == 0 ? swing : Math.Min(swing, Math.Max(1, reaches.Max() - Poe2ClientReach.Player.TargetingSize));
    }

    private static CompanionMove? SpectreLeap(Poe2Monster monster, MonsterMove move)
    {
        if (move.Kind != MonsterMoveKind.Dash || monster is not { Attack: not null, Kit: { } kit }) return null;
        if (move.Active == "dash_to_target")
            return kit.CompanionMoves.FirstOrDefault(o => o.SkillId == move.SkillId && o.Kind == CompanionMoveKind.Leap)
                is { Parts.Count: > 0 } leap && leap.Skill.Parts?.Length == leap.Parts.Count &&
                leap.Parts.All(p => p.Damage.Max > 0) ? leap : null;

        // dash_attack_to_target stores the geometry on the hit part or in the kit's resolved landing.
        // Multi-contact combos, triggered spells and knockback-only rolls cannot use a single impact.
        if (move.Active != "dash_attack_to_target" || !move.Effect.Contains("Leap", StringComparison.Ordinal)
            || kit.Rows?.FirstOrDefault(s => s.Effect == move.Row) is not { } skill) return null;
        var impact = move.Landing ?? move;
        if (impact.Geometry is not { } shape || impact.Spell || impact.Damage.Max <= 0) return null;
        if (move.Landing is null && (skill.Parts is not [var single] || single != impact.HitEffect)) return null;
        return new CompanionMove(CompanionMoveKind.Leap, move.SkillId, skill, 0, move.RadiusCells, (0, 0))
            { Parts = [(impact.HitEffect ?? impact.Effect, shape, impact.Damage)] };
    }

    // Use only the kit's move list after the animation checks in Poe2MonsterSkills.Equip. Triggered
    // parts, commands and skills without a corresponding Actor record must never start on their own.
    // The choice is local: prefer ready cooldowns, then rotate ordinary casts and strikes with the swing.
    private List<byte[]>? SpectreActs(Minion m, Poe2Monsters.Attack attack, int target, (int X, int Y) at, double now)
    {
        if (target < 0 || m.Monster.Kit is not { } kit) return null;
        var aim = MonsterCell(target, now);
        if (!ShotLineClear(at, aim)) return null;
        double d = Distance(at, aim), reach = SwingReach(m, attack);
        // The vine's own attack is a triggered shape, not a standalone action. Its shape, damage
        // and attack time are known. Do not send a start for a clip that the actor does not have.
        if (kit.Own?.Skill is { Id: "GAFungusBehemothVineSlam", GeometryShape: { } shape } slam
            && attack.SkillId == kit.MeleeSkillId && d <= reach)
        {
            var sentVine = new List<byte[]>();
            if (m.Walk.Stop(now) is { } stop) sentVine.Add(SendWalk(m.Id, m.Walk, stop, now));
            double seconds = attack.AttackMs / 1000.0 / MinionSpeedMore(m, now);
            m.FreeAt = now + seconds;
            m.Following = false;
            Schedule(now + seconds * (attack.ContactMs > 0 ? (double)attack.ContactMs / attack.AttackMs : ContactPoint), t =>
            {
                if (m.Life > 0 && _minions.Contains(m) && ShotLineClear(MinionCell(m, t), aim))
                    ShapeHits(m, slam.Id, shape, MinionCell(m, t), aim, (attack.MinimumDamage, attack.MaximumDamage), t);
                return [];
            });
            return sentVine;
        }
        MonsterMove? chosen = null;
        CompanionMove? physical = null;
        int choices = 0;
        (int X, int Y)? corpseAim = null;
        foreach (var x in kit.Moves)
        {
            if (!SpectreStarts(kit, x) || now < m.MovesReady.GetValueOrDefault(x.SkillId, double.NegativeInfinity)) continue;
            (int X, int Y)? corpse = null;
            if (IsSpectreDetonation(x))
            {
                corpse = SpectreCorpse(m, x, at, aim, now);
                if (corpse is null) continue;
            }
            else if (!CastReaches(x, d, reach, true)) continue;
            // A shape is placed from its user: beyond it the use would hit nothing.
            else if (!SpectreTakes(m, x, target, at, aim, now)) continue;
            var action = SpectreLeap(m, x);
            if (action is null)
            {
                if (x.CarriesItself) continue;
                bool aura = IsFabricationAura(x), ground = GroundEffectsEnabled && IsSpectreGround(m, x);
                // Open with an attack. Reserve non-damaging tar for an enemy this caster already engaged.
                if (ground && x.Ground!.Stat("ground_tar_art_variation") > 0 && m.HitTarget != target) continue;
                if (x.Damage.Max <= 0 && !aura && !ground && !IsSpectreSoulrend(x)) continue;
                if (aura && (m.SpectreAura is not null || d > x.RadiusCells * MinionReach(m))) continue;
                if (x.Kind == MonsterMoveKind.Melee)
                {
                    action = kit.CompanionMoves.FirstOrDefault(o => o.SkillId == x.SkillId && o.Kind == CompanionMoveKind.Strike);
                    if (action is null || m.Monster.Attack is null) continue;
                }
                else if (!aura && !ground && corpse is null && x.Kind != MonsterMoveKind.Area && !(x.Kind is MonsterMoveKind.Projectile or MonsterMoveKind.Mortar
                    && x.Shot is { DealsNothing: false, Volley: not null })) continue;
            }
            if (chosen is not null && chosen.CooldownSeconds > 0 && x.CooldownSeconds <= 0) continue;
            if (x.CooldownSeconds > 0 && chosen is { CooldownSeconds: <= 0 }) choices = 0;
            if (++choices == 1 || _random.Next(choices) == 0) (chosen, physical, corpseAim) = (x, action, corpse);
        }
        if (chosen is null || (chosen.CooldownSeconds <= 0 && d <= reach && SpectreCanSwing(m) && _random.Next(choices + 1) == 0))
            return null;
        m.Following = false;
        var sent = physical is null ? BeastUses(m, chosen, target, at, now, corpseAim) : CompanionUses(m, physical, attack, target, at, now);
        if (SharedCooldowns && chosen.CooldownGroup > 0 && m.MovesReady.TryGetValue(chosen.SkillId, out double ready))
            foreach (var move in kit.Moves)
                if (move.CooldownGroup == chosen.CooldownGroup && move.CooldownSeconds > 0)
                    m.MovesReady[move.SkillId] = Math.Max(ready, m.MovesReady.GetValueOrDefault(move.SkillId));
        return sent;
    }

    // DoubleSlash has no contact event. Each named strike starts its own expanding rectangle
    // with a separate multiplier. The empty action is not itself a third hit at the target.
    private void SpectreLacerate(Minion m, MonsterMove move, (int X, int Y) aim, double now, double speed)
    {
        string id = m.Monster.VarietyId;
        if (move.Animation is not { } key || m.Monster is not { Attack: { } attack, Kit.Rows: { } rows } ||
            AnimationClips.KeyLengthMs(id, key) is not int ms || ms <= 0 ||
            AnimationClips.KeyEventMs(id, key, "right") is not [var rightAt] ||
            AnimationClips.KeyEventMs(id, key, "left") is not [var leftAt] ||
            rightAt < 0 || leftAt <= rightAt || leftAt > ms ||
            rows.FirstOrDefault(r => r.Id == "GASabreSpiderLacerateRight" && r.Role == "part") is not { GeometryShape: { } } right ||
            rows.FirstOrDefault(r => r.Id == "GASabreSpiderLacerateLeft" && r.Role == "part") is not { GeometryShape: { } } left) return;

        double duration = (AnimationClips.TimesByClip(id, key) ? ms / 1000.0 : move.ActionSeconds) / speed;
        m.ActionEnds = m.FreeAt = now + duration;
        Strike(right, rightAt);
        Strike(left, leftAt);

        void Strike(Poe2MonsterSkills.Skill part, int contactMs)
        {
            var damage = Poe2MonsterSkills.Scaled(attack, 1 + part.Multiplier / 10000.0);
            Schedule(now + duration * contactMs / ms, t =>
            {
                if (!m.Held && m.Life > 0 && _minions.Contains(m) && ShotLineClear(MinionCell(m, t), aim))
                    ShapeHits(m, part.Id, part.GeometryShape!, MinionCell(m, t), aim, damage, t);
                return [];
            });
        }
    }

    private static bool IsSpectreGround(Minion m, MonsterMove x) => IsSpectreGround(m.Monster, x);

    private static bool IsSpectreGround(Poe2Monster monster, MonsterMove x)
    {
        if (x is not { Kind: MonsterMoveKind.Action, Active: GroundEffectSkillKind, Ground: { } skill }
            || skill.Id != x.Effect || skill.Stat("base_skill_effect_duration") <= 0) return false;
        if (skill.Stat("ground_tar_art_variation") > 0) return skill.Stat("base_movement_velocity_+%") < 0;
        return Poe2MonsterSkills.DotOf(skill, monster.Level, scale: 1)?.Type switch
        {
            "cold" => skill.Stat("ground_maelstrom_art_variation") > 0,
            "physical" => skill.Stat("ground_blood_art_variation") > 0,
            _ => false,
        };
    }

    private List<byte[]> SpectreGround(Minion m, MonsterMove x, (int X, int Y) aim, double now)
    {
        if (x.Ground is not { } skill
            || BossGroundSpec(skill.AsBossSkill(), aim, (0, 0), $"spectre:{m.Id}:{skill.Id}") is not { } spec) return [];
        // Use the same fallback radius as monster grounds when the table lists only an area modifier.
        double area = Math.Max(0, 1 + skill.Stat("base_skill_area_of_effect_+%") / 100.0);
        spec = spec with { Hostile = false, RadiusCells = spec.RadiusCells * Math.Sqrt(area) * MinionReach(m) };
        if (spec.Type == "Tar")
            return [.. AddGround(spec with { MovementPenalty = -skill.Stat("base_movement_velocity_+%") }, now)];
        if (Poe2MonsterSkills.DotOf(skill, m.Monster.Level, scale: 1) is not { } dot) return [];
        string key = dot.Type == "cold" ? "ground:Vortex:Cold" : "ground:Blood:Physical";
        return [.. AddGround(spec with
        {
            Seconds = dot.Seconds,
            Stand = (i, t) => As(m, x, () => SpellAddDot(i, key,
                dot.PerSecond * MinionDamageMoreOn(m, i, t), t + GroundTickSeconds, t))
        }, now)];
    }

    // Tar changes movement on the patch only. It neither applies Hinder nor stacks with itself.
    private double SpectreTarSlow(int i, double now)
    {
        int penalty = 0;
        foreach (var ground in _grounds)
            if (!ground.Spec.Hostile && ground.Spec.MovementPenalty > penalty && now < ground.Ends
                && Covers(ground, MonsterPosition(i, now), now))
                penalty = ground.Spec.MovementPenalty;
        return penalty > 0 ? 1 - penalty / 100.0 * MonsterSlowShare(i) : 1;
    }

    private static bool IsSpectreSoulrend(MonsterMove x) => x is
        { Kind: MonsterMoveKind.Projectile, Active: "monster_soulrend", Dot.Type: "cold" or "physical" };

    private List<byte[]> SpectreSoulrend(Minion m, MonsterMove move, IEnumerable<int> targets, double now)
    {
        var sent = new List<byte[]>();
        if (m.Monster.Kit?.Rows?.FirstOrDefault(s => s.Effect == move.Row) is not { } skill
            || Poe2MonsterSkills.DotOf(skill, m.Monster.Level, scale: 1) is not { } dot) return sent;
        string key = dot.Type == "physical" ? "spectre_soulrend:Physical" : "spectre_soulrend:Cold";
        foreach (int i in targets)
        {
            if (!MonsterTargetable(i, now)) continue;
            Provoke(i, m.Id);
            sent.AddRange(SpellAddDot(i, key, dot.PerSecond * MinionDamageMoreOn(m, i, now),
                now + dot.Seconds, now));
        }
        return sent;
    }

    private static bool IsFabricationAura(MonsterMove x) => x is
        { Kind: MonsterMoveKind.Curse, Curse.Aura: true, Effect: "AzmeriFabricationDespair" or "AzmeriFabricationTemporalChains" or "AzmeriFabricationEnfeeble" };

    // One curse per target as for Blasphemy. Keep the first aura chosen by this spectre while
    // it lives. The hand-cast curse, player aura and banner still have priority over its aura.
    private static Debuff FabricationDebuff(MonsterCurse curse)
    {
        int Value(string stat) => curse.Stats.FirstOrDefault(p => p.Stat == stat).Value;
        string effect = curse.Buff switch
        {
            "curse_chaos_weakness" => "DespairPlayer",
            "curse_temporal_chains" => "TemporalChainsPlayer",
            _ => "EnfeeblePlayer"
        };
        var resist = new Dictionary<Poe2SkillKinds.Element, int>();
        if (Value("base_chaos_damage_resistance_%") is not 0 and var chaos) resist[Poe2SkillKinds.Element.Chaos] = chaos;
        return new Debuff(effect, Poe2SkillKinds.Kind.Curse, curse.Buff, double.PositiveInfinity,
            1 + Value("damage_+%_final_from_enfeeble") / 100.0, 1 + Value("action_speed_+%_final_from_temporal_chains") / 100.0, resist)
            { OthersSlower = -Value("buff_time_passed_+%_other_than_temporal_chains") };
    }

    // ---- what a minion gem says of its own minions ----

    // A stat of the gem's main stat set for its minions, its quality included (the client counts the active_skill_minion_* ones in the
    // minion's own totals, 0x1427c5690 for the damage).
    private (Poe2Gems.Effect Effect, Poe2Gems.Combat? Combat)? GemStatsOf(uint skillId) =>
        SkillKind(skillId) is { } kind ? (kind.Gem.Effect, kind.Combat) : GemOf(skillId) is { } gem ? (gem.Gem.Effect, GemCombat(skillId)) : null;   // Unearth is no "kind"

    private int MinionGemStat(uint skillId, string stat)
    {
        if (skillId == 0 || GemStatsOf(skillId) is not { } of) return 0;
        // A level's stats stand in its set; the few that Combat.Stats repeats are the same ones, as its supports left them.
        return (of.Effect.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0)
            + (of.Combat is not { } level ? 0 : level.Stats.TryGetValue(stat, out int own) ? own : level.Sets?.FirstOrDefault(x => x.Set == 0)?.Stats.GetValueOrDefault(stat) ?? 0);
    }

    // The gem's more damage of its minions. active_skill_hidden_minion_damage_+%_final (a spectre's and a tamed beast's 25) stands in
    // no text and in none of the client's sums; that the server counts it as the shown one is inferred from its name.
    private double MinionGemDamage(uint skillId) => Math.Max(0, 1 + MinionGemStat(skillId, "active_skill_minion_damage_+%_final") / 100.0)
        * Math.Max(0, 1 + MinionGemStat(skillId, "active_skill_hidden_minion_damage_+%_final") / 100.0);
}
