using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Keystones that change a hit, an ailment, a curse or what the player takes, by their descriptions and the client's
/// calculators (build 27491293). The ones the character sheet and the pools need are in <see cref="Poe2PassiveStats"/>.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string AvatarOfFire = "keystone_avatar_of_fire", BlackflameCovenant = "keystone_fire_spells_become_chaos_spells",
        AncestralBond = "keystone_ancestral_bond", ArcaneArchery = "keystone_arcane_archery", NecromanticTalisman = "minions_get_amulet_stats_instead_of_you",
        GlancingBlows = "keystone_glancing_blows", Heartstopper = "keystone_heartstopper", CrimsonAssault = "keystone_crimson_assault",
        Bulwark = "keystone_bulwark", WhispersOfDoom = "keystone_hex_master", ScarredFaith = "keystone_alternate_es_recovery";

    private bool Keystone(string stat) => Poe2PassiveStats.Enabled && Poe2PassiveStats.Has(PassiveStatBag(), stat);

    // ---- the player's damage ----

    // Avatar of Fire, "75% of Damage Converted to Fire Damage / Deal no Non-Fire Damage": 75 on each type's conversion that
    // is not the skill's own (0x142659cf0, 0x14265adc0, 0x14265b1bd, 0x14265b4df).
    private void AvatarConverts(Dictionary<string, int> t)
    {
        if (!Keystone(AvatarOfFire)) return;
        foreach (string type in new[] { "physical", "cold", "lightning", "chaos" })
        {
            string id = $"non_skill_base_{type}_damage_%_to_convert_to_fire";
            t[id] = t.GetValueOrDefault(id) + 75;
        }
    }

    // What of a hit the player may deal. After the supports, whose own conversions and gains come last on this server.
    private DamagePoe2 Dealt(DamagePoe2 hit) => Keystone(AvatarOfFire) ? DamagePoe2.Of(DamageType.Fire, hit.Fire)
        : NoElementalDamage ? DamagePoe2.From(t => t is DamageType.Fire or DamageType.Cold or DamageType.Lightning ? 0 : hit[t]) : hit;

    // Whether the player deals a damage over time of this key ("bleeding", "poison:0", "ignite", "<skill>:Fire").
    private bool DealsDot(string key) => !(Keystone(AvatarOfFire) && !(key == "ignite" || key == "bleeding" && BleedsFire || key.EndsWith(":Fire", StringComparison.Ordinal)))
        && !(NoElementalDamage && (key == "ignite" || key == "bleeding" && BleedsFire || new[] { ":Fire", ":Cold", ":Lightning" }.Any(t => key.EndsWith(t, StringComparison.Ordinal))));

    // Blackflame Covenant, "Fire Spells Convert 100% of Fire Damage to Chaos Damage" (0x14265ab4a: casting_spell and
    // skill_is_fire_skill).
    private bool Blackflame(SkillCastPoe2? cast) => cast is not null && cast.Is("Spell") && cast.Is("Fire") && Keystone(BlackflameCovenant);

    // The same of a spell's hit under way: "Chaos Damage from Fire Spells Contributes to Flammability and Ignite Magnitudes /
    // Ignite inflicted with Fire Spells deals Chaos Damage instead of Fire Damage".
    private bool _blackflameHit;

    public const string ChaosIgnite = "ignite:Chaos";

    // Crimson Assault, "Bleeding you inflict is Aggravated / Base Bleeding Duration is 1 second / 50% more Magnitude of
    // Bleeding you inflict" (the magnitude: 0x142787369; aggravated: 0x1427ae616).
    private double BleedMore => Keystone(CrimsonAssault) ? 1.5 : 1;
    private double BleedSeconds => Keystone(CrimsonAssault) ? 1 : Poe2AilmentConstants.BleedingSeconds;

    // ---- worn items and allies ----

    // The stats of an item as they count for the player. Asked from the nodes, not from the summed stats these go into.
    private IEnumerable<(string Id, int Value)> WornStats(byte row, Item item, Poe2Items.ItemType type, bool bonded)
    {
        var stats = Poe2ItemProperties.Stats(item, type, _modTable, Poe2Uniques.Current, _itemTypesByHash, bonded);
        if (!Poe2PassiveStats.Enabled) return stats;
        // Necromantic Talisman, "All bonuses from Equipped Amulet apply to your Minions instead of you".
        if (row == Poe2Equipment.AmuletRow && FromNodes(NecromanticTalisman)) return [];
        // Arcane Archery, "50% less bonuses gained from Equipped Wand" (0x14282efdc: half; each value cut to a whole
        // number, inferred). The client counts it with a bow in the main hand or without; a wand is then in the off hand.
        return type.ClassName == "Wand" && FromNodes(ArcaneArchery) ? stats.Select(s => (s.Id, s.Value / 2)) : stats;
    }

    private bool FromNodes(string stat) => PassiveModifiers().Any(m => m.Id == stat && m.Value != 0);

    // What the amulet gives a minion with Necromantic Talisman, for the increases this server's minions have.
    private int FromAmulet(string stat)
    {
        string? own = stat switch
        {
            "minion_maximum_life_+%" => "maximum_life_+%", "minion_damage_+%" => "damage_+%",
            "minion_attack_and_cast_speed_+%" => "attack_and_cast_speed_+%", _ => null,
        };
        if (own is null || !Keystone(NecromanticTalisman) || Equipment[Poe2Equipment.AmuletRow].Items.FirstOrDefault() is not { } worn
            || _itemTypesByHash.GetValueOrDefault(worn.Item.TypeHash) is not { } type) return 0;
        return LocalStats(worn.Item, type).GetValueOrDefault(own);
    }

    // Ancestral Bond, "Your Totem Limit is doubled / No Charge requirement for placing Totems / Totems reserve 75 Spirit
    // each". A totem whose Spirit is not there is not placed (inferred: as any other reservation).
    private int TotemLimitFactor => Keystone(AncestralBond) ? 2 : 1;
    private int TotemSpirit => Keystone(AncestralBond) ? 75 : 0;
    private int SpiritOfTotems => TotemSpirit is > 0 and var each ? each * _minions.Count(m => m.TotemRadius > 0) : 0;
    private int _spiritSent = -1;

    private IEnumerable<byte[]> TotemSpiritTick()
    {
        int reserved = SpiritReserved;
        bool changed = _spiritSent >= 0 && _spiritSent != reserved;
        _spiritSent = reserved;
        return changed ? SpiritMessages() : [];
    }

    // ---- curses ----

    // Whispers of Doom, "You can apply an additional Curse / Double Activation Delay of Curses" (the delay: 100 at 0x1427ddff0).
    private int CurseLimit => Math.Max(0, (Keystone(WhispersOfDoom) ? 2 : 1) + (Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "number_of_additional_curses_allowed") : 0));
    private double CurseDelayFactor => Keystone(WhispersOfDoom) ? 2 : 1;

    /// <summary>The damage over time on the i-th monster, one entry a key, and the curses on it and on their way (tests).</summary>
    internal IReadOnlyList<(string Key, double PerSecond, double Until)> MonsterDots(int i)
    {
        lock (_lock) return [.. _spellDots.Where(d => d.Monster == i).Select(d => (d.Key, d.PerSecond, d.Until))];
    }

    internal int CurseCount(int i) { lock (_lock) return _debuffs.GetValueOrDefault(i)?.Count(d => d.Kind == Poe2SkillKinds.Kind.Curse) ?? 0; }
    internal int PendingCurseCount { get { lock (_lock) return _pendingCurses.Count; } }

    // ---- what the player takes ----

    /// <summary>A chance, 0–1, of a thing with a luck: lucky things "are rolled twice and the better result used", unlucky
    /// ones the worse (KeywordPopups Lucky, Unlucky). The better is for whoever the thing is good for.</summary>
    public static double WithLuck(double chance, int luck) => luck > 0 ? 1 - (1 - chance) * (1 - chance) : luck < 0 ? chance * chance : chance;

    // Glancing Blows, "Chance to Evade is Unlucky / Chance to Deflect is Lucky": −1 of the one luck (0x14277c42c) and +1 of
    // the other (0x1427f7d9d), each between −1 and 1. This server decides an evasion by entropy, not by rolls: the chance
    // two rolls would have goes into it (inferred).
    private int EvadeLuck => Keystone(GlancingBlows) ? -1 : 0;
    private int DeflectLuck(double now) => Math.Clamp(S(CombatStatsLocked(now), "base_deflect_chance_luck") + (Keystone(GlancingBlows) ? 1 : 0)
        + (PlayerOnLowLife && S(CombatStatsLocked(now), "deflect_chance_is_lucky_while_on_low_life") != 0 ? 1 : 0)
        + (now - _stealthBrokenAt < RecentlySeconds && S(CombatStatsLocked(now), "deflect_chance_is_lucky_if_stealth_has_broken_recently") != 0 ? 1 : 0), -1, 1);   // 0x1427f7cd0

    // The percent chance that a hit lands when the chance to evade has its luck.
    private int LandsWithLuck(int hitChance) =>
        EvadeLuck == 0 ? hitChance : 100 - (int)Math.Round(100 * WithLuck((100 - hitChance) / 100.0, EvadeLuck), MidpointRounding.AwayFromZero);

    // Bulwark, "Dodge Roll cannot Avoid Damage / Take 30% less Damage from Hits while Dodge Rolling" (0x142771d33: ×0.7).
    // The first line is RollAvoids' (InstanceSessionPoe2.Dodge.cs).
    private int BulwarkTakes(int damage, double now)
    {
        if (damage <= 0 || !Rolling(now) || !Keystone(Bulwark)) return damage;
        _playerHitParts = [.. _playerHitParts.Select(p => (p.Type, (int)Math.Round(p.Amount * 0.7, MidpointRounding.AwayFromZero)))];
        return _playerHitParts.Count > 0 ? _playerHitParts.Sum(p => p.Amount) : (int)Math.Round(damage * 0.7, MidpointRounding.AwayFromZero);
    }

    // Heartstopper, "Take 50% less Damage over Time if you've started taking Damage over Time in the past second / Take 50%
    // more ... if you haven't" (×1.5 while moment_of_respite_damage_taken_over_time_+%_final is 0, 0x1427720db; that stat is
    // the less). "Started" is read as going from none to some (inferred).
    private double _dotSeenAt = double.NegativeInfinity, _dotStartedAt = double.NegativeInfinity, _heartstopperCarry, _heartstopperChaosCarry;

    // A damage over time ran on the player in the step that ends now.
    private void NoteDotOnPlayer(double now)
    {
        if (now - _dotSeenAt > 2 * Math.Max(DotTickSeconds, GroundTickSeconds)) _dotStartedAt = now;
        _dotSeenAt = now;
    }

    private (int Damage, int Chaos) HeartstopperTakes(int damage, int chaos, double now)
    {
        if (damage <= 0 || !Keystone(Heartstopper)) return (damage, chaos);
        double factor = now - _dotStartedAt <= 1 ? 0.5 : 1.5;
        _heartstopperCarry += (damage - chaos) * factor;
        _heartstopperChaosCarry += chaos * factor;
        int plain = (int)(_heartstopperCarry + 1e-9), dark = (int)(_heartstopperChaosCarry + 1e-9);
        (_heartstopperCarry, _heartstopperChaosCarry) = (_heartstopperCarry - plain, _heartstopperChaosCarry - dark);
        return (plain + dark, dark);
    }

    // Scarred Faith, "5% of Physical Damage prevented Recouped as Energy Shield per monster Power / Energy Shield does not
    // Recharge / You cannot Recover Energy Shield from Regeneration / You cannot Recover Energy Shield to above Armour".
    // Prevented: what of the physical part the player did not take of a hit that dealt damage (inferred; Recoup is "When you
    // take damage from a Hit").
    private void ScarredFaithRecoups(int monster, int damage, double now)
    {
        if (damage <= 0 || monster < 0 || monster >= _monsters.Count || !Keystone(ScarredFaith)) return;
        double amount = _playerHitPrevented * 0.05 * PowerOf(monster);
        if (amount <= 0) return;
        double seconds = Poe2PassiveStats.Recoup(PassiveStatBag(), life: false).Seconds;
        if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
        _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.EnergyShieldPool, Left = amount, PerSecond = amount / seconds });
    }

    private double _shieldRecovered;

    // Energy shield recovered by anything but its recharge: at most to the armour with Scarred Faith.
    private IEnumerable<byte[]> RecoverShield(double amount, double now)
    {
        _shieldRecovered += amount * ShieldRecoveryRate(now);
        int give = (int)Math.Floor(_shieldRecovered + 1e-9);
        _shieldRecovered -= give;
        int most = Keystone(ScarredFaith) ? Math.Min(_maximumEnergyShield, (int)ArmourAndEvasionLocked(now).Armour) : _maximumEnergyShield;
        if (give <= 0 || _playerLife <= 0 || _playerEnergyShield >= most) return [];
        int before = _playerEnergyShield;
        _playerEnergyShield = Math.Min(most, before + give);
        measure?.Emit("pool", now, null, PlayerId, new { pool = "es", cause = "recovery", before, after = _playerEnergyShield, maximum = _maximumEnergyShield });
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
    }
}
