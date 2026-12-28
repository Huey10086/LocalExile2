using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The records of a character's skills are written together after a swap, a buff's end or a change of the gear: the stats they are
/// made of are summed up once for each weapon set, not once for each skill (InstanceSessionPoe2.SkillSets.cs, RecordsTogether).</summary>
[Collection(SharedState.Name)]
public class SkillRecordsTogetherPoe2Tests : SharedState
{
    static bool Ready()
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return false;
        (Poe2Uniques.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
        return true;
    }

    static InstanceSessionPoe2 World(string preset)
    {
        var s = WornStats.Roll(PresetWorldPoe2.Entered(PresetWorldPoe2.Named(preset), 100, []), new Random(3));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRules = true;
        for (double t = 0.2; t < 1; t += 0.05) s.Tick(t);
        return s;
    }

    static readonly MethodInfo Together = typeof(InstanceSessionPoe2).GetMethod("RecordsTogether", BindingFlags.Instance | BindingFlags.NonPublic)!.MakeGenericMethod(typeof(IReadOnlyList<GrantedSkillPoe2>));
    static readonly MethodInfo Same = typeof(InstanceSessionPoe2).GetMethod("SameRecord", BindingFlags.Static | BindingFlags.NonPublic)!;

    static IReadOnlyList<GrantedSkillPoe2> Skills(InstanceSessionPoe2 s) => ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Skills!;

    static (IReadOnlyList<GrantedSkillPoe2> Records, int Sums) Write(InstanceSessionPoe2 s, IReadOnlyList<GrantedSkillPoe2> skills, bool together)
    {
        WornStats.Call(s, "ForgetCombatStats");
        int before = s.StatsSummed;
        Func<IReadOnlyList<GrantedSkillPoe2>> make = () => (IReadOnlyList<GrantedSkillPoe2>)WornStats.Call(s, "RecordsOf", skills)!;
        var records = together ? (IReadOnlyList<GrantedSkillPoe2>)Together.Invoke(s, [make])! : make();
        return (records, s.StatsSummed - before);
    }

    static void Swap(InstanceSessionPoe2 s, int set, double t) => s.Handle([0x00, 0xfe, 0x00, (byte)set], t);

    [Theory]
    [InlineData("earthshatter-titan", false)]
    [InlineData("lightning-deadeye", false)]
    [InlineData("lightning-arrow-mana", false)]
    [InlineData("plant-varashta", false)]
    [InlineData("earthshatter-titan", true)]
    [InlineData("lightning-deadeye", true)]
    public void Records_written_together_are_as_each_alone_and_sum_the_stats_up_once(string preset, bool weak)
    {
        if (!Ready()) return;
        var s = World(preset);
        // Too weak for some of its items, which then give nothing: that is found out while the stats are summed.
        if (weak) s.BonusPlayerStats["global_equipment_attribute_requirements_+%"] = 1000;
        for (int set = 0; set < 2; set++)
        {
            Swap(s, set, 1 + set);
            var skills = Skills(s);
            var (alone, sums) = Write(s, skills, together: false);
            var (records, once) = Write(s, skills, together: true);
            Assert.Equal(weak, ((HashSet<byte>)WornStats.Call(s, "UnmetRows")!).Count > 0);
            Assert.Equal(alone.Count, records.Count);
            for (int i = 0; i < alone.Count; i++) Assert.True((bool)Same.Invoke(null, [alone[i], records[i]])!, $"set {set}, skill {alone[i].Id:X}");
            // Three times as many skills cost no sum more: it hangs on the weapon sets alone.
            Assert.Equal(once, Write(s, [.. skills, .. skills, .. skills], together: true).Sums);
            Assert.True(once < sums, $"set {set}: {once} sums together, {sums} alone");
        }
    }

    static void SameAsFresh(InstanceSessionPoe2 s, double t, string when)
    {
        // Low life and no mana: the conditions of the kept stats are looked at again.
        WornStats.Set(s, "_playerLife", 1);
        WornStats.Set(s, "_playerMana", 1);
        var kept = s.CombatStats(t).OrderBy(v => v.Key, StringComparer.Ordinal).ToList();
        WornStats.Call(s, "ForgetCombatStats");
        var fresh = s.CombatStats(t).OrderBy(v => v.Key, StringComparer.Ordinal).ToList();
        Assert.True(fresh.SequenceEqual(kept), $"{when}: {string.Join(", ", fresh.Except(kept).Concat(kept.Except(fresh)).Take(6))}");
        WornStats.Set(s, "_playerLife", Convert.ToInt32(WornStats.Get(s, "_maximumLife")));
        WornStats.Set(s, "_playerMana", Convert.ToInt32(WornStats.Get(s, "_maximumMana")));
    }

