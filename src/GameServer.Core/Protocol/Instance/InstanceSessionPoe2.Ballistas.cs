using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The ballista totems (KeywordPopups Totem: "use skills for you ... their skills benefit from your stats"; build 27491293). The gem
/// raises the totem; a ballista fires a skill of its own (skill_used_by_totem), with the gem's level, quality and supports, the
/// player's stats and the crossbow's damage and time over the skill's attack speed:
/// <list type="bullet">
/// <item>Artillery Ballista (action RipwireArrow, 0x141f7b310): base_number_of_projectiles strikes on one spot, each on everything in the
/// skill's radius. The first comes the longer of 0.5 s over arrow_rain_fall_speed_+% (that time at most 2.4-fold) and 0.4 of the attack's
/// time after the shot (0x141f1f150), the next each 0.13 s over their number later (0x141f7bcc0). Inferred: that speed is made of the
/// ballista's own attack speed, the one its shots take, as every calculator runs on the object that acts.</item>
/// <item>Siege Ballista (Siege Cascade's action with siege_cascade_is_artillery_ballista, 0x141d20c00): the first bolt at the aim, the
/// others at a rolled whole distance of 5 to the tertiary radius and a rolled angle from it; they fall and explode as Siege Cascade's.</item>
/// <item>Mortar Cannon (SupportMortarCannonPlayer): the socketed Grenade skills with 50 % less damage and attack speed and +200 %
/// cooldown recovery, each with its own cooldown and uses. Their base cooldowns add to the gem's (0x142795240), half their mana to its
/// cost (0x142766010).</item>
/// </list>
/// Inferred, as the monster AI files are not in the client's bundles: it shoots at the nearest enemy between projectile_minimum_range
/// and base_totem_range with a free way (none for a shot into the sky), and a cannon takes the first grenade that is ready. The clip's
/// contact is UpwardBallista.ao's.
/// </summary>
public static class BallistasPoe2
{
    public const string Artillery = "ArtilleryBallistaProjectilePlayer", Siege = "SiegeBallistaProjectilePlayer", MortarCannon = "MetaMortarCannonPlayer";

    /// <summary>SupportMortarCannonPlayer: support_grenade_ballista_damage_+%_final and _attack_speed_+%_final, base_cooldown_speed_+%,
    /// meta_totem_support_mana_cost_+%_final.</summary>
    public const double MortarDamage = 0.5, MortarSpeed = 0.5, MortarMana = 0.5;
    public const int MortarRecovery = 200;

    /// <summary>When the ballista's clip lets go (UpwardBallista.ao, attack_01 to attack_04 and ripwire_01 to _04).</summary>
    public const double ContactSeconds = 0.0795;

    /// <summary>A level's values of the gem with what its sockets add: a Mortar Cannon's grenades (the base values of their levels).</summary>
    public static Poe2Gems.Combat? WithSockets(Poe2Gems.Gem gem, Poe2Gems.Combat? combat, IEnumerable<(Poe2Gems.Gem Gem, int Level)>? sockets)
    {
        if (gem.Effect.Id != MortarCannon || combat is null || sockets is null) return combat;
        var grenades = sockets.Where(s => IsMortarGrenade(s.Gem)).Select(s => s.Gem.At(s.Level)?.Combat).OfType<Poe2Gems.Combat>().ToList();
        return grenades.Count == 0 ? combat : combat with
        {
            Mana = combat.Mana + (int)(grenades.Sum(c => c.Mana) * MortarMana), CooldownMs = combat.CooldownMs + grenades.Sum(c => c.CooldownMs),
        };
    }

    /// <summary>A skill the cannon takes (SupportMortarCannonPlayer's AllowedActiveSkillTypes: Grenade; Meta is excluded).</summary>
    public static bool IsMortarGrenade(Poe2Gems.Gem gem) => gem.Kind != Poe2Gems.SupportKind && gem.Effect.Is("Grenade") && !gem.Effect.Is("Meta");

    /// <summary>When Artillery Ballista's k-th strike of n lands, in seconds after the shot.</summary>
    public static double Strike(int k, int n, double fallSpeed, double seconds)
    {
        double slower = Math.Clamp(1 / Math.Max(0.001, fallSpeed), 0, 2.4);
        return Math.Max(0.5 * slower, 0.4 * seconds) + k * 0.13 / Math.Max(1, n) * slower;
    }
}

