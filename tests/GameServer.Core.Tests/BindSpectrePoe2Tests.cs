using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Bind Spectre from its real gem: which corpses it takes, the gem it becomes, what that reserves and summons.</summary>
[Collection(SharedState.Name)]
public sealed class BindSpectrePoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public BindSpectrePoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Levels = new(() => Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json")));
    static readonly Lazy<Dictionary<ushort, Poe2Monsters.Variety>> Bound = new(() => Poe2Monsters.Beasts(Varieties.Value));

    static bool Ready => SkillsWestWorldPoe2.Ready && Varieties.Value.Values.Any(v => v.Spectre != 0);

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);

    static Poe2Monsters.Variety First(Func<Poe2Monsters.Variety, bool> which) =>
        Varieties.Value.Values.Where(which).OrderBy(v => v.Id, StringComparer.Ordinal).First();

    // Some monster that is no beast and leaves a usable corpse, with an attack; the same every time.
    static Poe2Monsters.Variety Monster => First(v => v.Spectre != 0 && !v.CorpseUnusable && v.Beast == 0 && v.TamedAs is null && v.ExperienceMultiplier == 100
        && PresetWorldPoe2.Minion(v.Id, 60)?.Attack is not null);

    static Poe2Monster Wild(string variety, MonsterRarity rarity = MonsterRarity.Normal)
    {
        var m = Poe2Monsters.InArea([new(variety, null, null, 208, 200, 0)], Varieties.Value, 60, Levels.Value, []).First();
        return m with { Object = m.Object with { Rarity = rarity } };
    }

    static InstanceSessionPoe2 World(IReadOnlyList<SavedGem> gems, params Poe2Monster[] monsters)
    {
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, monsters);
        typeof(InstanceSessionPoe2).GetProperty("TamedAs")!.SetValue(s, (Func<ushort, Poe2Monsters.Variety?>)(h => Bound.Value.GetValueOrDefault(h)));
        s.BonusSpirit = 500;
        return s;
    }

    static SavedGem Bind(string variety, int level = 20, MonsterRarity rarity = MonsterRarity.Normal, bool dead = true)
    {
        var s = World([new(Gem("BindSpectrePlayer").Hash, level, 0)], Wild(variety, rarity));
        if (dead) SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 1_000_000_000, 1.0);
        SkillsWestWorldPoe2.Use(s, 1.1, 6, 8, target: 0);
        return s.SavedGems.Single(g => g.Slot == 0);
    }

    static SavedGem Spectre(string variety, int level = 20) =>
        Bind(variety, level) is var gem && gem.TypeHash == Gem("SummonSpectrePlayer").Hash ? gem : throw new Xunit.Sdk.XunitException("not bound");

    static object Minion(InstanceSessionPoe2 s) => ((IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_spirit_of_a_corpse_is_in_the_gem(int level)
    {
        if (!Ready) return;
        var gem = Bind(Monster.Id, level);
        Assert.Equal(Gem("SummonSpectrePlayer").Hash, gem.TypeHash);
        Assert.Equal(level, gem.Level);
        Assert.Equal(Monster.Spectre, gem.Item?.Tamed?.Monster);
    }

    [Fact]
    public void A_living_a_unique_and_an_unbindable_monster_leave_the_gem_as_it_is()
    {
        if (!Ready) return;
        uint bind = Gem("BindSpectrePlayer").Hash;
        Assert.Equal(bind, Bind(Monster.Id, dead: false).TypeHash);
        Assert.Equal(bind, Bind(Monster.Id, rarity: MonsterRarity.Unique).TypeHash);
        Assert.Equal(bind, Bind(First(v => v.Spectre == 0 && PresetWorldPoe2.Minion(v.Id, 60)?.Attack is not null).Id).TypeHash);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_saved_gem_summons_the_monster_and_it_fights(int level)
    {
        if (!Ready) return;
        var gem = Spectre(Monster.Id, level);
        var s = World([gem], SkillsWestWorldPoe2.Still(208, 200, 10_000_000));
        SkillsWestWorldPoe2.Run(s, 1, 12);
        Assert.True(s.MinionIds.Count > 0, $"{Monster.Id} tamed {gem.Item?.Tamed} spirit {s.SpiritMaximum} reserved {s.SpiritReserved} active {((IDictionary)SkillsEastWorldPoe2.Field(s, "_activePersistent")!).Count} "
            + $"{string.Join(";", ((IDictionary)SkillsEastWorldPoe2.Field(s, "_activePersistent")!).Values.Cast<object>())} tamedIn {SkillsEastWorldPoe2.Call(s, "TamedIn", (byte)0)} kind {SkillsEastWorldPoe2.Call(s, "SkillKind", InstanceGemsPoe2.GemSkillId(0))} "
            + $"resummons {((ICollection)SkillsEastWorldPoe2.Field(s, "_resummons")!).Count} alive {s.PlayerLife} type {PresetWorldPoe2.Minion(Monster.Id, 60)?.VarietyId}");
        Assert.Equal(Monster.Id, s.MinionVariety(Assert.Single(s.MinionsOf(InstanceGemsPoe2.GemSkillId(0)))));
        Assert.Equal(32, s.SpiritReserved);
        Assert.True(s.MonsterLife(0) < 10_000_000, "it did not hit the monster");
    }

    [Fact]
    public void An_empty_gem_summons_and_reserves_nothing()
    {
        if (!Ready) return;
        var s = World([new(Gem("SummonSpectrePlayer").Hash, 20, 0)]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        Assert.Equal((0, 0), (s.SpiritReserved, s.MinionIds.Count));
    }

    // 0x142b57100, by hand: 50 × 0.65; 1.4^0.75 × 50 × 0.83; 1.8^0.75 × 50; the least, 10.
    [Theory]
    [InlineData(100, 32)]
    [InlineData(140, 53)]
    [InlineData(180, 77)]
    [InlineData(10, 10)]
    public void The_Spirit_of_a_spectre_is_the_clients(int experience, int spirit) => Assert.Equal(spirit, InstanceSessionPoe2.SpectreSpirit(experience));

    [Theory]
    [InlineData(0, 1.25)]
    [InlineData(20, 1.25 * 1.2)]    // 1 % more damage for each percent of quality
    public void Its_damage_has_the_gems_own_factors(int quality, double more)
    {
        if (!Ready) return;
        var gem = Spectre(Monster.Id);
        var s = World([gem with { Item = gem.Item! with { Craft = new SavedCraft(Quality: (byte)quality) } }]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        Assert.Equal(more, (double)Minion(s).GetType().GetField("SupportDamageMore")!.GetValue(Minion(s))!, 6);
    }

    // The gem's 50 Spirit is not what is reserved: the monster's own is (0x142b57100); and the gem's minion level, 2 and 40.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_spectre_reserves_its_spirit_and_has_the_gems_level(int level)
    {
        if (!Ready) return;
        var s = World([Spectre(Monster.Id, level)]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        Assert.Equal(InstanceSessionPoe2.SpectreSpirit(Monster.ExperienceMultiplier), s.SpiritReserved);
        Assert.Equal(level * 2, s.MinionLevel(s.MinionIds[0]));
    }

    // 22 and 99 mana, three seconds.
    [Theory]
    [InlineData(1, 22)]
    [InlineData(20, 99)]
    public void Binding_costs_its_mana_and_takes_three_seconds(int level, int mana)
    {
        if (!Ready) return;
        var s = World([new(Gem("BindSpectrePlayer").Hash, level, 0)], Wild(Monster.Id));
        SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 1_000_000_000, 0.5);
        s.Arrange("mana", 0.6, "off");
        int before = s.PlayerMana;
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 208, 200), 1);
        Assert.Equal(mana, before - s.PlayerMana);
        Assert.Equal(4, Convert.ToDouble(SkillsEastWorldPoe2.Field(s, "_attackFreeAt")), 3);
    }

    // "[Reviving]": the timer's 8 seconds after it fell.
    [Fact]
    public void A_fallen_spectre_revives_after_eight_seconds()
    {
        if (!Ready) return;
        var s = World([Spectre(Monster.Id)]);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        uint first = Assert.Single(s.MinionIds);
        foreach (var _ in (IEnumerable)SkillsEastWorldPoe2.Call(s, "HurtMinion", Minion(s), 1_000_000, 2.0, false)!) { }
        SkillsWestWorldPoe2.Run(s, 2.03, 9.9);
        Assert.Empty(s.MinionIds);
        SkillsWestWorldPoe2.Run(s, 10, 11);
        uint back = Assert.Single(s.MinionIds);
        Assert.NotEqual(first, back);
        Assert.Equal(Monster.Id, s.MinionVariety(back));
    }

    // "{0}% of Damage from Hits is taken from your Spectres' Life before you".
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void A_spectre_takes_a_share_of_the_players_hits(int percent)
    {
        if (!Ready) return;
        var s = World([Spectre(Monster.Id)], Wild(Monster.Id));
        (s.CombatRules, s.BonusPlayerStats["damage_removed_from_spectres_before_life_or_es_%"]) = (false, percent);
        SkillsWestWorldPoe2.Run(s, 1, 2);
        int life = (int)Minion(s).GetType().GetField("Life")!.GetValue(Minion(s))!, had = s.PlayerLife;
        Assert.True(life > 20);
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(20, 20, 1000, 7, 21391, 26777), 2.0, 0, false);
        int spectre = life - (int)Minion(s).GetType().GetField("Life")!.GetValue(Minion(s))!;
        Assert.Equal((20 * percent / 100, 20 - 20 * percent / 100), (spectre, had - s.PlayerLife));
    }

    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));

    static bool Spells(Poe2Monsters.Variety v, Func<MonsterMove[], bool> which) => v.Spectre != 0 && v.Beast == 0 && v.TamedAs is null
        && PresetWorldPoe2.Minion(v.Id, 40) is { Kit: { } kit } && which([.. kit.Moves.Where(m => m.SkillId != kit.RangedSkillId && Poe2MonsterSkills.SpectreSpell(m))]);

    // When each of its spells started, and what became of the enemy, over so many seconds.
    static (InstanceSessionPoe2 S, List<(double At, uint Skill)> Starts) Fights(string variety, double seconds, int away = 20)
    {
        var s = World([Spectre(variety)], SkillsWestWorldPoe2.Still(200 + away, 200, 100_000_000));
        s.AnimationClips = Clips.Value;
        var starts = new List<(double, uint)>();
        for (double t = 1; t < 1 + seconds; t += 1 / 30.0)
            foreach (var m in s.Tick(t))
                if (m is [0x01, 0xc8, ..] && s.MinionIds.Contains(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))))
                    starts.Add((t, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7))));
        return (s, starts);
    }

    [Fact]
    public void It_casts_its_projectile_spell_at_its_cooldown()
    {
        if (!Ready) return;
        var caster = Caster;
        var move = PresetWorldPoe2.Minion(caster.Id, 40)!.Kit!.Moves.Single(Poe2MonsterSkills.SpectreSpell);
        var (s, starts) = Fights(caster.Id, 3 * move.CooldownSeconds + 2);
        var casts = starts.Where(x => x.Skill == move.SkillId).Select(x => x.At).ToList();
        Assert.InRange(casts.Count, 3, 4);
        Assert.All(casts.Zip(casts.Skip(1)), p => Assert.InRange(p.Second - p.First, move.CooldownSeconds - 0.01, move.CooldownSeconds + 3));
        Assert.True(s.MonsterLife(0) < 100_000_000);
        Assert.Equal(World([Spectre(caster.Id)]).PlayerLife, s.PlayerLife);
    }

    static Poe2Monsters.Variety Caster => First(v => Spells(v, moves => moves is [{ CooldownSeconds: >= 3, MinCells: <= 10, MaxCells: >= 25 }]));

    [Fact]
    public void Taking_the_gem_out_ends_a_cast_in_progress()
    {
        if (!Ready) return;
        var move = PresetWorldPoe2.Minion(Caster.Id, 40)!.Kit!.Moves.Single(Poe2MonsterSkills.SpectreSpell);
        int Lost(bool out_)
        {
            var s = World([Spectre(Caster.Id)], SkillsWestWorldPoe2.Still(220, 200, 100_000_000));
            s.AnimationClips = Clips.Value;
            double t = 1;
            bool Began() => s.Tick(t).Any(m => m is [0x01, 0xc8, ..] && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7)) == move.SkillId);
            while (!Began()) Assert.True((t += 1 / 30.0) < 10);
            Assert.Equal(100_000_000, s.MonsterLife(0));
            if (out_)
            {
                var slots = (Poe2Inventory)SkillsEastWorldPoe2.Field(s, "_skillSlots")!;
                foreach (var _ in (IEnumerable)SkillsEastWorldPoe2.Call(s, "TakeGem", slots.Items.Single().Id)!) { }
                Assert.Empty(s.MinionIds);
            }
            for (double end = t + 3; t < end; t += 1 / 30.0) s.Tick(t);
            return 100_000_000 - s.MonsterLife(0);
        }
        Assert.True(Lost(false) > 0);
        Assert.Equal(0, Lost(true));
    }

    // One without such a spell carries its variety's skills too, and starts nothing but those, and none that belongs to its death.
    [Fact]
    public void A_monster_without_such_a_spell_fights_with_its_own_skills()
    {
        if (!Ready) return;
        var fighter = First(v => !v.CorpseUnusable && Spells(v, moves => moves is []) && PresetWorldPoe2.Minion(v.Id, 40)!.Attack is not null);
        var kit = PresetWorldPoe2.Minion(fighter.Id, 40)!.Kit!;
        var (s, starts) = Fights(fighter.Id, 11, away: 8);
        Assert.NotEmpty(starts);
        Assert.All(starts, x => Assert.Contains(x.Skill, kit.Moves.Select(m => m.SkillId)));
        Assert.All(starts, x => Assert.DoesNotContain(x.Skill, kit.EndsUser));
        Assert.True(s.MonsterLife(0) < 100_000_000);
    }

    // One whose skills give it nothing to fight with (InstanceSessionPoe2.SpectreFights): its attack alone, and none of the skills it has beside it.
    [Fact]
    public void A_monster_whose_skills_cannot_fight_has_its_attack_alone()
    {
        if (!Ready) return;
        var plain = First(v => v.Spectre != 0 && !v.CorpseUnusable && v.Beast == 0 && v.TamedAs is null
            && PresetWorldPoe2.Minion(v.Id, 40) is { Kit: null, Attack: not null });
        var (s, starts) = Fights(plain.Id, 11, away: 8);
        Assert.NotEmpty(starts);
        Assert.All(starts, x => Assert.Equal(ActorSkillsPoe2.FirstSkillId, x.Skill));
        Assert.True(s.MonsterLife(0) < 100_000_000);
    }
}
