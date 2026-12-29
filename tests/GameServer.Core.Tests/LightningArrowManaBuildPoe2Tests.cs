using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The Lightning Arrow Deadeye on mana as a whole character (Data/Presets/lightning-arrow-mana.json): that it comes
/// out as it is written, and that its skills, gear and nodes work together.</summary>
[Collection(Name)]
public class LightningArrowManaBuildPoe2Tests : SharedState
{
    const string PresetName = "lightning-arrow-mana";
    readonly ITestOutputHelper output;

    public LightningArrowManaBuildPoe2Tests(ITestOutputHelper output)
    {
        this.output = output;
        if (!ItemWorldPoe2.Ready) return;
        // As in a start with no switch of its own for this build: its quiver carries both skills.
        (InstanceSessionPoe2.UntriedDefault, Poe2ModSkills.Several) = (InstanceSessionPoe2.UntriedFrom(null), false);
        (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
    }

    // The data of the uniques with Morior Invictus' modifiers (unique_jewels.py); without them the build cannot be made.
    static bool Ready => ItemWorldPoe2.Ready && HasMorior.Value;
    static readonly Lazy<bool> HasMorior = new(() => Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")).RollsOf("Morior Invictus").Count > 0);

    void Note(string text)
    {
        output.WriteLine(text);
        if (Environment.GetEnvironmentVariable("PROBE_ARROW") is { Length: > 0 } file) File.AppendAllText(file, text + "\n");
    }

    static PresetWorldPoe2.Saved Built => PresetWorldPoe2.Named(PresetName);

    [Fact]
    public void The_preset_comes_out_whole()
    {
        if (!Ready) return;
        var s = PresetWorldPoe2.Entered(Built, 100, []);
        Note(Built.Text);
        Note(JsonSerializer.Serialize(s.Arrange("sheet", 1).Result.Data));
        Assert.DoesNotContain("problems", Built.Text);
    }

    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    // The character's skill of this effect: a socketed gem's, or one an item grants.
    static uint Skill(InstanceSessionPoe2 s, string effect)
    {
        if ((uint?)WornStats.Call(s, "SocketedSkill", effect) is { } own) return own;
        foreach (object hand in (System.Collections.IEnumerable)WornStats.Call(s, "SecondSkills")!)
            if ((string)Read(Read(hand, "Rule")!, "Effect")! == effect) return (uint)Read(hand, "Id")!;
        throw new InvalidOperationException("no skill " + effect);
    }

    static object? Read(object of, string name) => of.GetType().GetProperty(name, Any)?.GetValue(of) ?? of.GetType().GetField(name, Any)?.GetValue(of);

    static Poe2Monster Foe(int x, int y, int life = 2_000_000_000, MonsterRarity rarity = MonsterRarity.Normal) =>
        SkillsWestWorldPoe2.Still(x, y) is var m ? m with { Object = m.Object with { Life = (uint)life, Rarity = rarity }, LevelStats = new(82, 1000, 0, 0, 0, 0, 0) } : m;

    // The character at (200, 200) among these monsters, a second after it came in.
    static InstanceSessionPoe2 World(params Poe2Monster[] monsters) => Settled(PresetWorldPoe2.Entered(Built, 100, monsters));

    // One use at the cell so far from the player, let go at once, then so many seconds. The time after it.
    static double Use(InstanceSessionPoe2 s, string effect, int x, int y, double at, double wait, List<byte[]>? sent = null)
    {
        var said = s.Handle(PresetWorldPoe2.UseAt(Skill(s, effect), x, y), at).ToList();
        said.AddRange(s.Handle(SkillsWestWorldPoe2.Release, at + 0.02));
        double t = at + 0.03;
        for (; t < at + wait; t += 0.02) said.AddRange(s.Tick(t));
        sent?.AddRange(said);
        return t;
    }

    static string Effects(InstanceSessionPoe2 s, double t) => string.Join(' ', JsonDocument.Parse(JsonSerializer.Serialize(s.Arrange("effects", t).Result.Data)).RootElement.EnumerateArray()
        .Select(e => $"{e.GetProperty("kind").GetString()}@{e.GetProperty("on").GetUInt32()}:{e.GetProperty("seconds")}/{e.GetProperty("left")}"));

    // The same character with one item changed.
    static InstanceSessionPoe2 With(Func<SavedItem, SavedItem> change, params Poe2Monster[] monsters) => Settled(PresetWorldPoe2.Entered(Built with { Items = [.. Built.Items.Select(change)] }, 100, monsters));

    static int Mana(InstanceSessionPoe2 s) => Convert.ToInt32(WornStats.Get(s, "_playerMana"));
    static int Stat(int level, string effect, string id) => SkillsWestWorldPoe2.Gem(effect).At(level)!.Combat!.Sets![0].Stats[id];

    // The client begins a swing in a frame after the message and asks then whether she can pay. So nothing that goes out with the swing or
    // tells the lower mana, her regeneration's messages neither; the very next call that sends tells what is left.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_client_learns_a_swings_cost_only_after_it_has_begun_it(bool onMonster)
    {
        if (!Ready) return;
        var s = World(Foe(230, 200));
        s.CostOverTime = false;     // the cost in one piece, as it is for life: InputAnswersPoe2Tests has the other
        uint skill = Skill(s, "LightningArrowPlayer");
        s.SetPools(mana: 300);      // so that it regenerates all the while
        double told = 300;
        bool owed = false;
        int swings = 0, costs = 0;
        void See(IReadOnlyList<byte[]> sent, double t)
        {
            bool swing = sent.Any(m => m[0] == 1 && m[1] == 0xc8 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == s.PlayerId);
            foreach (var u in sent.Select(InstanceCombatPoe2.ReadLifeUpdate).Where(u => u is { Pool: InstanceCombatPoe2.ManaPool } && u.Value.ObjectId == s.PlayerId))
            {
                if (u!.Value.Current < told)
                {
                    Assert.False(swing, $"the cost of a swing in its own batch at {t:0.000}: {told} to {u.Value.Current}");
                    Assert.True(owed, $"a cost nobody swung for at {t:0.000}");
                    (costs, owed) = (costs + 1, false);
                }
                told = u.Value.Current;
            }
            if (!swing && !owed) Assert.Equal(Mana(s), sent.Select(InstanceCombatPoe2.ReadLifeUpdate).LastOrDefault(u => u is { Pool: InstanceCombatPoe2.ManaPool })?.Current ?? Mana(s));
            Assert.False(owed, $"the call after the swing did not tell its cost at {t:0.000}");
            if (swing) (swings, owed) = (swings + 1, true);
        }
        See(s.Handle(onMonster ? PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 230, 200) : PresetWorldPoe2.UseAt(skill, 30, 0), 1), 1);
        for (int k = 1; k < 400; k++) See(s.Tick(1 + k / 100.0), 1 + k / 100.0);
        Assert.True(swings >= 5 && costs >= swings - 1, $"{swings} swings, {costs} costs told");
    }

    [Fact]
    public void Every_skill_is_there_and_every_buff_that_reserves_Spirit_is_on()
    {
        if (!Ready) return;
        var s = World();
        foreach (string effect in new[] { "LightningArrowPlayer", "LightningRodPlayer", "TornadoShotPlayer", "VoltaicMarkPlayer", "BarragePlayer", "ManaTempestPlayer" }) Assert.NotEqual(0u, Skill(s, effect));
        string on = Effects(s, 1);
        foreach (string buff in new[] { "archmage_reservation", "herald_of_thunder", "wind_dancer_reservation", "ghost_dance_reserve", "lingering_mirage_deadeye_reservation" }) Assert.Contains(buff + "@", on);
        Assert.True(s.SpiritReserved <= s.SpiritMaximum, $"{s.SpiritReserved} of {s.SpiritMaximum}");
    }

    // Mirage Deadeye reserves no Spirit (its gem has none in the data), and her mana comes back by 4 % of the maximum a second, 78 % faster.
    [Fact]
    public void The_mirage_reserves_no_Spirit_and_the_mana_regenerates()
    {
        if (!Ready) return;
        // The node grants the skill, so both go; built from the text, as the lab's scene does it.
        var text = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json")))!;
        var skills = text["skills"]!.AsArray();
        Assert.True(skills.Remove(skills.Single(k => (string?)k!["grantedBy"] == "Tree:5817")));
        var nodes = text["nodes"]!.AsArray();
        Assert.True(nodes.Remove(nodes.Single(n => (int)n!["id"]! == 5817)));
        var less = PresetWorldPoe2.Build(text.ToJsonString());
        Note("without the mirage: " + less.Text);
        var with = World();
        var without = Settled(PresetWorldPoe2.Entered(less, 100, []));
        const string buff = "lingering_mirage_deadeye_reservation@";
        Assert.Equal((true, false), (Effects(with, 1).Contains(buff), Effects(without, 1).Contains(buff)));
        Assert.Equal(with.SpiritReserved, without.SpiritReserved);
        Assert.True(with.SpiritReserved > 0);
        // Full, since a modifier gives more of it with missing mana.
        Note($"mana {Mana(with)} of {MaximumMana(with)}");
        WornStats.Set(with, "_playerMana", (int)MaximumMana(with));
        double second = Convert.ToDouble(WornStats.Call(with, "ManaRegenBase")) * Convert.ToDouble(WornStats.Call(with, "ManaRegenFactor", 1.0));
        Note($"Spirit reserved {with.SpiritReserved} of {with.SpiritMaximum}; mana {second:0.0} a second");
        // 4 % of the maximum; 50 % increased regeneration (nodes) and 28 % increased recovery, in one sum.
        Assert.Equal(3360 * 0.04 * 1.78, second, 0.5);
    }

    // The gem in the last free slot. It holds 100 Spirit, as Archmage does: with the quiver that grants Archmage there is room for one of
    // the two only. With a plain quiver the Rhoa stands beside her, and she rides and shoots from its back.
    [Fact]
    public void The_Rhoa_carries_her_in_place_of_Archmage()
    {
        if (!Ready) return;
        bool extras = MonsterObjectPoe2.AllowNoDataExtras;
        MonsterObjectPoe2.AllowNoDataExtras = true;     // the Rhoa has a component of the bosses' switch
        try
        {
            uint gem = InstanceGemsPoe2.GemSkillId(8);
            var beside = Made(plain: false);
            Assert.InRange(beside.SpiritReserved, 100, beside.SpiritMaximum);
            Assert.True(beside.SpiritReserved + 100 > beside.SpiritMaximum);
            var s = Made(plain: true);
            uint rhoa = Assert.Single(s.MinionsOf(gem));
            Assert.InRange(s.SpiritReserved, 100, s.SpiritMaximum);
            var at = ((int X, int Y))WornStats.Call(s, "TargetCell", rhoa, 6.0)!;
            s.Handle(PresetWorldPoe2.UseOn(InstanceSessionPoe2.MountSkillId, rhoa, at.X, at.Y), 6);
            Ticked(s, 6.05, 11);
            Assert.Equal(rhoa, s.RiddenRhoa);
            var her = s.Walk.Cell(11);
            List<byte[]> shot = [.. s.Handle(PresetWorldPoe2.UseAt(Skill(s, "LightningArrowPlayer"), 230 - her.X, 200 - her.Y), 11), .. Ticked(s, 11.05, 12)];
            Assert.Contains(shot, m => m.Length > 1 && (m[0] << 8 | m[1]) == InstanceSkillsPoe2.ActionStartedId);
            Assert.Equal(rhoa, s.RiddenRhoa);
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = extras; }

        static List<byte[]> Ticked(InstanceSessionPoe2 s, double from, double to)
        {
            List<byte[]> sent = [];
            for (double t = from; t <= to; t += 0.05) sent.AddRange(s.Tick(t));
            return sent;
        }
        static InstanceSessionPoe2 Made(bool plain)
        {
            var text = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json")))!;
            var skills = text["skills"]!.AsArray();
            // Behind the skill the tree grants, which takes no slot of its own from it.
            Assert.Equal("Tree:5817", (string?)skills[^1]!["grantedBy"]);
            skills.Add(System.Text.Json.Nodes.JsonNode.Parse(
                """{"gems":[{"name":"Rhoa Mount","skill":"RhoaMountPlayer","level":20,"quality":0,"gem":"Metadata/Items/Gems/SkillGemRhoaMount"}]}"""));
            if (plain)
            {
                var quiver = text["items"]!.AsArray().Single(i => (string?)i!["slot"] == "offhand1")!.AsObject();
                quiver["mods"] = new System.Text.Json.Nodes.JsonArray([.. quiver["mods"]!.AsArray().Where(m => (string?)m!["section"] == "implicit").Select(m => m!.DeepClone())]);
                quiver["rarity"] = "normal";
                quiver.Remove("name");
            }
            var s = PresetWorldPoe2.Entered(PresetWorldPoe2.Build(text.ToJsonString()), 100, [Foe(230, 200)]);
            (s.RhoaRide, s.PlayerClips) = (true, PresetWorldPoe2.Clips);
            Ticked(s, 0.05, 6);
            return s;
        }
    }

    // Morior Invictus: "+{0} to Spirit per Socket filled", "+{0} to maximum Mana per Socket filled".
    [Fact]
    public void Morior_Invictus_gives_its_values_for_each_filled_socket()
    {
        if (!Ready) return;
        bool Body(SavedItem i) => i.Mods?.Any(m => MoriorMods.Any(x => x.Hash == m.Hash)) == true;
        var full = Built.Items.Single(Body);
        int sockets = full.Craft!.Sockets!.Count, filled = full.Craft.Sockets.Count(h => h != 0);
        Assert.Equal(sockets, filled);
        int Each(string stat) => PerSocketStats(full).GetValueOrDefault(stat);
        int whole = World().SpiritMaximum, bare = With(i => Body(i) ? i with { Craft = i.Craft! with { Sockets = [.. i.Craft.Sockets!.Select(_ => 0u)] } } : i).SpiritMaximum;
        Assert.True(Each("local_spirit_+_per_rune_or_soul_core") > 0);
        // Greatwolf's Rune of Willpower in one of them has no Spirit of its own.
        Assert.Equal(filled * Each("local_spirit_+_per_rune_or_soul_core"), whole - bare);
    }

    static IEnumerable<Poe2Uniques.UniqueMod> MoriorMods => Poe2UniqueJewels.Current.RollsOf("Morior Invictus").SelectMany(g => g.Mods);

    static Dictionary<string, int> PerSocketStats(SavedItem i) => i.Mods!.Select(m => (Values: m.Values, Mod: MoriorMods.FirstOrDefault(x => x.Hash == m.Hash))).Where(m => m.Mod is not null)
        .SelectMany(m => m.Mod!.Stats.Zip(m.Values, (x, v) => (x.Id, v))).ToDictionary(x => x.Id, x => x.v);

    // The Thaumic Draw, "Leeches {0}% of Physical Damage as Mana" and "Mana Leech recovers based on Lightning Damage as well": what the
    // whole build pays its arrows with.
    [Fact]
    public void The_quivers_mana_leech_pays_for_the_arrows()
    {
        if (!Ready) return;
        const ushort Leech = 37764;
        Assert.Contains(Built.Items, i => i.Mods?.Any(m => m.Hash == Leech) == true);
        // Mana short of full, one volley: what is still to come of the leech is asked at each step (a full pool ends it).
        double Most(InstanceSessionPoe2 s)
        {
            WornStats.Set(s, "_playerMana", 1000);
            double most = 0;
            s.Handle(PresetWorldPoe2.UseAt(Skill(s, "LightningArrowPlayer"), 15, 0), 1);
            for (double t = 1.02; t < 1.6; t += 0.02) { s.Tick(t); most = Math.Max(most, s.LeechLeft.Mana); }
            return most;
        }
        var foe = Foe(215, 200, rarity: MonsterRarity.Unique);
        double with = Most(World(foe)), without = Most(With(i => i with { Mods = i.Mods?.Where(m => m.Hash != Leech).ToList() }, foe));
        Note($"mana leeched by one volley: {with} with the modifier, {without} without");
        Assert.True(with > 79, $"{with}");   // what the arrow costs
        Assert.Equal(0, without);
    }

    // "Benefits granted by Mana Tempest also apply to Attacks": the spells' share and split, of the gem's level (inferred).
    [Fact]
    public void Mana_Tempest_empowers_the_attacks_and_is_left_behind()
    {
        if (!Ready) return;
        var s = World(Foe(215, 200, rarity: MonsterRarity.Unique), Foe(222, 206), Foe(222, 194));
        uint arrow = Skill(s, "LightningArrowPlayer");
        (int, int) Of(string effect) => ((int, int))WornStats.Call(s, "TempestForAttack", SkillsWestWorldPoe2.Gem(effect), WornStats.Call(s, "GemCombat", Skill(s, effect)))!;
        Assert.Equal((0, 0), Of("LightningArrowPlayer"));
        double t = Use(s, "ManaTempestPlayer", 5, 0, 1, 0.8);
        Assert.NotNull(s.ManaTempestDrain);
        Assert.Equal((Stat(20, "ManaTempestPlayer", "non_skill_base_all_damage_%_to_gain_as_lightning_with_spells_from_buff"), Stat(20, "ManaTempestPlayer", "mana_tempest_empowered_spells_split_to_X_additional_targets")), Of("LightningArrowPlayer"));
        Assert.NotEqual(0u, arrow);
        // A copy flies from the monster struck, not from the player.
        s.Handle(PresetWorldPoe2.UseAt(arrow, 15, 0), t);
        bool copied = false;
        for (double end = t + 0.6; t < end; t += 0.01)
        {
            s.Tick(t);
            copied |= ((System.Collections.IEnumerable)WornStats.Get(s, "_skillProjectiles")!).Cast<object>().Any(p => !(bool)Read(p, "FromPlayer")! && Read(p, "Use") is { } use && (int)Read(use, "TempestSplits")! > 0);
        }
        Assert.True(copied);
    }

    [Fact]
    public void Archmage_adds_lightning_to_the_attacks()
    {
        if (!Ready) return;
        var s = World();
        Assert.Equal(1, s.CombatStats(1)["archmage_affects_attacks"]);
        Assert.Equal((int)MaximumMana(s) / 100 * SkillsWestWorldPoe2.Gem("ArchmagePlayer").Effect.Sets![0].Stats["archmage_all_damage_%_to_gain_as_lightning_to_grant_to_non_channelling_spells_per_100_max_mana"],
            s.CombatStats(1)["non_skill_base_all_damage_%_to_gain_as_lightning_with_non_channelling_spells"]);
    }

    static double MaximumMana(InstanceSessionPoe2 s) => Convert.ToDouble(WornStats.Get(s, "_maximumMana"));

    [Fact]
    public void Rods_and_tornados_are_set_up_and_Barrage_repeats_what_comes_after_it()
    {
        if (!Ready) return;
        var s = World(Foe(222, 200, rarity: MonsterRarity.Unique));
        int Count(string kind, double t) => Effects(s, t).Split(' ').Count(e => e.StartsWith(kind + "@", StringComparison.Ordinal));
        double t = Use(s, "TornadoShotPlayer", 22, 0, 1, 0.5);
        // Of its five projectiles two may stand: its limit of one and Overabundance II's.
        Assert.Equal(2, Count("tornado", t));
        t = Use(s, "TornadoShotPlayer", 22, 0, t, 0.5);
        Assert.Equal(2, Count("tornado", t));
        t = Use(s, "LightningRodPlayer", 22, 0, t, 0.6);
        int once = Count("rod", t);
        Assert.InRange(once, 5, 6);    // one a projectile, a sixth by chance
        t = Use(s, "LightningRodPlayer", 22, 0, t, 0.6);
        t = Use(s, "LightningRodPlayer", 22, 0, t, 0.6);
        Assert.Equal(10, Count("rod", t));   // number_of_lightning_rods_allowed
        t = Use(s, "VoltaicMarkPlayer", 22, 0, t, 0.8);
        // Barrage's repeats of an arrow at the rods against the arrow alone.
        int before = s.MonsterLife(0);
        t = Use(s, "BarragePlayer", 22, 0, t, 0.5);
        Assert.Equal(2, s.ReadiedAttackRepeats(t));
        t = Use(s, "LightningArrowPlayer", 22, 0, t, 0.8);
        Assert.Equal(0, s.ReadiedAttackRepeats(t));
        Assert.True(before - s.MonsterLife(0) > 0);
    }

    static bool Has(SavedItem i, ushort mod) => i.Mods?.Any(m => m.Hash == mod) == true;
    static SavedItem Without(SavedItem i, ushort mod) => Has(i, mod) ? i with { Mods = [.. i.Mods!.Where(m => m.Hash != mod)] } : i;

    // Prism of Belief: "+{0} to Level of all Lightning Arrow Skills", of that skill alone.
    [Fact]
    public void The_jewel_raises_Lightning_Arrow_by_two_levels()
    {
        if (!Ready) return;
        const ushort Prism = 17719;
        int Level(InstanceSessionPoe2 s, string effect) => JsonSerializer.SerializeToElement(s.Arrange("sheet", 1).Result.Data).GetProperty("skills").EnumerateArray()
            .First(k => k.GetProperty("name").GetString() == effect).GetProperty("level").GetInt32();
        Assert.Contains(Built.Items, i => Has(i, Prism));
        var (with, without) = (World(), With(i => Without(i, Prism)));
        Assert.Equal((2, 0), (Level(with, "Lightning Arrow") - Level(without, "Lightning Arrow"), Level(with, "Lightning Rod") - Level(without, "Lightning Rod")));
    }

    // "Recover {0}% of maximum Mana on Kill" of the Sapphire.
    [Fact]
    public void A_kill_gives_the_jewels_share_of_the_mana()
    {
        if (!Ready) return;
        const ushort recovers = 45364;
        Assert.Contains(Built.Items, i => Has(i, recovers));
        int After(InstanceSessionPoe2 s)
        {
            WornStats.Set(s, "_playerMana", 1000);
            WornStats.Call(s, "KillRewards", 0, 1.0, true);
            return Mana(s);
        }
        var foe = Foe(260, 200);
        var with = World(foe);
        Assert.Equal((int)(MaximumMana(with) * 2 / 100), After(with) - After(With(i => Without(i, recovers), foe)), 2.0);
    }

    static byte[] Drink(int slot) => Convert.FromHexString("008C00" + slot.ToString("X8"));

    // The mana flask of the build, with the quiver's "{0}% increased Mana Recovery from Flasks" and without.
    [Fact]
    public void The_mana_flask_gives_more_through_the_quiver()
    {
        if (!Ready) return;
        const ushort more = 37371;   // UniqueManaFlaskRecovery1
        Assert.Contains(Built.Items, i => Has(i, more));
        double Gained(Func<SavedItem, SavedItem> change)
        {
            var (used, plain) = (With(change), With(change));
            foreach (var s in new[] { used, plain }) WornStats.Set(s, "_playerMana", 100);
            used.Handle(Drink(1), 1);
            for (double t = 1; t < 1.8; t += 1 / 60.0) { used.Tick(t); plain.Tick(t); }
            return Mana(used) - Mana(plain);
        }
        double with = Gained(i => i), without = Gained(i => Without(i, more));
        Note($"mana flask in 0.8 s: {with} with the quiver's modifier, {without} without");
        Assert.True(without > 50);
        // One sum with the character's other increases and reductions.
        int Sum(InstanceSessionPoe2 s) => s.CombatStats(1).GetValueOrDefault("flask_mana_to_recover_+%") + s.CombatStats(1).GetValueOrDefault("flask_life_and_mana_to_recover_+%");
        int all = Sum(World()), rest = Sum(With(i => Without(i, more)));
        Note($"increased recovery {all} with it, {rest} without");
        Assert.True(all >= rest + 100, $"{all}, {rest}");
        Assert.Equal((100.0 + all) / (100 + rest), with / without, 0.05);
    }

    // Rite of Passage is used by a rare monster's death, Headhunter takes its modifiers.
    [Fact]
    public void A_rare_monsters_death_uses_the_charm_and_gives_its_modifiers()
    {
        if (!Ready) return;
        InstanceSessionPoe2 After(MonsterRarity rarity)
        {
            var foe = Foe(215, 200, rarity: rarity);
            var s = World(foe with { Rolled = new(rarity, [], [], new Dictionary<string, int>()) { Affixes = [new("Speed", 1, "Speed", true, 1, [], [("attack_and_cast_speed_+%", 30, 30)], [], false)] } });
            s.CharmTriggers = true;
            WornStats.SetMonsterLife(s, 0, 1);
            Use(s, "LightningArrowPlayer", 15, 0, 1, 1);
            Assert.Equal(0, s.MonsterLife(0));
            return s;
        }
        var (rare, magic) = (After(MonsterRarity.Rare), After(MonsterRarity.Magic));
        int Speed(InstanceSessionPoe2 s) => ((Dictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!).GetValueOrDefault("attack_and_cast_speed_+%");
        Assert.Equal(30, Speed(rare) - Speed(magic));
        bool Used(InstanceSessionPoe2 s) => ((System.Collections.IDictionary)WornStats.Get(s, "_charmActiveUntil")!).Count > 0;
        Assert.Equal((true, false), (Used(rare), Used(magic)));
        Assert.True(rare.SpiritMaximum >= magic.SpiritMaximum);
        Assert.Equal(("Cat", null), (rare.PossessedBy, magic.PossessedBy));   // UniqueCharmCatPossess1
    }

    // The Stone Charm is used by the stun itself, and no second one takes while it lasts.
    [Fact]
    public void A_stun_uses_the_Stone_Charm_and_no_second_one_takes()
    {
        if (!Ready) return;
        var s = World(Foe(215, 200));
        s.CharmTriggers = s.StunMessages = true;
        var used = (System.Collections.IDictionary)WornStats.Get(s, "_charmActiveUntil")!;
        void Go(string method, params object[] with) { foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, method, with)!) { } }
        bool Stunned(double t)
        {
            Go("StunPlayer", 0, 100_000, new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), t, true);
            bool stunned = ((List<double>)WornStats.Get(s, "_playerStunTimes")!).Contains(t);
            Go("ChargeSourcesTick", t + 0.01);
            return stunned;
        }
        Go("ChargeSourcesTick", 1.0);
        Assert.Empty(used);
        Assert.True(Stunned(1.1));
        Assert.Single(used);
        double until = used.Values.Cast<double>().Single();
        Note($"Stone Charm: used by the stun, until {until:0.00}");
        Assert.True(until > 1.5);
        Assert.False(Stunned(1.2));
        Assert.True(Stunned(until + 5));
    }

    static List<(string Kind, int Charges, int PerUse)> Flasks(InstanceSessionPoe2 s) => SceneSetup.Flasks(s);

    // "80% increased Amount Recovered" and "30% reduced Charges per use" of the life flask, "70% increased Recovery rate" and "66% increased
    // maximum Charges" of the mana flask: each against the same flask without it.
    [Fact]
    public void The_flasks_have_their_modifiers()
    {
        if (!Ready) return;
        const ushort amount = 31969, used = 34781, rate = 21572, charges = 11325;
        foreach (ushort mod in new[] { amount, used, rate, charges }) Assert.Contains(Built.Items, i => Has(i, mod));
        // What the pool has more, half a second after the flask, than without the flask.
        double Gained(int slot, string pool, Func<SavedItem, SavedItem> change)
        {
            var (drunk, plain) = (With(change), With(change));
            foreach (var s in new[] { drunk, plain }) WornStats.Set(s, pool, 1);
            drunk.Handle(Drink(slot), 1);
            for (double t = 1; t < 1.5; t += 1 / 60.0) { drunk.Tick(t); plain.Tick(t); }
            return Convert.ToInt32(WornStats.Get(drunk, pool)) - Convert.ToInt32(WornStats.Get(plain, pool));
        }
        double life = Gained(0, "_playerLife", i => i), lifeWithout = Gained(0, "_playerLife", i => Without(i, amount));
        double mana = Gained(1, "_playerMana", i => i), manaWithout = Gained(1, "_playerMana", i => Without(i, rate));
        Note($"life flask in 0.5 s: {life}, {lifeWithout} without its amount; mana flask {mana}, {manaWithout} without its rate");
        Assert.True(lifeWithout > 50 && manaWithout > 50, $"{lifeWithout} {manaWithout}");
        Assert.InRange(life / lifeWithout, 1.75, 1.85);
        Assert.InRange(mana / manaWithout, 1.6, 1.75);      // the time is kept in tenths of a second

        int plainUse = Flasks(With(i => Without(i, used)))[0].PerUse, use = Flasks(World())[0].PerUse;
        Assert.Equal((int)(plainUse * 0.7 + 1e-9), use);
        var s2 = World();
        int before = Flasks(s2)[0].Charges;
        WornStats.Set(s2, "_playerLife", 1);
        s2.Handle(Drink(0), 1);
        Assert.Equal(before - use, Flasks(s2)[0].Charges);

        // The charges it can hold: filled by kills.
        int Full(InstanceSessionPoe2 s)
        {
            for (int k = 0; k < 40; k++) WornStats.Call(s, "AddFlaskCharges", (Func<Poe2FlaskRules.Kind, Dictionary<string, int>, double>)((_, _) => 20), int.MaxValue);
            return Flasks(s)[1].Charges;
        }
        int most = Full(World()), mostWithout = Full(With(i => Without(i, charges)));
        Assert.Equal(mostWithout * 166 / 100, most);
    }

    // Cooldown Recovery II in Ghost Dance and in Mirage Deadeye, against the same character without that support.
    [Fact]
    public void The_supports_shorten_the_cooldowns_of_Ghost_Dance_and_the_mirage()
    {
        if (!Ready) return;
        uint support = SkillsWestWorldPoe2.Gem("SupportCooldownRecoveryPlayerTwo").Hash;
        int Slot(string effect) => Built.SavedGems.Single(g => g.Socket is null && g.TypeHash == SkillsWestWorldPoe2.Gem(effect).Hash).Slot;
        InstanceSessionPoe2 Of(string? without, int own = 0)
        {
            var gems = Built.SavedGems.Where(g => without is null || g.TypeHash != support || g.Slot != Slot(without)).ToList();
            Assert.Equal(without is null ? 0 : 1, Built.SavedGems.Count - gems.Count);
            var s = PresetWorldPoe2.Entered(Built with { SavedGems = gems }, 100, [Foe(260, 200)]);
            if (own != 0) s.BonusPlayerStats["base_cooldown_speed_+%"] = own;
            return Settled(s);
        }
        // From the first shroud to the second.
        double Between(InstanceSessionPoe2 s)
        {
            double first = double.NaN;
            for (double t = 1; t < 40; t += 1 / 30.0)
            {
                s.Tick(t);
                if (s.GhostShrouds == 1 && double.IsNaN(first)) first = t;
                if (s.GhostShrouds == 2) return t - first;
            }
            return double.NaN;
        }
        double with = Between(Of(null)), without = Between(Of("GhostDancePlayer"));
        Note($"a shroud every {with:0.00} s, {without:0.00} s without the support");
        Assert.InRange(without / with, 1.38, 1.42);

        double Mirage(InstanceSessionPoe2 s)
        {
            double t = 1;
            s.Handle(PresetWorldPoe2.UseAt(Skill(s, "LightningArrowPlayer"), 22, 0), t);
            s.Handle(SkillsWestWorldPoe2.Release, t + 0.02);
            for (; s.Mirage is null && t < 2; t += 0.01) s.Tick(t);
            Assert.NotNull(s.Mirage);
            return Convert.ToDouble(WornStats.Get(s, "_mirageReadyAt")) - t;
        }
        Assert.Equal(10 / 1.4, Mirage(Of(null)), 0.05);
        Assert.Equal(10, Mirage(Of("MetaMirageDeadeyePlayer")), 0.05);
        Assert.Equal(10 / 1.9, Mirage(Of(null, 50)), 0.05);    // the player's own in the same sum
    }

    // The panel showed 3234 energy shield in two runs and 3690 in a third, in which rare monsters had been killed before (live 2026-12-27): Headhunter's
    // gift for 60 seconds, 30 % of the maximum life of 1520. Nothing grows by building again or by swapping the weapon sets. 3309 here: the amulet's
    // catalyst raises its 41 % increased maximum energy shield to 49 % (41 x 1.2, cut), as the guide's amulet has it. A crafting.json from before the
    // catalysts' tags, or none, gives no such bonus and so 3234; the test below holds the two apart. The sum by hand:
    //   flat 940 = helmet (109 + 73) x 1.2 x 2 = 437, body 50 x 1.2 x 5 = 300, gloves 15 x 1.2 = 18, boots 43 x 1.2 x 2 = 103 (each with 20 % quality),
    //              Spectral Ward 82: one for 12 of the body's evasion, 165 x 1.2 x 5 = 990;
    //   increased 252 % = tree 173 (seven nodes of 12, one of 15, Mindful Awareness 24, Patient Barrier 50), Kaom's totem in act 4 30, the amulet 49;
    //   940 x 3.52 = 3308.8, and with the amulet's bare 41: 940 x 3.44 = 3233.6.
    [Fact]
    public void Her_energy_shield_changes_by_a_taken_modifier_only()
    {
        if (!Ready) return;
        int Shield(InstanceSessionPoe2 of) => Convert.ToInt32(WornStats.Get(of, "_maximumEnergyShield"));
        var foe = Foe(215, 200, rarity: MonsterRarity.Rare);
        foe = foe with { Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = [new("Arcane", 1, "Arcane", true, 1, [], [("base_maximum_life_%_to_gain_as_total_energy_shield", 30, 30)], [], false)] } };
        var again = PresetWorldPoe2.Build(File.ReadAllText(Path.Combine(PresetWorldPoe2.Folder, "tests", "GameServer.Core.Tests", "Data", "Presets", PresetName + ".json")), Built.Items);
        List<int> seen = [];
        foreach (var made in new[] { Built, again })
        {
            var s = Settled(PresetWorldPoe2.Entered(made, 100, [foe]));
            seen.Add(Shield(s));
            double t = 1;
            for (int swap = 1; swap <= 10; swap++, t += 0.6)
            {
                s.Handle([0x00, 0xfe, 0x00, (byte)(swap % 2)], t);
                for (double end = t + 0.5; end - t > 0.4; t += 0.05) s.Tick(t);
            }
            for (double end = t + 1; t < end; t += 0.05) s.Tick(t);
            seen.Add(Shield(s));
            WornStats.SetMonsterLife(s, 0, 1);
            t = Use(s, "LightningArrowPlayer", 15, 0, t, 1);
            Assert.Equal(0, s.MonsterLife(0));
            seen.Add(Shield(s));
            for (double end = t + 61; t < end; t += 0.1) s.Tick(t);
            seen.Add(Shield(s));
        }
        Assert.Equal([3309, 3309, 3765, 3309, 3309, 3309, 3765, 3309], seen);
    }

    // The 75 between the two numbers are the amulet's quality and nothing else, and a preset names only catalysts that go on the item.
    [Fact]
    public void The_amulets_catalyst_gives_her_75_energy_shield()
    {
        if (!Ready) return;
        int Shield(Func<SavedItem, SavedItem> change) => Convert.ToInt32(WornStats.Get(With(change), "_maximumEnergyShield"));
        var crafting = ItemWorldPoe2.CraftingOf(Built.Items)!;
        var made = Built.Items.Where(i => i.Craft?.QualityType is > 0).ToList();
        Assert.Equal(3, made.Count);    // the amulet and both rings
        Assert.All(made, i => Assert.Contains("Ring", crafting.CatalystByHash(i.Craft!.QualityType)!.Classes));
        var amulet = Assert.Single(made, i => crafting.CatalystByHash(i.Craft!.QualityType)!.Kind.Tag == "defences");
        Assert.Equal((3309, 3234), (Shield(i => i), Shield(i => i == amulet ? i with { Craft = i.Craft! with { QualityType = 0, Quality = 0 } } : i)));
    }

    // A monster that dies just before the shot at it comes: the shot goes to the ground where it fell, names no dead target
    // (the client begins such an action and never releases it), costs its mana and hits what stands there.
    [Fact]
    public void A_shot_at_a_monster_that_has_just_died_goes_to_where_it_fell()
    {
        if (!Ready) return;
        var s = World(Foe(215, 200, life: 1), Foe(217, 200));
        uint arrow = Skill(s, "LightningArrowPlayer"), dead = s.MonsterId(0);
        double t = 1;
        s.Handle(PresetWorldPoe2.UseOn(arrow, dead, 215, 200), t);
        s.Handle(SkillsWestWorldPoe2.Release, t + 0.02);
        for (; t < 2.5; t += 0.02) s.Tick(t);
        Assert.Equal(0, s.BossLifeOf(0));
        double before = s.BossLifeOf(1);
        WornStats.Set(s, "_playerMana", 2000);
        var said = s.Handle(PresetWorldPoe2.UseOn(arrow, dead, 215, 200), t).ToList();
        Assert.InRange(Mana(s), 1, 1999);
        s.Handle(SkillsWestWorldPoe2.Release, t + 0.02);
        for (double end = t + 1; t < end; t += 0.02) s.Tick(t);
        var action = Assert.Single(said, m => m.Length > 15 && m[0] == 0x01 && m[1] == 0xc8);
        Assert.Equal(0, action[14] & 0x80);   // no target follows
        Assert.True(s.BossLifeOf(1) < before, "the shot hit nothing");
    }

    // The quality of Lightning Arrow, active_skill_shock_chance_+%_final, reaches what its hits roll with.
    [Fact]
    public void Lightning_Arrows_quality_gives_more_chance_to_shock()
    {
        if (!Ready) return;
        uint hash = SkillsWestWorldPoe2.Gem("LightningArrowPlayer").Hash;
        int Shocks(byte quality)
        {
            var gems = Built.SavedGems.Select(g => g.Socket is null && g.TypeHash == hash ? g with { Item = g.Item! with { Craft = g.Item.Craft! with { Quality = quality } } } : g).ToList();
            var s = Settled(PresetWorldPoe2.Entered(Built with { SavedGems = gems }, 100, []));
            return s.SkillStatBag(Skill(s, "LightningArrowPlayer")).GetValueOrDefault("active_skill_shock_chance_+%_final");
        }
        Assert.Equal((0, 40), (Shocks(0), Shocks(20)));     // two for each of it (GemEffects)
    }

    // The gem slows the walk towards 30 % of it by 160 % a second, until its contact, and lets it go after half of the attack: never a flat
    // 30 %. The real client (2026-12-27, 18 single shots while walking) went at 0.46 to 0.50 of its free speed from 0.15 to 0.35 s after the shot's
    // start, and covered 18.4 cells in the 0.5 s between two shots at 53.6 cells a second: 0.34 s of free walking.
    [Fact]
    public void The_walk_while_shooting_is_slowed_as_in_the_client()
    {
        if (!Ready) return;
        var s = World();
        uint arrow = Skill(s, "LightningArrowPlayer");
        s.Handle(PresetWorldPoe2.UseAt(arrow, 15, 0), 1);
        var pace = s.Walk.Pace!;
        int Of(string name) => s.RecordStat(arrow, Poe2SkillStatKeys.ByName[name]);
        string seen = $"speed {s.Walk.Speed:0.0}; change {Of(Poe2SkillRecordStats.PaceChange)}, penalty {Of(Poe2SkillRecordStats.PacePenalty)}, acceleration {Of(Poe2SkillRecordStats.PaceAcceleration)}, locked {Of(Poe2SkillRecordStats.PaceLocked)}; "
            + string.Join(' ', Enumerable.Range(0, 21).Select(k => $"{k * 50}:{pace.At(1 + k * 0.05):0.00}")) + $"; first 0.5 s {pace.Seconds(1, 1.5):0.000} s";
        Note(seen);
        // The button held: each shot starts before the walk is back.
        const double each = 0.45;
        double contact = Convert.ToDouble(WornStats.Call(s, "PlayerContact", WornStats.Call(s, "PlayerEffectId", arrow), arrow, each, InstanceSessionPoe2.SpellReleasePoint, null));
        var held = pace;
        for (int k = 1; k < 8; k++) held = Poe2ActionPace.Action(held, 1 + k * each, 1 + k * each + contact, 1 + (k + 1) * each,
            Poe2SkillRecordStats.PaceChangeWith(Of(Poe2SkillRecordStats.PaceChange), Of(Poe2SkillRecordStats.PacePenalty)), Of(Poe2SkillRecordStats.PaceAcceleration), Of(Poe2SkillRecordStats.PaceLocked));
        Note($"contact after {contact:0.000} of {each} s; held, a shot is worth {held.Seconds(1 + 6 * each, 1 + 7 * each):0.000} s of free walking");
        double middle = pace.Seconds(1.15, 1.35) / 0.2;
        Assert.True(middle is > 0.42 and < 0.54, seen);
        Assert.True(Math.Abs(pace.Seconds(1, 1.5) - 18.4 / 53.6) < 0.05, seen);
    }

    static InstanceSessionPoe2 Settled(InstanceSessionPoe2 s)
    {
        s.PlayerClips = PresetWorldPoe2.Clips;
        (s.CombatRules, s.StunBar, s.GroundEffectsEnabled) = (true, true, true);
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        return s;
    }
}