    // The beat has 33 ms: what a skill takes of its supports, its modifiers and its combat values stay until something of them changes. The
    // stats are summed up again each CombatStatsSeconds, for what ends by time alone, once a second for the charges that the flasks gain
    // (FlaskRulesTick), and at no tick between.
    [Theory]
    [InlineData("earthshatter-titan")]
    [InlineData("lightning-deadeye")]
    [InlineData("lightning-arrow-mana")]
    [InlineData("plant-varashta")]
    public void An_ordinary_tick_works_nothing_out_anew(string preset)
    {
        if (!Ready()) return;
        var s = World(preset);
        double t = 1;
        for (int k = 0; k < 90; k++, t += 0.033) s.Tick(t);
        (int, int, int, int) Made() => (SupportsPoe2.FitsMade, s.ModifiersMade, s.CombatsMade, s.NodesMade);
        var before = Made();
        int summing = 0;
        for (int k = 0; k < 60; k++, t += 0.033)
        {
            int sums = s.StatsSummed;
            s.Tick(t);
            if (s.StatsSummed != sums) summing++;
        }
        Assert.Equal(before, Made());
        Assert.InRange(summing, 0, (int)Math.Ceiling(60 * 0.033 / InstanceSessionPoe2.CombatStatsSeconds) + (int)Math.Ceiling(60 * 0.033));
    }

    // What is kept is what would be made now: nobody has added something to the kept objects, and no change was missed.
    [Theory]
    [InlineData("earthshatter-titan")]
    [InlineData("lightning-deadeye")]
    [InlineData("lightning-arrow-mana")]
    [InlineData("plant-varashta")]
    public void What_the_skills_keep_is_what_they_would_be_made_with_now(string preset)
    {
        if (!Ready()) return;
        Poe2Monster Foe(int x, int y) => SkillsWestWorldPoe2.Still(x, y) is var m ? m with { Object = m.Object with { Life = 2_000_000_000, Rarity = MonsterRarity.Rare }, LevelStats = new(82, 2_000_000_000, 0, 0, 0, 0, 6000) } : m;
        var s = WornStats.Roll(PresetWorldPoe2.Entered(PresetWorldPoe2.Named(preset), 100, [Foe(220, 200), Foe(224, 206), Foe(230, 194)]), new Random(3));
        (s.PlayerClips, s.CombatRules, s.GroundEffectsEnabled) = (PresetWorldPoe2.Clips, true, true);
        double t = 0.2;
        s.Arrange("life", t, "on");
        s.Arrange("mana", t, "on");
        for (; t < 1; t += 0.05) s.Tick(t);
        var ids = Skills(s).Select(k => k.Id).ToList();
        void Compare(string when)
        {
            var kept = Told();
            foreach (string of in new[] { "_modifiersKept", "_combatsKept", "_weaponsKept" }) ((System.Collections.IDictionary)WornStats.Get(s, of)!).Clear();
            ((System.Collections.IList)WornStats.Get(s, "_nodesKept")!).Clear();
            WornStats.Set(s, "_heldStatsKept", null!);
            WornStats.Set(s, "_skillStatsKept", null!);
            var fresh = Told();
            for (int i = 0; i < ids.Count; i++) Assert.True(fresh[i] == kept[i], $"{when}, skill {ids[i]:X}:\nnow  {fresh[i]}\nkept {kept[i]}");
            Assert.Equal(fresh[^1], kept[^1]);
        }
        List<string> Told() => [.. ids.Select(id => Tell(s.GemModifiers(id)) + Tell(WornStats.Call(s, "GemCombat", id))), Tell(s.PlayerStatBag())];
        Compare("at the start");
        foreach (uint id in ids.Where(InstanceGemsPoe2.IsGemSkill).ToList())
        {
            s.Handle(PresetWorldPoe2.UseAt(id, 20, 0), t);
            s.Handle(SkillsWestWorldPoe2.Release, t + 0.03);
            for (double end = t + 1; t < end; t += 0.05) s.Tick(t);
            Compare($"after a use of {id:X}");
            Swap(s, 1 - s.WeaponSet, t);
            Compare($"after a swap to set {s.WeaponSet}");
        }
        s.BonusPlayerStats["skill_speed_+%"] = 17;
        s.Tick(t += 0.05);
        Compare("with a stat more");
        // Buffs, and the same buffs run out by time alone.
        All(WornStats.Call(s, "SetRage", Convert.ToInt32(WornStats.Call(s, "MaximumRageLocked")), t));
        s.Tick(t += 0.05);
        Compare("with full Rage");
        for (double end = t + 20; t < end; t += 0.05) s.Tick(t);
        Compare("after all buffs ran out");
        // Each change of the character: the kept values are those of the changed one, and not the old ones again.
        void Changed(string what, Action change)
        {
            var before = Told();
            change();
            var after = Told();
            Assert.False(before.SequenceEqual(after), $"{what} changed nothing");
            Compare(what);
            s.Tick(t += 0.05);
            Compare($"{what}, a tick later");
        }
        if (s.Worn[Poe2Equipment.MainRow((byte)s.WeaponSet)].Count == 0) Swap(s, 1 - s.WeaponSet, t);   // the bow serves both sets
        Changed("without the weapon", () => ItemWorldPoe2.TakeOff(s, Poe2Equipment.MainRow((byte)s.WeaponSet), t));
        Assert.True(s.Arrange("gold", t, "100000000").Result.Ok);
        // All but those that a jewel holds.
        ushort[] free = [.. ((System.Collections.IDictionary)WornStats.Get(s, "_passives")!).Keys.Cast<ushort>().Where(n => !(bool)WornStats.Call(s, "HoldsJewel", n)!)];
        int had = s.Passives.Count;
        // One after the other: some may not go (the points they grant are spent).
        Changed("without the passives", () => 
        {
            for (int left = int.MaxValue; s.Passives.Count < left;)     // from the ends of the tree inwards
            {
                left = s.Passives.Count;
                foreach (ushort node in free.Where(n => ((System.Collections.IDictionary)WornStats.Get(s, "_passives")!).Contains(n))) WornStats.Call(s, "RefundPassives", (IReadOnlyList<ushort>)[node]);
            }
        });
        Assert.True(s.Passives.Count <= had - 60, $"{s.Passives.Count} of {had} passives left");
        var (done, _) = s.Arrange("level", t, "90");
        Assert.True(done.Ok, done.Text);
        s.Tick(t += 0.05);
        Compare("at a lower level");
    }