public sealed partial class InstanceSessionPoe2
{
    // A skill a ballista uses: what it takes from the gem that raised it, and when all its uses are there again (a grenade's).
    internal sealed class BallistaSkill(Poe2Gems.Gem gem, Poe2Gems.Combat combat, SkillModifiers modifiers, AttackPoe2 weapon, IReadOnlyList<(uint Key, int Value)>? hand, uint record)
    {
        public Poe2Gems.Gem Gem { get; } = gem;
        public Poe2Gems.Combat Combat { get; } = combat;
        public SkillModifiers Modifiers { get; } = modifiers;
        public AttackPoe2 Weapon { get; } = weapon;
        public IReadOnlyList<(uint Key, int Value)>? Hand { get; } = hand;
        public uint Record { get; } = record;
        public double Seconds, More = 1, CooldownSeconds, FullAt;
        public int Uses = 1;

        public bool Ready(double now) => CooldownSeconds <= 0 || FullAt - now <= CooldownSeconds * (Uses - 1) + 1e-9;
        public void Spend(double now) { if (CooldownSeconds > 0) FullAt = Math.Max(now, FullAt) + CooldownSeconds; }
    }

    // The skills of the gem's ballista with the main hand's record: its own shot, or the grenades in its sockets.
    private List<BallistaSkill> BallistaSkills(uint skillId, Poe2SkillKinds.Info info, GrantedSkillPoe2 hand)
    {
        var skills = new List<BallistaSkill>();
        if (GemOf(skillId) is not { } own) return skills;
        var sockets = SupportsOf(own.Slot);
        bool mortar = own.Gem.Effect.Id == BallistasPoe2.MortarCannon;
        List<(Poe2Gems.Gem Gem, int Level)> supports = [.. sockets.Where(s => s.Gem.Kind == Poe2Gems.SupportKind)];
        IEnumerable<(Poe2Gems.Gem? Gem, int Level)> shots = mortar ? sockets.Where(s => BallistasPoe2.IsMortarGrenade(s.Gem)).Select(g => ((Poe2Gems.Gem?)g.Gem, EquippedLevel(g.Gem, g.Level)))
            : [(BoltGem(info.Shot!, own.Gem.Quality), own.Level)];   // GemOf has the added levels in it
        foreach (var (shot, level) in shots)
        {
            if (shot is null || InstanceGemsPoe2.SupportedCombat(shot, level, supports, TotemPlayerStats()) is not { } combat) continue;
            var m = SupportsPoe2.Modifiers(shot, supports, SkillPlayerStats());
            // "Attacks used by Ballistas have {0}% increased Attack Speed": in the one sum of the attack speed (0x14270c1cd).
            m.AttackSpeedIncrease += TotemStat(m, "totem_skill_attack_speed_+%") + TotemStat(m, "totem_skill_skill_speed_+%") + BagStat("ballista_attack_speed_+%");
            double radius = m.RadiusMultiplier;
            m.AreaIncrease += TotemStat(m, "totem_skill_area_of_effect_+%") + own.Gem.Quality
                * own.Gem.QualityStats.Where(q => q.Stat == "totem_skill_area_of_effect_+%").Sum(q => q.Permille) / 1000;
            // The combat has the radius of the supports already.
            if (m.RadiusMultiplier / radius is var wider and not 1)
                combat = combat with { Hits = [.. combat.Hits.Select(h => h with { Radius = (int)Math.Round(h.Radius * wider, MidpointRounding.AwayFromZero) })] };
            if ((AttackPoe2.Of(hand with { Stats = InstanceGemsPoe2.SupportedStats(hand.Stats, m) }) ?? AttackPoe2.Of(hand)) is not { } weapon) continue;
            skills.Add(new(shot, combat, m, weapon, hand.Stats, ActorSkillsPoe2.FirstSkillId + (uint)skills.Count)
            {
                Seconds = weapon.AttackMs / 1000.0 * 100 / Math.Max(1, 100 + combat.AttackSpeed) * m.ActionTimeMultiplier(attack: true) / (mortar ? BallistasPoe2.MortarSpeed : 1),
                More = mortar ? BallistasPoe2.MortarDamage : 1,
                Uses = Math.Max(1, combat.Uses),
                CooldownSeconds = mortar ? combat.CooldownMs / 1000.0 / (Math.Max(0.01, 1 + (m.CooldownRecoveryIncrease + PlayerCooldownRecovery() + BallistasPoe2.MortarRecovery + SkillCooldownPoe2.SkillStats(shot, level).GetValueOrDefault("base_cooldown_speed_+%")) / 100.0) * m.CooldownRecoveryMore) : 0,
            });
        }
        return skills;
    }

