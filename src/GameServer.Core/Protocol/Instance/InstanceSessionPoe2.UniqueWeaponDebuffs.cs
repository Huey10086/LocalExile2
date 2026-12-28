using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What single unique weapons leave on a target or give an attack: Molten Gold, Spectral Fire, Death's Chords with Reaper's Touch.
/// The amounts are KeywordPopups'.</summary>
public sealed partial class InstanceSessionPoe2
{
    // ---- Molten Gold ------------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups MoltenGold: "a Debuff which lasts 8 seconds. Afflicted targets have their Movement Speed Slowed by 20%, take
    /// 50% of Physical, Cold and Lightning Damage from hits as Fire Damage, and drop 20% increased amount of Gold." (The gold is not in it:
    /// what a monster drops has no such increase here yet.)</summary>
    public const int MoltenGoldSlow = 20, MoltenGoldAsFire = 50;
    public const double MoltenGoldSeconds = 8, StunnedLatelySeconds = 10;
    private readonly Dictionary<int, double> _moltenGold = [];
    private double _heavyStunnedEnemyAt = double.NegativeInfinity;

    /// <summary>Whether the i-th monster has Molten Gold on it.</summary>
    public bool MonsterMoltenGold(int i, double now) => _moltenGold.TryGetValue(i, out double until) && now < until;

    private double MoltenGoldSlows(int i, double now) => MonsterMoltenGold(i, now) ? Math.Max(0, 1 - MoltenGoldSlow / 100.0 * MonsterSlowShare(i)) : 1;

    // "Inflicts Molten Gold on Hit if you have Heavy Stunned a target in the past 10 seconds".
    private IEnumerable<byte[]> GildMonster(int i, uint skillId, double now)
    {
        if (S(PassiveStatBag(), "unique_goldshaper_apply_molten_gold_on_hit_if_heavy_stunned_an_enemy_in_past_10_seconds") == 0 || now - _heavyStunnedEnemyAt > StunnedLatelySeconds) return [];
        _moltenGold[i] = now + MoltenGoldSeconds;
        return ApplyBuff(MonsterId(i), "molten_gold_debuff", MoltenGoldSeconds, now, skillId);
    }

    // A hit's damage as the gold makes the monster take it, before its defences.
    private DamagePoe2 AsGilded(int i, DamagePoe2 parts, double now)
    {
        if (!MonsterMoltenGold(i, now)) return parts;
        double fire = (parts.Physical + parts.Cold + parts.Lightning) * MoltenGoldAsFire / 100, left = 1 - MoltenGoldAsFire / 100.0;
        return parts with { Physical = parts.Physical * left, Cold = parts.Cold * left, Lightning = parts.Lightning * left, Fire = parts.Fire + fire };
    }

    // ---- Spectral Fire ----------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups SpectralFire: "dealing all the damage it has absorbed to all enemies within 1.8m, including the affected target".</summary>
    public const int SpectralFireUnits = 18;
    private readonly Dictionary<int, (double Until, double Absorbed)> _spectralFire = [];

    /// <summary>The damage the Spectral Fire on the i-th monster has absorbed; null without one.</summary>
    public double? SpectralFire(int i, double now) { lock (_lock) return _spectralFire.TryGetValue(i, out var f) && now < f.Until ? f.Absorbed : null; }

    // "Attack Hits inflict Spectral Fire for {0} seconds": one a target, another hit lets it burn on for the whole time (ours: the
    // client's data do not say what a second one does).
    private IEnumerable<byte[]> HauntMonster(int i, uint skillId, double now)
    {
        if (S(PassiveStatBag(), "ghostflame_on_hit_duration_ms") is not (> 0 and var ms)) return [];
        _spectralFire[i] = (now + ms / 1000.0, _spectralFire.GetValueOrDefault(i).Absorbed);
        return ApplyBuff(MonsterId(i), "ghostflame", ms / 1000.0, now, skillId);
    }

    // "Targets affected by a Spectral Fire Debuff do not take damage from Ignite. Instead that damage feeds the Spectral Fire."
    private bool FeedsSpectralFire(int i, string key, double damage)
    {
        if (key is not ("ignite" or ChaosIgnite) || !_spectralFire.TryGetValue(i, out var f)) return false;
        _spectralFire[i] = f with { Absorbed = f.Absorbed + damage };
        return true;
    }

    // "When the Spectral Fire Debuff expires or the target dies, the Spectral Fire explodes ... Damage modifiers do not apply".
    private void SpectralFireBursts(int i, double now)
    {
        if (!_spectralFire.Remove(i, out var f)) return;
        int damage = (int)f.Absorbed;
        if (damage <= 0) return;
        var centre = MonsterCell(i, now);
        Schedule(now, t => HitWith(Poe2SkillKinds.Element.Fire, null, () => Enumerable.Range(0, _monsters.Count)
            .Where(k => MonsterAlive(k) && InArea(k, centre, AreaCells(SpectralFireUnits), t)).ToList().SelectMany(k => DamageMonster(k, damage, t, hit: false))));
    }

    private void SpectralFireTick(double now)
    {
        if (_spectralFire.Count == 0) return;
        foreach (int i in _spectralFire.Where(f => now >= f.Value.Until).Select(f => f.Key).ToList()) SpectralFireBursts(i, now);
    }

    // ---- Death's Chords ---------------------------------------------------------------------------------------------

    /// <summary>KeywordPopups DeathsChords, in their order: Bleeding, Impale, always Critical, 100 % of the damage leeched as life, Pierce
    /// all, 2 Reaper's Touch, and with the seventh all of them. As bits of an attack.</summary>
    [Flags]
    internal enum Chords { None = 0, Bleeding = 1, Impale = 2, Critical = 4, Leech = 8, Pierce = 16, Touch = 32, All = 63 }