    // Game_POE2_KEPT_CHECK in the server's log: the counts of all sessions every ten seconds, and each new difference once.
    [Fact]
    public void The_log_counts_the_comparisons_of_all_sessions_and_names_a_difference_once()
    {
        var lines = new List<string>();
        Assert.Null(KeptLog.Of(null, lines.Add, 0));
        Assert.Null(KeptLog.Of("0", lines.Add, 0));
        var log = KeptLog.Of("16", lines.Add, 0)!;
        Assert.Equal(16, log.Every);
        Parallel.For(0, 1000, _ => log.Add(null, 9_999));
        log.Add("nodes: kept 1 now 2", 9_999);
        log.Add("nodes: kept 1 now 2", 10_000);
        log.Add(null, 19_999);
        log.Add(null, 20_000);
        Assert.Equal(["kept-check: DIFFERENT nodes: kept 1 now 2", "kept-check: 1002 compared, 2 different", "kept-check: 1004 compared, 2 different"], lines);
    }

    // Game_POE2_KEPT_CHECK: in a fight with swaps nothing kept is different from what is made anew, and to compare changes nothing in it.
    [Theory]
    [InlineData("earthshatter-titan")]
    [InlineData("lightning-arrow-mana")]
    [InlineData("plant-varashta")]
    public void The_check_of_the_kept_values_finds_none_that_is_different(string preset)
    {
        if (!Ready()) return;
        string Fight()
        {
            Poe2Monster Foe(int x, int y) => SkillsWestWorldPoe2.Still(x, y) is var m ? m with { Object = m.Object with { Life = 2_000_000_000, Rarity = MonsterRarity.Rare }, LevelStats = new(82, 2_000_000_000, 0, 0, 0, 0, 6000) } : m;
            var s = WornStats.Roll(PresetWorldPoe2.Entered(PresetWorldPoe2.Named(preset), 100, [Foe(220, 200), Foe(224, 206), Foe(230, 194)]), new Random(3));
            (s.PlayerClips, s.CombatRules, s.GroundEffectsEnabled) = (PresetWorldPoe2.Clips, true, true);
            double t = 0.2;
            s.Arrange("life", t, "on");
            var told = new List<string>();
            foreach (uint id in Skills(s).Select(k => k.Id).Where(InstanceGemsPoe2.IsGemSkill).ToList())
            {
                told.AddRange(s.Handle(PresetWorldPoe2.UseAt(id, 20, 0), t).Concat(s.Handle(SkillsWestWorldPoe2.Release, t + 0.03)).Select(Convert.ToHexString));
                for (double end = t + 0.5; t < end; t += 0.05) told.AddRange(s.Tick(t).Select(Convert.ToHexString));
                Swap(s, 1 - s.WeaponSet, t);
            }
            return string.Join("\n", told);
        }
        string plain = Fight();
        KeptCheck.ComparedHere = 0;
        KeptCheck.Here = (7, []);
        try
        {
            Assert.Equal(plain, Fight());
            Assert.Empty(KeptCheck.Here.Value.Different);
            Assert.True(KeptCheck.ComparedHere > 500, $"only {KeptCheck.ComparedHere} compared");
            KeptCheck.Same("a value", new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }, new Dictionary<string, int> { ["b"] = 2, ["a"] = 1 });
            Assert.Empty(KeptCheck.Here.Value.Different);
            KeptCheck.Same("a value", new Dictionary<string, int> { ["a"] = 1 }, new Dictionary<string, int> { ["a"] = 2 });
            Assert.Contains("a value: kept", Assert.Single(KeptCheck.Here.Value.Different));
        }
        finally { KeptCheck.Here = null; }
    }

    // The nodes' stats are made once for each weapon set, however often the sets change places.
    [Theory]
    [InlineData("earthshatter-titan")]
    [InlineData("lightning-arrow-mana")]
    [InlineData("plant-varashta")]
    public void The_nodes_stats_are_made_once_for_each_weapon_set(string preset)
    {
        if (!Ready()) return;
        var s = World(preset);
        double t = 1;
        for (int k = 0; k < 2; k++) { Swap(s, 1 - s.WeaponSet, t += 1); s.Tick(t); }
        int made = s.NodesMade;
        for (int k = 0; k < 10; k++) { Swap(s, 1 - s.WeaponSet, t += 1); s.Tick(t); }
        Assert.Equal(made, s.NodesMade);
    }

    // An object's values with all they hold, dictionaries and sets in one order.
    static string Tell(object? of, int depth = 0) => of switch
    {
        null => "-",
        string or ValueType when of is string || of.GetType().IsPrimitive || of.GetType().IsEnum => Convert.ToString(of, System.Globalization.CultureInfo.InvariantCulture)!,
        System.Collections.IDictionary d => "{" + string.Join(",", d.Keys.Cast<object>().Select(k => $"{Tell(k, depth + 1)}={Tell(d[k], depth + 1)}").Order(StringComparer.Ordinal)) + "}",
        System.Collections.IEnumerable e when of.GetType().Name.StartsWith("HashSet", StringComparison.Ordinal) => "(" + string.Join(",", e.Cast<object?>().Select(v => Tell(v, depth + 1)).Order(StringComparer.Ordinal)) + ")",
        System.Collections.IEnumerable e => "[" + string.Join(",", e.Cast<object?>().Select(v => Tell(v, depth + 1))) + "]",
        System.Runtime.CompilerServices.ITuple u => "<" + string.Join(",", Enumerable.Range(0, u.Length).Select(i => Tell(u[i], depth + 1))) + ">",
        _ when depth > 6 => of.ToString()!,
        _ => of.GetType().Name + "(" + string.Join(";", of.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).Select(p => $"{p.Name}:{Tell(p.GetValue(of), depth + 1)}")) + ")",
    };

    static void All(object? messages) { foreach (var _ in (IEnumerable<byte[]>)messages!) { } }

    // Skills kept to the other set have their records made of its stats: those of the set in hand, and their conditions, stay its own.
    [Theory]
    [InlineData("earthshatter-titan")]
    [InlineData("lightning-deadeye")]
    [InlineData("lightning-arrow-mana")]
    [InlineData("plant-varashta")]
    public void The_other_sets_conditions_do_not_stay_behind(string preset)
    {
        if (!Ready()) return;
        var s = World(preset);
        double t = 1;
        for (int swap = 1; swap <= 4; swap++, t += 1)
        {
            All(WornStats.Call(s, "SetRage", Convert.ToInt32(WornStats.Call(s, "MaximumRageLocked")), t));
            Swap(s, swap % 2, t);
            s.CombatStats(t);
            All(WornStats.Call(s, "PassiveSkillRecordsChanged"));
            SameAsFresh(s, t, $"set {swap % 2} after the swap");
            // A state of the player's ends as he swaps, and the records are written for both.
            s.CombatStats(t + 0.5);
            All(WornStats.Call(s, "SetRage", 0, t + 0.5));
            Swap(s, (swap + 1) % 2, t + 0.5);
            Swap(s, swap % 2, t + 0.5);
            s.CombatStats(t + 0.5);
            All(WornStats.Call(s, "PassiveSkillRecordsChanged"));
            SameAsFresh(s, t + 0.5, $"set {swap % 2}, a buff gone in the same tick");
        }
    }
}
