using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Blasphemy (1.0): "Turn socketed Curse skills into vile Auras, applying their effects to all nearby enemies". It reserves
/// blasphemy_base_spirit_reservation_per_socketed_curse (60) for each curse socketed. Its support effect gives the curses 50 to
/// 41 % less effect (support_blasphemy_curse_effect_+%_final, a factor of its own in the client's 0x14279b750) and 10 units of
/// radius on top of the curse's own; the curse has no delay and lasts while the enemy is inside.
/// Inferred: with one curse to a target (KeywordPopups Curse) the first socketed is the one applied, and the aura does not take
/// the place of a curse cast by hand.
/// Ezomyte Standard: "Your placed Banners apply the socketed Curse Skill to any enemies within their area", 55 to 36 % weaker by the
/// same stat; the reach is the banner's. It has no Spirit. Inferred: where both reach, Blasphemy's curse is the one applied.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BlasphemyEffect = "BlasphemyPlayer", EzomyteStandard = "CulturalBannerEzomytePlayer",
        SpiritPerCurse = "blasphemy_base_spirit_reservation_per_socketed_curse";
    private const double BlasphemyCheckSeconds = 0.1;

    private double _nextBlasphemy;
    private readonly Dictionary<int, Debuff> _blasphemed = [];   // the curse the aura holds on a monster

    /// <summary>What the skills socketed in a persistent gem add to its Spirit.</summary>
    public static int SocketedSpirit(Poe2Gems.Gem gem, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)>? sockets) =>
        gem.Effect.Id == EnduringLegacyEffect ? (gem.Effect.Sets?[0].Stats.GetValueOrDefault(SpiritPerBanner) ?? 0) * (sockets ?? []).Count(s => s.Gem.Effect.Is("Banner")) :
        gem.Effect.Id != BlasphemyEffect ? 0 : (gem.Effect.Sets?[0].Stats.GetValueOrDefault(SpiritPerCurse) ?? 0)
            * (sockets ?? []).Count(s => s.Gem.Kind != Poe2Gems.SupportKind && s.Gem.Effect.Is("AppliesCurse"));

    // The skill's own base_reservation_efficiency_+% (its quality).
    private static int OwnEfficiency(Poe2Gems.Gem gem, int level) => SkillCooldownPoe2.SkillStats(gem, level).GetValueOrDefault("base_reservation_efficiency_+%");

    private int ReservationOf(byte slot, (Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info) k, int? minions = null) =>
        NoReservation(k.Gem.Effect, PassiveStatBag()) || GemModifiers(PersistentSkillId(slot)).Stat(LifePerSpirit) > 0 ? 0 :
        k.Gem.Effect.Id == TamedBeastEffect ? TamedReservation(slot, k.Gem, k.Combat) :
        k.Gem.Effect.Id == SpectreEffect ? Reservation(k.Info, k.Combat with { Spirit = SpectreIn(slot) },
            Poe2PassiveStats.ReservationEfficiency(PassiveStatBag(), k.Gem.Effect.Types, OwnEfficiency(k.Gem, k.Level)), 0, minions) :
        Reservation(k.Info, k.Combat, Poe2PassiveStats.ReservationEfficiency(PassiveStatBag(), k.Gem.Effect.Types, OwnEfficiency(k.Gem, k.Level)), SocketedSpirit(k.Gem, SupportsOf(slot)), minions);

    // The auras that lay a curse, the nearest rule first: the curse, the middle and reach in cells, the highest level it takes.
    private List<(Debuff Debuff, (int X, int Y) From, double Radius, int MaximumLevel)> CurseAuras(double now)
    {
        List<(Debuff, (int, int), double, int)> auras = [];
        if (_playerLife <= 0) return auras;
        if (SocketedCurse(BlasphemyEffect) is var (own, curse, meta, modifiers))
            auras.Add((own, Walk.Cell(now), AreaCells(curse.Stat("active_skill_base_area_of_effect_radius", 15) + meta.GetValueOrDefault("active_skill_base_area_of_effect_radius"),
                modifiers.RadiusMultiplier), LevelLimit(curse)));
        if (_banner is { } banner && SocketedCurse(EzomyteStandard) is var (planted, inner, _, _)) auras.Add((planted, banner.Cell, banner.Radius, LevelLimit(inner)));
        foreach (var m in _minions)
            if (m is { Life: > 0, SpectreAura: { } aura }) auras.Add((aura.Curse, MinionCell(m, now), aura.Radius, int.MaxValue));
        return auras;
    }

    // The first curse socketed in a persistent gem that is on, weaker by the gem's own factor.
    private (Debuff Debuff, Poe2Gems.Combat Curse, IReadOnlyDictionary<string, int> Meta, SkillModifiers Modifiers)? SocketedCurse(string effect)
    {
        if (!PersistentOn(effect) || SocketedSkill(effect) is not uint meta || SkillKind(meta) is not { } gem) return null;
        foreach (uint id in _socketedSkills.Keys.Where(id => (id & ~0xf00u) == meta).Order())
            if (SocketedGemOf(id) is { } inner && Poe2SkillKinds.Of(inner.Gem.Effect.Id) is { Kind: Poe2SkillKinds.Kind.Curse } info && GemCombat(id) is { } curse)
                return (CurseDebuff(inner.Gem.Effect.Id, info, curse, double.PositiveInfinity, 0,
                        1 + gem.Combat.Meta.GetValueOrDefault("support_blasphemy_curse_effect_+%_final") / 100.0, id), curse, gem.Combat.Meta, GemModifiers(id));
        return null;
    }

    private IEnumerable<byte[]> BlasphemyTick(double now)
    {
        if (now < _nextBlasphemy) return [];
        _nextBlasphemy = now + BlasphemyCheckSeconds;
        var auras = CurseAuras(now);
        if (auras.Count == 0 && _blasphemed.Count == 0) return [];
        var sent = new List<byte[]>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            Debuff? reached = MonsterAlive(i) && MonsterCurseShare(i) > 0
                ? auras.Where(a => _monsters[i].Level <= a.MaximumLevel && InArea(i, a.From, a.Radius, now)).Select(a => a.Debuff).FirstOrDefault() : null;
            var held = _blasphemed.GetValueOrDefault(i);
            if (held is not null && _debuffs.GetValueOrDefault(i)?.Contains(held) != true) { _blasphemed.Remove(i); held = null; }   // a curse by hand took its place
            if (held is not null && (reached is null || held.EffectId != reached.EffectId || held.Strength != reached.Strength))
            {
                _blasphemed.Remove(i);
                _debuffs[i].Remove(held);
                if (_monsterLife[i] > 0) sent.AddRange(HideBuff(MonsterId(i), held.Buff, now));
                held = null;
            }
            if (reached is null || held is not null || DebuffsOn(i, now).Any(d => d.Kind == Poe2SkillKinds.Kind.Curse)) continue;
            AddDebuff(i, _blasphemed[i] = reached);
            sent.AddRange(ShowBuff(MonsterId(i), reached.Buff, double.PositiveInfinity, now, values: reached.Shown(MonsterCurseShare(i))));
        }
        return sent;
    }
}