    private IEnumerable<byte[]> PlaceBallista(uint skillId, (int X, int Y) cell, double now)
    {
        if (_playerLife <= 0 || SkillKind(skillId) is not { Info: { Variety: { } variety } info } kind
            || SkillMinionType(variety, kind.Combat) is not { } type || TotemWeapon is not { } hand) yield break;
        var skills = BallistaSkills(skillId, info, hand);
        if (skills.Count == 0) yield break;
        var m = GemModifiers(skillId);
        // Its object has the records of what it fires.
        var attacks = skills.Select(s => new Poe2Monsters.Attack(s.Weapon.MinimumDamage, s.Weapon.MaximumDamage, (int)Math.Round(s.Seconds * 1000), s.Weapon.Range,
            s.Gem.At(LevelOf(s))?.EffectsPerLevelRow ?? 0, s.Gem.At(LevelOf(s))?.StatSetRows is [var main, ..] ? main : 0,
            AdditionalStatSetRows: s.Gem.At(LevelOf(s))?.StatSetRows is { Count: > 1 } rows ? [.. rows.Skip(1)] : null, SkillId: s.Record)
            {
                // How fast its strikes fall, which the client's action reads and no calculator of the client's makes (Poe2RainFall).
                SkillStats = s.Gem.Effect.Id == BallistasPoe2.Artillery && Poe2RainFall.Percent(s.Modifiers, s.Combat.AttackSpeed, 0) is not 0 and var fall ? [(Poe2RainFall.SpeedStat, fall)] : null,
            }).ToList();
        type = type with { Attack = attacks[0], Object = type.Object with { Skills = [.. attacks.Select(Poe2Monsters.Skill)] } };
        foreach (var msg in RaiseTotem(skillId, kind, type, m, cell, 1, null, now, t => t.Ballista = skills)) yield return msg;

        int LevelOf(BallistaSkill s) => s.Gem.Levels.FirstOrDefault(l => ReferenceEquals(l.Combat?.Hits, s.Combat.Hits))?.GemLevel ?? kind.Level;
    }

    private IEnumerable<byte[]> DecideBallista(Minion m, IReadOnlyList<BallistaSkill> skills, (int X, int Y) at, double now)
    {
        if (skills.FirstOrDefault(s => s.Ready(now)) is not { } skill) yield break;
        bool sky = !skill.Gem.Effect.Is("Grenade");
        double least = skill.Gem.Effect.Sets is [var set, ..] ? set.Stats.GetValueOrDefault("projectile_minimum_range") : 0;
        int best = Enumerable.Range(0, _monsters.Count)
            .Where(i => MonsterTargetable(i, now) && Distance(at, MonsterCell(i, now)) is var d && d >= least && d <= m.TotemRange
                && (sky || ShotOpen() is not { } open || GridPath.Clear(open, at, MonsterCell(i, now))))
            .DefaultIfEmpty(-1).MinBy(i => i < 0 ? 0 : Distance(at, MonsterCell(i, now)));
        m.Target = best;
        if (best < 0 || !PayTotemUse(m.SkillId, skill.Combat, out var paid)) yield break;
        foreach (var msg in paid) yield return msg;
        var aim = MonsterCell(best, now);
        ushort sequence = NextActionSequence(m.Id);
        double seconds = skill.Seconds * TotemEscalation(m, now);
        skill.Spend(now);
        m.FreeAt = now + seconds;
        var use = WithPlayerDamage(new AttackUse(m.SkillId, skill.Gem, skill.Combat, skill.Weapon, skill.Modifiers, false) { ByTotem = true, ByBallista = true }, now, skill.Hand);
        use = (skill.More == 1 ? use : Weaker(use, skill.More) with { More = use.More * skill.More }) with { Sequence = sequence, Actor = m.Id, Seconds = seconds };
        FireBallista(use, at, aim, now + BallistasPoe2.ContactSeconds, seconds);
        Provoke(best, m.Id);
        yield return InstanceSkillsPoe2.ActionStarted(m.Id, at.X, at.Y, aim.X, aim.Y, skill.Record, MonsterActionFlags, MonsterId(best), sequence);
    }

    private void FireBallista(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double at, double seconds)
    {
        int count = Math.Max(1, (use.Combat?.Hits is [var hit, ..] ? hit.Projectiles : 1) + use.Modifiers.AdditionalProjectiles);
        switch (use.Gem.Effect.Id)
        {
            case BallistasPoe2.Artillery:
                double fall = Poe2RainFall.Factor(RainFallSpeed(use));
                for (int k = 0; k < count; k++)
                    Schedule(at + BallistasPoe2.Strike(k, count, fall, seconds), t => AttackArea(use, 0, aim, SetRadius(use, 0), t));
                break;
            case BallistasPoe2.Siege:
                FireAtSky(use, count, aim, at);
                break;
            default:
                GroundShot(use, use.Gem, use.Combat?.Hits ?? [], use.Weapon, from, (aim.X - from.X, aim.Y - from.Y), at, seconds);
                break;
        }
    }
}
