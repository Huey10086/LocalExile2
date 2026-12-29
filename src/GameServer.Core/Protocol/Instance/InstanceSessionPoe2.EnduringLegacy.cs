using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Enduring Legacy (The Fallen Formation): "Applies the Auras of socketed Banner Skills around you, affecting you and nearby allies constantly
/// without placing the Banners." Each socketed banner reserves enduring_legacy_base_spirit_reservation_per_socketed_banner (60); its aura has
/// enduring_legacy_aura_effect_+%_final of its magnitude and enduring_legacy_banner_area_of_effect_+%_final of its area. It asks for no Glory.
/// Inferred: the magnitude is rounded once, with the player's own; where a placed banner of the same kind reaches, that one counts alone, as
/// they give the same buff. The banner has the item's supports that fit it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string EnduringLegacyEffect = "EnduringLegacyReservationPlayer", SpiritPerBanner = "enduring_legacy_base_spirit_reservation_per_socketed_banner";
    private const double LegacyCheckSeconds = 0.25;

    // A banner the player carries: what it gives, its reach in cells, and what it makes of War Banner's more damage.
    private sealed record CarriedBanner(HandRule Rule, double Radius, double AttackMore, (string Id, uint Key, int Value)[] Stats);

    private IReadOnlyList<CarriedBanner> _carried = [], _carriedShown = [];
    private double _nextLegacy;

    /// <summary>The reservations of the banners the player carries, each with its reach in cells.</summary>
    internal IReadOnlyList<(string Reservation, double Radius)> CarriedBanners { get { lock (_lock) return [.. _carried.Select(b => (b.Rule.Reservation, b.Radius))]; } }

    /// <summary>The meta skills of items that take skill gems and are played with them (<see cref="PlaysGranted"/>).</summary>
    internal static readonly string[] ItemMetas = [EnduringLegacyEffect, "MetaCastOnBlockPlayer", "MetaCastOnCharmUsePlayer", "MetaSpellslingerPlayer"];

    // Whether a granted skill's socket takes this gem beside supports: Enduring Legacy banners, the others what their triggers
    // use (TriggeredSpells). No meta gem goes into another.
    private static bool SocketsInto(Poe2Gems.Gem skill, Poe2Gems.Gem inner) => skill.Effect.Id switch
    {
        "MetaCastOnBlockPlayer" or "MetaCastOnCharmUsePlayer" or "MetaSpellslingerPlayer" => !inner.Effect.Is("Meta") && inner.Effect.Is("Spell") && !inner.Effect.Is("Channel"),
        _ => skill.Effect.Id == EnduringLegacyEffect && HandRules.Any(r => r.Banner is not null && r.Reservation == inner.Effect.Id),
    };

    private List<CarriedBanner> BannersCarried()
    {
        var carried = new List<CarriedBanner>();
        if (_playerLife <= 0 || !PersistentOn(EnduringLegacyEffect) || SocketedSkill(EnduringLegacyEffect) is not uint meta || SkillKind(meta) is not { } legacy
            || GemOf(meta) is not { } gem) return carried;
        var sockets = SupportsOf(gem.Slot);
        List<(Poe2Gems.Gem Gem, int Level)> supports = [.. sockets.Where(s => s.Gem.Kind == Poe2Gems.SupportKind)];
        double share = Math.Max(0, 1 + legacy.Combat.Meta.GetValueOrDefault("enduring_legacy_aura_effect_+%_final") / 100.0) * AuraFactor(banner: true),
            area = Math.Sqrt(Math.Max(0, 1 + legacy.Combat.Meta.GetValueOrDefault("enduring_legacy_banner_area_of_effect_+%_final") / 100.0));
        int Of(int value) => (int)Math.Round(value * share, MidpointRounding.AwayFromZero);
        foreach (var (inner, level) in sockets)
        {
            if (inner.Kind == Poe2Gems.SupportKind || HandRules.FirstOrDefault(r => r.Banner is not null && r.Reservation == inner.Effect.Id) is not { } rule
                || carried.Any(b => b.Rule == rule) || _gemTable.Triggered(rule.Effect) is not { } effect) continue;
            var stats = SkillCooldownPoe2.SkillStats(effect, EquippedLevel(inner, level));
            var m = SupportsPoe2.Modifiers(effect, supports, SkillPlayerStats());
            carried.Add(new(rule, AreaCells(SkillModifiers.Radius(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius", 45), m.RadiusMultiplier * area)),
                rule.Reservation == WarBannerEffect ? 1 + Of(stats.GetValueOrDefault("base_skill_buff_attack_damage_+%_final_to_apply")) / 100.0 : 1,
                [.. rule.Banner!.Stats.Select(s => (s.Id, s.Key, Of(stats.GetValueOrDefault(s.From))))]));
        }
        return carried;
    }

    private static bool SameBanners(IReadOnlyList<CarriedBanner> a, IReadOnlyList<CarriedBanner> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Rule == p.Second.Rule && p.First.Radius == p.Second.Radius && p.First.Stats.SequenceEqual(p.Second.Stats));

    private IEnumerable<byte[]> EnduringLegacyTick(double now)
    {
        if (now >= _nextLegacy || _playerLife <= 0)
        {
            _nextLegacy = now + LegacyCheckSeconds;
            var carried = BannersCarried();
            if (!SameBanners(carried, _carried)) _carried = carried;
        }
        // Inside a placed banner of the kind, that one's buff is the player's.
        IReadOnlyList<CarriedBanner> mine = _carried.Count == 0 ? _carried : [.. _carried.Where(b => b.Rule != _bannerInside?.Rule)];
        if (SameBanners(mine, _carriedShown)) return [];
        var sent = new List<byte[]>();
        foreach (var gone in _carriedShown.Where(b => !mine.Any(o => o.Rule == b.Rule) && b.Rule != _bannerInside?.Rule)) sent.AddRange(RemoveBuff(PlayerId, gone.Rule.Banner!.Buff));
        foreach (var shown in mine.Where(b => !_carriedShown.Any(o => o.Rule == b.Rule && o.Stats.SequenceEqual(b.Stats)))) sent.AddRange(ApplyBuff(PlayerId, shown.Rule.Banner!.Buff, double.PositiveInfinity, now));
        _carriedShown = mine;
        sent.AddRange(GiveSpiritStats(EnduringLegacyEffect, now, [.. mine.SelectMany(b => b.Stats)]));
        return sent;
    }

    // War Banner's more attack damage from the one carried.
    private double CarriedAttackMore => _carriedShown.FirstOrDefault(b => b.Rule.Reservation == WarBannerEffect)?.AttackMore ?? 1;

    // The carried banners that reach this ally and are not covered by the placed one it stands in.
    private IEnumerable<CarriedBanner> CarriedOver(Minion m, double now)
    {
        if (_carried.Count == 0 || AurasSpareAllies) yield break;
        double away = Distance(MinionCell(m, now), Walk.Cell(now));
        foreach (var b in _carried)
            if (away <= b.Radius && !(_banner?.Rule == b.Rule && InBanner(m, now))) yield return b;
    }
}
