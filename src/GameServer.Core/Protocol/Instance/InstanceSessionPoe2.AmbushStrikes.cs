using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The dagger strikes that are another attack when they are Ambushing.
/// <list type="bullet">
/// <item>Dagger Stab, Blade of Night and Shadow Assault dash to their target then, and only then: the client adds the dash range to their
/// reach when the action can ambush (0x141f20ae0; 0x14167d620, 0x1420348e0). Viper Strike always does.</item>
/// <item>Blade of Night then strikes with its next stat set (0x142002d70): both weapons, its own speed instead of the one for two weapons,
/// and "all enemies within a wide swathe": the cone of its clip, or without clips the half circle ahead (inferred), both as far as the third
/// set's melee_range_+ reaches (inferred). Every
/// enemy hit is engulfed: "Triggering Grasp of Darkness".</item>
/// <item>Shadow Assault performs its final strike at once (active_skill_skips_to_final_strike_when_ambushing; 0x142034520).</item>
/// <item>Viper Strike triggers Virulent Burst when it dashed: its target is within the dash's reach but out of its own (0x141fe4f20).
/// An Ambushing one that hits empowers the next melee attacks for base_osm_duration (0x141fe5120): each triggers a burst at the first
/// enemy it hits. Inferred: its second stat set, with the longer reach, is the Ambushing strike's; every melee attack spends one,
/// one that hits nothing too.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BladeOfNight = "BladeOfNightPlayer", ViperStrike = "ViperStrikePlayer", VirulentBurst = "TriggeredViperStrikeNovaPlayer",
        BurstsAfterAmbush = "viper_strike_on_first_hit_from_stealth_empower_the_next_X_melee_attacks_to_trigger_poison_nova",
        SkipsWhenAmbushing = "active_skill_skips_to_final_strike_when_ambushing";

    private int _burstsLeft;
    private double _burstsUntil;
    private uint? _burstingUse;   // the attack that such a burst empowers now

    /// <summary>The melee attacks that Viper Strike still empowers.</summary>
    internal int BurstingAttacks(double now) { lock (_lock) return now < _burstsUntil ? _burstsLeft : 0; }

    // How far a strike at a monster dashes to it.
    private int StrikeDash(Poe2Gems.Gem gem, uint skillId) =>
        gem.Effect.Id is "MeleeDaggerPlayer" or "MeleeDaggerDaggerPlayer" or BladeOfNight or "ShadowAssaultPlayer" && !Ambushes(skillId) ? 0 : DashRange(gem);

    // The stat set of an Ambushing strike; 0: its usual one.
    private static int AmbushSet(Poe2Gems.Effect effect) => effect.Id is BladeOfNight or ViperStrike ? 1 : 0;

    // What the Ambushing set's speed makes of the attack's time.
    private double AmbushTime(uint skillId)
    {
        if (!Ambushes(skillId) || GemOf(skillId)?.Gem.Effect is not { Id: BladeOfNight } effect) return 1;
        bool dual = MainHandUsable && OffHandUsable(skillId);
        double Speed(int set) => (1 + effect.Stat(null, set, "active_skill_attack_speed_+%_final") / 100.0)
            * (dual ? 1 + effect.Stat(null, set, "active_skill_attack_speed_+%_final_while_dual_wielding") / 100.0 : 1);
        return Speed(0) / Speed(1);
    }

    // Blade of Night's swathe, from where the dash ends.
    private void AddSwathe(AttackUse use, (int X, int Y) from, (int X, int Y) aim, (int X, int Y)? dashed, double at, double seconds, int stun)
    {
        var (min, max) = use.Damage(1);
        int range = SetRange(use, 2);
        var swing = SwingOf(BladeOfNight, seconds, aim, range, 0, 1);
        // With the clip's cone nothing but what that covers; a swing that is not single strikes all within the radius as well.
        _skillHits.Add(new(at, dashed ?? from, null, AreaCells(range) + AreaSlack, swing is not null, min, max, stun, dashed, 0, Use: use, Set: 1,
            Swing: swing) { Cone = (aim, Math.PI / 2) });
    }

    // A use of any skill: a melee attack spends one of the bursts.
    private void SpendBurst(uint skillId, bool melee, double now)
    {
        (_burstingUse, _strikeClip) = (null, default);
        if (!melee || _burstsLeft <= 0 || now >= _burstsUntil) return;
        _burstsLeft--;
        _burstingUse = skillId;
    }

    // After a hit of one of these strikes, or of an attack that Viper Strike empowers, on the i-th monster.
    private IEnumerable<byte[]> AfterAmbushStrike(AttackUse use, int i, double now)
    {
        if (use.Actor is not null || use.WithShades) return [];
        var sent = new List<byte[]>();
        if (use.Gem.Effect.Id == BladeOfNight) sent.AddRange(Engulf(use.SkillId, i, now));
        if (!use.Once.Burst && (use.Bursts || use.Dashes && use.Gem.Effect.Id == ViperStrike))
        {
            use.Once.Burst = true;
            sent.AddRange(Burst(use.Bursts ? _burstsFrom : use.SkillId, i, now));
        }
        if (use.Ambushing && !use.Once.Empowers && use.Value(1, BurstsAfterAmbush) is > 0 and var attacks)
        {
            use.Once.Empowers = true;
            (_burstsLeft, _burstsUntil, _burstsFrom) = (attacks, now + use.Value(1, "base_osm_duration") / 1000.0, use.SkillId);
        }
        return sent;
    }

    // The clip of the last strike when it is another than its usual: the dash's (animation 0 of the three, 0x142002eb0; 1 of Viper Strike), and
    // from Stealth Viper Strike's own (2, with the dash 4: 0x141fe50a0).
    private (string? Effect, string? Suffix) _strikeClip;

    private static string? StrikeClip(AttackUse use) => use.Gem.Effect.Id switch
    {
        ViperStrike when use.Ambushing => use.Dashes ? "|dashhidden" : "|hidden",
        ViperStrike or "MeleeDaggerPlayer" or "MeleeDaggerDaggerPlayer" or "ShadowAssaultPlayer" when use.Dashes => "|dash",
        // Blade of Night's plays it whenever the target is within the dash (0x142002e81).
        BladeOfNight when use.Ambushing => "|dash",
        _ => null,
    };

    private uint _burstsFrom;   // the Viper Strike that empowered them

    private IEnumerable<byte[]> Burst(uint viper, int i, double now)
    {
        if (SecondEffect(viper, VirulentBurst) is not { } burst || TriggeredUse(viper, burst, now) is not { } use) return [];
        var at = MonsterCell(i, now);
        return [.. ShowTriggered(viper, burst, at), .. AttackArea(use, 0, at, SetRadius(use, 0), now)];
    }
}