    public const int TouchesOfChord = 2;
    private int _chord;
    private Chords _hitChords;

    /// <summary>The Chord the last attack played (0 before the first) and the Reaper's Touch the player has.</summary>
    public (int Chord, int Touches) DeathsChords { get { lock (_lock) return (_chord, _reapersTouch); } }

    // "Projectile Attacks with this weapon advance Death's Chords": what this one is.
    private Chords PlayChord(Poe2Gems.Gem gem, double now)
    {
        if (!gem.Is("Projectile") || StrikingHandLocal("local_unique_projectile_attacks_advance_deaths_chords") == 0) return Chords.None;
        _chord = _chord % 7 + 1;
        var chord = _chord == 7 ? Chords.All : (Chords)(1 << _chord - 1);
        _stormMessages.AddRange(ApplyBuff(PlayerId, "deaths_chords", double.PositiveInfinity, now, stacks: _chord));
        if ((chord & Chords.Touch) != 0)
            _stormMessages.AddRange(GainReapersTouch(TouchesOfChord, now));
        return chord;
    }

    // ---- Arrows -----------------------------------------------------------------------------------------------------

    /// <summary>"Each Arrow fired is a Crescendo, Splinter, Reversing, Diamond, Covetous, or Blunt Arrow": the client draws one of the six
    /// for each (0x141d017c6) and adds 6 chains, 6 splits, piercing all with a return, a second critical roll with 60 of
    /// base_critical_strike_multiplier_+, 600 of base_killed_monster_dropped_item_rarity_+%, or 600 of
    /// hit_damage_stun_multiplier_+%.</summary>
    internal enum Arrows { None, Crescendo, Splinter, Reversing, Diamond, Covetous, Blunt }

    public const int CrescendoChains = 6, ArrowSplits = 6, ArrowCriticalBonus = 60, ArrowStun = 600, ArrowRarity = 600;
    private Arrows _hitArrow;
    private (int Monster, double At) _hitArrowOn;   // a burning or poison that kills later is no arrow

    private Arrows ArrowOf(Poe2Gems.Gem gem) => gem.Is("Bow") && gem.Is("Projectile") && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "each_arrow_fired_gains_random_perdandus_prefix") != 0
        ? (Arrows)(1 + _random.Next(6)) : Arrows.None;

    // KeywordPopups Return: "Projectiles which Return will Return to the entity which originated them after reaching the end of their
    // travel, or on hitting a final target." Which do: 0x141d05240. On its way back it has the pierces it has left
    // (0x141cfcd5b asks for returning_projectiles_always_pierce) and the second half of the volley's list of whom it struck (0x141d01c9b), which begins with
    // the last target only (0x141d05676). It turns at a wall too (0x141cf9373). Breachlord's Amalgam makes any do so (cont.Returns).
    private bool TurnsBack(SkillProjectile p, (int Monster, double Along)? ended, double? wall, double now)
    {
        if (p.Returning || p.Lands || p.Use is not { Ammo: false } use || p.Continuation is not { } cont || !Poe2PassiveStats.Enabled && !cont.Returns) return false;
        var s = Poe2PassiveStats.Enabled ? PassiveStatBag() : [];
        bool arrow = use.Gem.Is("Bow");
        if (use.Has(0, "projectiles_cannot_return")) return false;     // first in the client: Lightning Spear, Glacial Lance
        if (!(cont.Returns || use.Arrow == Arrows.Reversing || use.Has(0, "projectiles_return") || S(s, "projectiles_return") != 0 || S(s, "attack_projectiles_return") != 0
            || S(s, "attack_projectiles_return_after_piercing_X_times") is > 0 and var times && cont.PiercedEnemies >= times
            || arrow && p.PiercedBroken && S(s, "arrow_projectiles_return_if_they_have_pierced_a_fully_armour_broken_target") != 0)) return false;
        double along = ended?.Along ?? wall ?? p.Flown, x = p.X + p.Ux * along, y = p.Y + p.Uy * along;
        var home = Walk.Cell(now);
        double dx = home.X - x, dy = home.Y - y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 1) return false;
        p.Hits.Aimed.Remove(cont);
        p.Hits = p.Hits.Back;
        cont.GoBack(p.Hits);
        p.Own.Clear();
        if (ended is { } last) p.Struck.Add(last.Monster);
        p.Before += along;
        (p.X, p.Y, p.Ux, p.Uy, p.Release, p.Flown, p.Length) = (x, y, dx / length, dy / length, now, 0, length);
        p.Returning = p.Turned = true;
        return true;
    }

    // ---- Single rules -----------------------------------------------------------------------------------------------

    // "Inflict Elemental Exposure on Hit, lowering Total Elemental Resistances by {0}%".
    private IEnumerable<byte[]> ExposesOnHit(int i, Dictionary<string, int> s, double now) =>
        S(s, "all_exposure_on_hit_magnitude") is > 0 and var percent ? ExposeMonster(i, ExposureSeconds, now, percent) : [];

    // "Sacrifice {0} Life to not consume the last bolt when firing": only with more life than that.
    private bool LifeForLastBolt(uint skillId, double now)
    {
        if (_bolts.GetValueOrDefault(skillId) != 1 || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "consume_X_life_instead_of_last_crossbow_bolt") is not (> 0 and var life) || _playerLife <= life) return false;
        _playerLife -= life;
        _stormMessages.Add(InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife));
        return true;
    }

    // "Projectiles from Dagger Skills can Chain from any number of Bleeding targets".
    private bool ChainsFreely(AttackUse? use, int i, double now) => use is not null && OnlyWith(use.Gem, 1) && HasBuff(MonsterId(i), "bleeding", now)
        && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "dagger_skill_projectiles_always_chain_from_bleeding_enemies") != 0;
}
