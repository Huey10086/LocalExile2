using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a skill's own tab of the character panel shows (InstanceSessionPoe2.SkillPanelDamage.cs).</summary>
[Collection(SharedState.Name)]
public sealed class PanelSkillDamagePoe2Tests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    static List<byte[]> Renew(InstanceSessionPoe2 s) =>
        [.. (IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("PassiveSkillRecordsChanged", Hidden)!.Invoke(s, [])!];

    static GrantedSkillPoe2 Record(InstanceSessionPoe2 s, uint id) =>
        ((PlayerObjectPoe2)typeof(InstanceSessionPoe2).GetField("_player", Hidden)!.GetValue(s)!).Skills!.Single(k => k.Id == id);

    static Dictionary<uint, int> Shown(GrantedSkillPoe2 record, int set = 0) => record.Shown(set)!.ToDictionary(x => x.Key, x => x.Value);

    // A tester's Deadeye, with the levels' table as the Gateway gives it.
    static InstanceSessionPoe2 Deadeye()
    {
        var s = PanelTotalsPoe2Tests.World("deadeye");
        s.MonsterLevels = Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"));
        return s;
    }

    [Fact]
    public void An_attacks_tab_shows_what_its_hits_deal_and_is_sent_once()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = Deadeye();
        uint arrow = PresetWorldPoe2.Skill("Lightning Arrow");
        var before = Record(s, arrow);
        Assert.NotEmpty(Renew(s));
        Assert.Empty(Renew(s));   // nothing changed since
        var record = Record(s, arrow);
        // The hits start from these: only the lists sent are others.
        Assert.Equal(before.Stats, record.Stats);
        Assert.Equal(before.HandStats, record.HandStats);

        var damage = SceneSetup.SheetDamage(s, arrow, AttackPoe2.Of(record), 1.0)!;
        var sets = damage.Values.ToList();
        for (int set = 0; set < sets.Count; set++)
        {
            var shown = Shown(record, set);
            var types = DamagePoe2.Types.Select(t => (Type: t, Keys: InstanceGemsPoe2.DamageKeys[t])).ToList();
            Assert.Equal(sets[set], string.Join(", ", types.Where(t => shown[t.Keys.Max] > 0).Select(t => $"{t.Type} {shown[t.Keys.Min]}-{shown[t.Keys.Max]}")));
            Assert.Equal(types.Sum(t => shown[t.Keys.Max]), shown[Poe2StartingSkills.MainHandMaximumTotalDamage]);
            Assert.True(shown[InstanceGemsPoe2.DamageKeys[DamageType.Lightning].Max] > 0, "Lightning Arrow converts to lightning");
        }

        var main = Shown(record);
        Assert.Equal(s.PlayerAttackCriticalChance(arrow, 1) * 100, main[InstanceSessionPoe2.CriticalChanceKey], 0.51);
        Assert.Equal(s.PlayerAttackCriticalBonus(1, arrow), main[InstanceSessionPoe2.CriticalBonusKey]);
        int average = main[InstanceSessionPoe2.AverageDamagePerUseKey];
        Assert.True(average > 0);
        Assert.Equal((int)Math.Round(average * (double)main[Poe2StartingSkills.HundredTimesAttacksPerSecond] / 100, MidpointRounding.AwayFromZero),
            main[Poe2StartingSkills.HundredTimesDamagePerSecond]);
    }

    [Theory]
    [InlineData("Bow Shot")]
    [InlineData("Lightning Arrow")]
    [InlineData("Tornado Shot")]
    [InlineData("Electrocuting Arrow")]
    [InlineData("Lightning Rod")]
    public void The_attacks_a_second_are_the_ones_the_server_plays(string name)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = Deadeye();
        Renew(s);
        var sheet = System.Text.Json.JsonSerializer.SerializeToElement(s.Arrange("sheet", 1).Result.Data);
        double uses = sheet.GetProperty("skills").EnumerateArray().Single(k => k.GetProperty("name").GetString() == name).GetProperty("usesPerSecond").GetDouble();
        Assert.Equal(uses, Shown(Record(s, PresetWorldPoe2.Skill(name)))[Poe2StartingSkills.HundredTimesAttacksPerSecond] / 100.0, 0.01);
    }

    // The client's own hundred_times_average_damage_per_main_hand_hit (0x14275b560), run under the emulator for these values.
    [Theory]
    [InlineData(0, 0, 100, 57150)]
    [InlineData(0, 0, 90, 51435)]
    [InlineData(1234, 237, 100, 73864)]
    [InlineData(1234, 237, 97, 71648)]
    [InlineData(3333, 151, 97, 83335)]
    public void The_average_hit_is_the_clients(int critical, int bonus, int hit, int expected) =>
        Assert.Equal(expected, InstanceSessionPoe2.AverageHit((442, 701), (critical, bonus), hit));

    [Fact]
    public void A_skill_that_is_no_attack_does_not_show_the_weapons_damage_a_second()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = Deadeye();
        Renew(s);
        var mirage = Record(s, PresetWorldPoe2.Skill("Mirage Deadeye"));
        Assert.True(mirage.Stats!.Single(x => x.Key == Poe2StartingSkills.HundredTimesDamagePerSecond).Value > 0);
        Assert.Equal(0, Shown(mirage)[Poe2StartingSkills.HundredTimesDamagePerSecond]);
    }

    static InstanceSessionPoe2 With(Func<InstanceSessionPoe2> made)
    {
        bool before = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2.PanelTotalsDefault = true;
        try
        {
            var s = made();
            s.CombatRules = true;
            s.MonsterLevels = Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"));
            Renew(s);
            return s;
        }
        finally { InstanceSessionPoe2.PanelTotalsDefault = before; }
    }

    static object? Field(InstanceSessionPoe2 s, string name) => typeof(InstanceSessionPoe2).GetField(name, Hidden)!.GetValue(s);

    // Each hit of the spell on a monster without defences lies in the range its tab shows, a critical one in the range times its bonus.
    [Theory]
    [InlineData("ArcPlayer", DamageType.Lightning)]
    [InlineData("FrostboltPlayer", DamageType.Cold)]
    public void A_spells_tab_shows_what_its_hits_deal(string effect, DamageType type)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        const int life = 100_000_000;
        var s = With(() => SkillsWestWorldPoe2.Fight(effect, 20, [SkillsWestWorldPoe2.Still(215, 200, life, level: 1)], CharacterClass.Sorceress, []));
        var record = Record(s, SkillsWestWorldPoe2.Slot());
        var shown = Shown(record);
        var key = InstanceSessionPoe2.SpellDamageKeys.Single(k => k.Type == type).Key;
        int low = shown[key.Minimum], high = shown[key.Maximum], bonus = shown[InstanceSessionPoe2.SpellCriticalBonusKey];
        Assert.True(high > 0);
        Assert.Equal((low, high), (shown[InstanceSessionPoe2.SpellMinimumTotalKey], shown[InstanceSessionPoe2.SpellMinimumTotalKey + 1]));

        int average = shown[InstanceSessionPoe2.AverageDamagePerUseKey];
        Assert.Equal(InstanceSessionPoe2.AverageHit((low, high), (shown[InstanceSessionPoe2.SpellCriticalChanceKey], bonus), 100), average);
        int ms = record.RecordStats!.Single(x => x.Key == InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat).Value;   // nothing changes her cast speed
        Assert.Equal(average * Math.Round(100_000.0 / ms) / 100, shown[Poe2StartingSkills.HundredTimesDamagePerSecond], 0.51);

        int hits = 0;
        for (double t = 1; t < 41; t += 2)
        {
            double before = SkillsWestWorldPoe2.Lost(s, 0, life);
            SkillsWestWorldPoe2.Use(s, t, t + 2, 20, target: 0);
            double lost = SkillsWestWorldPoe2.Lost(s, 0, life) - before;
            if (lost == 0) continue;
            hits++;
            double shock = s.MonsterShockFactor(0, t), critical = 1 + bonus / 100.0;
            Assert.True(lost >= low - 1 && lost <= high * shock + 1 || lost >= low * critical - 1 && lost <= high * shock * critical + 1,
                $"{effect}: {lost} is not in {low} to {high}, critical bonus {bonus} %, shock {shock}");
        }
        Assert.True(hits > 10, $"{hits} hits");
    }

    // Her Herald of Thunder comes on after the records were made, and damage hangs on it.
    [Fact]
    public void The_tab_follows_a_herald_that_goes_on_or_off()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var s = Deadeye();
        Renew(s);
        uint arrow = PresetWorldPoe2.Skill("Lightning Arrow"), herald = PresetWorldPoe2.Skill("Herald of Thunder");
        int before = Shown(Record(s, arrow))[Poe2StartingSkills.MainHandMaximumTotalDamage];
        for (double t = 0.1; t < 1; t += 0.1) _ = s.Tick(t).ToList();
        Assert.Contains(herald, s.ActivePersistent);
        int with = Shown(Record(s, arrow))[Poe2StartingSkills.MainHandMaximumTotalDamage];
        Assert.True(with > before, $"{before} without the herald, {with} with it");
        var damage = SceneSetup.SheetDamage(s, arrow, AttackPoe2.Of(Record(s, arrow)), 1.0)!;
        var shown = Shown(Record(s, arrow));
        Assert.Equal(damage.Values.First(), string.Join(", ", DamagePoe2.Types.Where(t => shown[InstanceGemsPoe2.DamageKeys[t].Max] > 0)
            .Select(t => $"{t} {shown[InstanceGemsPoe2.DamageKeys[t].Min]}-{shown[InstanceGemsPoe2.DamageKeys[t].Max]}")));
        var sent = s.Tick(1.1).Concat(s.Tick(1.2)).ToList();
        Assert.DoesNotContain(sent, m => m.AsSpan().SequenceEqual(InstanceGemsPoe2.ActorSkills(s.PlayerId, [Record(s, arrow)])));   // once
    }

    // The gem in Mirage Deadeye shows what the mirage's own arrows deal.
    [Fact]
    public void The_attack_inside_a_meta_gem_shows_the_mirages_damage()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var s = Deadeye();
        Renew(s);
        for (double t = 0.1; t < 1; t += 0.1) _ = s.Tick(t).ToList();
        var record = Assert.Single((Dictionary<uint, GrantedSkillPoe2>)Field(s, "_socketedSkills")!).Value;
        Assert.NotNull(record.Panel);
        var shown = Shown(record);
        Assert.Equal(InstanceGemsPoe2.DamageKeys.Values.Sum(k => shown[k.Max]), shown[Poe2StartingSkills.MainHandMaximumTotalDamage]);
        Assert.True(shown[InstanceSessionPoe2.CriticalChanceKey] > 0);
        Assert.True(shown[Poe2StartingSkills.HundredTimesDamagePerSecond] > 0);

        var rule = typeof(InstanceSessionPoe2).GetField("DeadeyeMirage", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null);
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("SpawnMirage", Hidden)!.Invoke(s, [rule, 1.0])!).ToList();
        var mirage = Field(s, "_mirage");
        Assert.NotNull(mirage);
        object Of(string name) => mirage.GetType().GetProperty(name)!.GetValue(mirage)!;
        var skill = (GrantedSkillPoe2)Of("Skill");
        var use = typeof(InstanceSessionPoe2).GetNestedType("AttackUse", BindingFlags.NonPublic)!.GetConstructors().Single(c => c.GetParameters().Length == 6)
            .Invoke([skill.Id, Of("Gem"), Of("Combat"), AttackPoe2.Of(skill), Of("Modifiers"), false]);
        use = typeof(InstanceSessionPoe2).GetMethod("WithPlayerDamage", Hidden)!.Invoke(s, [use, 1.0, null])!;
        use = typeof(InstanceSessionPoe2).GetMethod("Weaker", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [use, Of("DamageMore")])!;
        var dealt = (InstanceSessionPoe2.TypedAttackDamage)use.GetType().GetMethod("TypedOf")!.Invoke(use, [0])!;
        string Line(Func<DamageType, double> of) => string.Join(", ", DamagePoe2.Types.Select(d => $"{d} {of(d):0}"));
        string arrows = Line(d => dealt.Maximum[d]), tab = Line(d => shown[InstanceGemsPoe2.DamageKeys[d].Max]);
        Assert.True(arrows == tab, $"the mirage deals {arrows}; the tab shows {tab}");
    }

    [Fact]
    public void A_spell_inside_a_meta_gem_shows_its_damage()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        var s = With(() => TriggerGemsPoe2Tests.Fight("MetaCastOnCritPlayer", "IceNovaPlayer"));
        for (double t = 1; t < 2; t += 0.1) _ = s.Tick(t).ToList();
        var shown = Shown(((Dictionary<uint, GrantedSkillPoe2>)Field(s, "_socketedSkills")!)[InstanceGemsPoe2.SocketedSkillId(1, 0)]);
        Assert.True(shown[InstanceSessionPoe2.SpellDamageKeys.Single(k => k.Type == DamageType.Cold).Key.Minimum] > 0);
        Assert.True(shown[Poe2StartingSkills.HundredTimesDamagePerSecond] > 0);
    }

    [Fact]
    public void Without_the_switch_the_records_stay_as_they_were()
    {
        if (!PresetWorldPoe2.Ready) return;
        bool before = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2.PanelTotalsDefault = false;
        InstanceSessionPoe2 s;
        try { s = PresetWorldPoe2.InWorld(1000); }
        finally { InstanceSessionPoe2.PanelTotalsDefault = before; }
        s.CombatRules = true;
        s.MonsterLevels = Poe2Monsters.LoadLevels(PresetWorldPoe2.Table("default-monster-stats.json"));
        Renew(s);
        Assert.Null(Record(s, PresetWorldPoe2.Skill("Lightning Arrow")).Panel);
    }
}
