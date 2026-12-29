using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Tame Beast: "Conjure Azmeri wisps to engulf a Rare Beast for a duration, Hindering them. If you defeat the Beast while it is engulfed
/// in wisps, it will be captured by this gem, transforming the gem to instead allow you to summon the Beast as a Reviving Companion."
/// <list type="bullet">
/// <item>The gem becomes "Companion: {0}" (SkillGemSummonBeast) in its slot, with its level, quality and supports; the item names the
/// beast and keeps its modifiers (<see cref="Item.Tamed"/>).</item>
/// <item>The companion is the beast, or its SpectreOverrides variety, at the gem's minion level; it "retains up to four monster
/// modifiers when summoned" (which, of more than four, is ours: the first) and gets no life or energy shield for its rarity
/// (monster_no_life_es_scaling_from_rarity). Everything else is as for the other companions (InstanceSessionPoe2.Companions.cs).</item>
/// <item>It reserves a share of the maximum Spirit by its experience (<see cref="TamedReservationPermyriad"/>).</item>
/// </list>
/// With The Natural Order it takes Unique Beasts too, of which one can be out. The kept hit modifiers include their damage types and
/// ailments. Allied auras reach the owner and nearby minions. Grounds and Hinder affect enemies. Not built: the other hostile
/// auras (which do not roll), the Azmeri Spirits that possess the Unique ones, and the buffs
/// captured_beast_success and beast_companion, whose time and place are not known.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string TameBeastEffect = "TameBeastPlayer", TamedBeastEffect = "SummonBeastPlayer";

    /// <summary>"Tamed Beast retains up to four monster modifiers when summoned" (display_tame_beast_mod_limit).</summary>
    public const int TamedModifiers = 4;

    /// <summary>The variety the companion of a beast is, by the beast's MonsterVarieties HASH16.</summary>
    public Func<ushort, Poe2Monsters.Variety?>? TamedAs { get; init; }

    /// <summary>The monsters' modifiers, for a tamed beast's.</summary>
    public Poe2MonsterRarity.Table MonsterMods { get; init; } = Poe2MonsterRarity.Table.Empty;

    private readonly Dictionary<int, (double Until, uint SkillId)> _captureWisps = [];
    private readonly List<(int Monster, uint SkillId)> _captures = [];

    private MonsterRarity RarityOf(int i) => _monsters[i].Rolled?.Rarity ?? _monsters[i].Object.Rarity;

    // The Natural Order: "Tame Beast can capture Unique Beasts".
    private bool CanTame(int i) => MonsterAlive(i) && _monsters[i].Variety is { Beast: not 0 }
        && (RarityOf(i) == MonsterRarity.Rare || RarityOf(i) == MonsterRarity.Unique && Poe2PassiveStats.Enabled && S(PassiveStatBag(), "tame_beast_can_target_unique_beasts") != 0);

    private List<byte[]> Engulf(int i, uint skillId, Poe2SkillKinds.Info info, Poe2Gems.Combat c, double now)
    {
        double seconds = c.Stat("base_skill_effect_duration") / 1000.0;
        _captureWisps[i] = (now + seconds, skillId);
        // Hinder for as long; a stronger or longer one it already has stays.
        int slow = c.Stat("tame_beast_hinder_%", HinderPercent);
        bool hindered = _hinderedUntil.GetValueOrDefault(i) > now;
        _hinderSlow[i] = hindered ? Math.Max(slow, _hinderSlow.GetValueOrDefault(i)) : slow;
        _hinderedUntil[i] = Math.Max(now + seconds, _hinderedUntil.GetValueOrDefault(i));
        return [.. ShowBuff(MonsterId(i), info.Buff, seconds, now, skillId),
            .. ApplyBuff(MonsterId(i), "hinder", _hinderedUntil[i] - now, now, skillId, values: [-(int)Math.Round(_hinderSlow[i])])];
    }

    // It is caught in the next frame: a kill happens in the middle of the gems' own loops.
    private void BeastDied(int i, double now)
    {
        if (_captureWisps.Remove(i, out var wisps) && now < wisps.Until) _captures.Add((i, wisps.SkillId));
    }

    private List<byte[]> CaptureTick()
    {
        var sent = new List<byte[]>();
        foreach (var (i, skillId) in _captures) sent.AddRange(Capture(i, skillId));
        _captures.Clear();
        return sent;
    }

    private List<byte[]> Capture(int i, uint skillId)
    {
        byte slot = (byte)InstanceGemsPoe2.SlotOf(skillId);
        if (!_gems.TryGetValue(slot, out var g) || g.Gem.Effect.Id != TameBeastEffect || _monsters[i].Variety is not { Beast: not 0 } variety
            || _gemTable.Gems.FirstOrDefault(x => x.Effect.Id == TamedBeastEffect) is not { } companion
            || _itemTypesByHash.GetValueOrDefault(companion.Hash) is not { } type
            || GemInventory(slot).Items.FirstOrDefault(e => e.Item.TypeHash == g.Gem.Hash) is not { } held) return [];
        var item = SlotItem(slot);
        _gemItems[slot] = item with
        {
            TypeHash = companion.Hash, Components = type.Components, VisualIdentity = type.VisualIdentity, GemExperience = companion.ItemExperience(g.Level),
            Tamed = new(variety.Beast, (byte)RarityOf(i), _monsters[i].Rolled?.Mods ?? []),
        };
        _gems[slot] = (companion.As(item, AddedGemQuality()), g.Level);
        var sent = RenewSlottedGem(held.Id, slot);
        sent.Add(SkillListUpdate([skillId]));
        GemsAndItemsChanged();
        return sent;
    }

    // ---- the companion ----

    private Poe2Monsters.Variety? TamedIn(byte slot) =>
        _gemItems.GetValueOrDefault(slot)?.Tamed is { } beast ? TamedAs?.Invoke(beast.Variety) : null;

    private bool TamedUnique(byte slot) => _gemItems.GetValueOrDefault(slot)?.Tamed?.Rarity == (byte)MonsterRarity.Unique;

    // The Natural Order's stats of the Unique ones.
    private int UniqueTamedStat(Minion m, string stat) => m.Tamed?.Rarity == MonsterRarity.Unique ? CompanionStat(m, stat) : 0;

    // The modifiers it has, null for a skill that is not a tamed beast's.
    private Poe2MonsterRarity.Rolled? TamedRolled(uint skillId) =>
        GemOf(skillId)?.Gem.Effect.Id == TamedBeastEffect && _gemItems.GetValueOrDefault((byte)InstanceGemsPoe2.SlotOf(skillId))?.Tamed is { } beast
            ? Poe2MonsterRarity.Create(MonsterMods, (MonsterRarity)beast.Rarity, [.. beast.Mods.Take(TamedModifiers)], []) : null;

    // Only the kept modifiers, never the wild monster's rarity or auras from its former pack.
    private int TamedHitStat(Minion m, string id) => MonsterHitModifiers ? m.Tamed?[id] ?? 0 : 0;

    private static int TamedArea(Minion m) => Poe2MonsterRarity.SkillModifiers ? m.Tamed?["rare_monster_mod_area_of_effect_+%_final"] ?? 0 : 0;

    private static int TamedProjectiles(Minion m) => Poe2MonsterRarity.SkillModifiers && Poe2SkillRecordStats.AdditionalCount
        ? m.Tamed?["number_of_additional_projectiles"] ?? 0 : 0;

    // As for a wild monster, the skill decides if extra projectiles can change its volley.
    private static Poe2MonsterVolley TamedVolley(Minion m, Poe2MonsterVolley volley) =>
        TamedProjectiles(m) is > 0 and var extra ? volley.WithMore?.Invoke(extra) ?? volley : volley;

    // Each of these four friendly aura templates has its own stats. The bearer has its own modifier already
    // and a second aura with the same buff cannot stack (the same rule as AuraTick).
    private int TamedAuraOn(Minion target, string stat, double now)
    {
        if (stat is not ("base_resist_all_elements_%" or "physical_damage_+%" or "attack_and_cast_speed_+%"
            or "base_movement_velocity_+%" or "base_maximum_life_%_to_gain_as_total_energy_shield")) return 0;
        foreach (var bearer in _minions)
        {
            if (bearer == target || bearer.Held || bearer.Life <= 0 || bearer.Tamed is not { } rolled || rolled[stat] == 0) continue;
            foreach (var mod in rolled.Affixes)
            {
                if (Poe2MonsterModEffects.AuraOf(mod) is not { Allies: true } aura) continue;
                var value = mod.Stats.FirstOrDefault(s => s.Stat == stat).Min;
                if (value == 0 || Distance(MinionCell(bearer, now), MinionCell(target, now)) > AreaCells(aura.RadiusUnits)) continue;
                if (target.Tamed?.Affixes.Any(a => Poe2MonsterModEffects.AuraOf(a)?.Buff == aura.Buff) == true) return 0;
                return value;
            }
        }
        return 0;
    }

    // Same templates and trail limits as a wild beast, now on the player's side. Unsummoning a live beast is not a death.
    private IEnumerable<byte[]> TamedGrounds(Minion m, bool death, double now)
    {
        if (m.Tamed is not { } rolled) yield break;
        var cell = MinionCell(m, now);
        var at = cell;
        if (!death)
        {
            if (m.TamedTrail is not { } last) { m.TamedTrail = (now, cell); yield break; }
            if (now - last.Time < Poe2MonsterModEffects.TrailSeconds || Distance(last.Cell, cell) < Poe2MonsterModEffects.TrailStepCells) yield break;
            at = last.Cell;
            m.TamedTrail = (now, cell);
        }
        foreach (var id in rolled.ModIds)
        {
            if (!Poe2MonsterModEffects.Grounds.TryGetValue(id, out var ground) || ground.OnDeath != death) continue;
            int max = m.Monster.Attack?.MaximumDamage ?? m.Monster.Ranged?.MaximumDamage ?? 0;
            var spec = MonsterModGround(ground, at, max, $"tamed:{m.Id}:{id}", death ? 1 : Poe2MonsterModEffects.TrailLimit);
            foreach (var msg in AddGround(spec with { Hostile = false }, now)) yield return msg;
        }
    }

    // The types of damage its hits have.
    private Poe2SkillKinds.Element HitElements(Poe2Monster m)
    {
        var elements = Poe2SkillKinds.Element.None;
        foreach (var (type, amount) in HitTypes.HitOf(m.VarietyId, m.Attack is null || m.Attack.Projectile is not null, m.Attack?.Effect).Split(10_000))
            if (amount > 0)
                elements |= type switch
                {
                    Poe2DamageType.Fire => Poe2SkillKinds.Element.Fire,
                    Poe2DamageType.Cold => Poe2SkillKinds.Element.Cold,
                    Poe2DamageType.Lightning => Poe2SkillKinds.Element.Lightning,
                    Poe2DamageType.Chaos => Poe2SkillKinds.Element.Chaos,
                    _ => Poe2SkillKinds.Element.Physical,
                };
        return elements == Poe2SkillKinds.Element.None ? Poe2SkillKinds.Element.Physical : elements;
    }

    /// <summary>The share of the maximum Spirit (in ten thousandths) a tamed beast reserves: the client's 0x142b57210, by the
    /// ExperienceMultiplier (percent) of what the companion is.</summary>
    public static int TamedReservationPermyriad(int experience) => Math.Min(10_000, (int)(MathF.Sqrt(experience / 100f) * 100f) * 30);

    // In points: rounded up (0x140330050), after the supports' multiplier and the efficiency as any reservation. Without a beast it
    // summons nothing and costs nothing.
    private int TamedReservation(byte slot, Poe2Gems.Gem gem, Poe2Gems.Combat c)
    {
        if (TamedIn(slot) is not { } beast) return 0;
        double efficiency = Poe2PassiveStats.ReservationEfficiency(PassiveStatBag(), gem.Effect.Types);
        long share = Reserved(TamedReservationPermyriad(beast.ExperienceMultiplier) * c.SupportReservationPermyriad / 10_000, efficiency);
        return (int)((share * SpiritMaximumUnlocked() + 9_999) / 10_000) + Reserved(c.SupportSpirit * c.SupportReservationPermyriad / 10_000, efficiency);
    }
}
