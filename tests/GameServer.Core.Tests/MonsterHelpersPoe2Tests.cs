using System.Buffers.Binary;
using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The invisible helpers of rare monsters' modifiers (InstanceSessionPoe2.MonsterHelpers.cs): the beacons, with the real data.</summary>
[Collection(SharedState.Name)]
public sealed class MonsterHelpersPoe2Tests : IDisposable
{
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras, _on = Poe2ModHelper.Enabled, _all = Poe2ModHelper.All;
    public MonsterHelpersPoe2Tests() => (MonsterObjectPoe2.AllowNoDataExtras, Poe2ModHelper.Enabled, Poe2ModHelper.All) = (true, true, true);
    public void Dispose() => (MonsterObjectPoe2.AllowNoDataExtras, Poe2ModHelper.Enabled, Poe2ModHelper.All) = (_extras, _on, _all);

    const string Body = "Metadata/Monsters/Werewolves/WerewolfProwler1";
    const string Flame = "MonsterFlameBeacons1", Frost = "MonsterFrostBeacons1", Lightning = "MonsterLightningBeacons1";
    const string Storms = "MonsterLightningStorms1", Exploder = "MonsterCorpseExploder1", Immune = "MonsterImmuneAura1", ImmuneHeals = "MonsterImmuneAura2", Nova = "MonsterHealingNova1", Mirage = "MonsterLightningMirage1", Mirage2 = "MonsterLightningMirage2", Siphon = "MonsterManaSiphonAura1";
    const string Plants = "MonsterVolatilePlants1", Volatile = "Metadata/Monsters/MonsterMods/VolatilePlantsVolatile";
    const double Cooldown = 8;
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Varieties = new(() => Poe2Monsters.Load(PresetWorldPoe2.Table("monster-varieties.json")));
    static readonly Lazy<Poe2MonsterSkills> Kits = new(() => Poe2MonsterSkills.Load(PresetWorldPoe2.Table("monster-skills.json")));
    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Load(PresetWorldPoe2.Table("animation-clips.json")));
    static readonly Lazy<Poe2MonsterRarity.Table> Mods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));
    static readonly Poe2Monsters.LevelStats Level = new(30, 100_000, 100, 10, 1000, 10, 10);
    static bool Ready => SkillsWestWorldPoe2.Ready;

    static object State(InstanceSessionPoe2 s, int i) => ((IList)s.GetType().GetField("_monsterStates", Any)!.GetValue(s)!)[i]!;
    static void Hold(InstanceSessionPoe2 s, int i, double until) => State(s, i).GetType().GetField("NextDecision", Any)!.SetValue(State(s, i), until);
    static FieldInfo PlayerLife => typeof(InstanceSessionPoe2).GetField("_playerLife", Any)!;
    static int Life(InstanceSessionPoe2 s) => (int)PlayerLife.GetValue(s)!;

    static Poe2Monster Rare(int x, int y, params string[] mods)
    {
        var variety = Varieties.Value[Body];
        Poe2MonsterRarity.Mod[] affixes = [.. mods.Select(id => Mods.Value.Affixes.First(m => m.Id == id))];
        var rolled = new Poe2MonsterRarity.Rolled(MonsterRarity.Rare, [], [], affixes.SelectMany(a => a.Stats).GroupBy(x => x.Stat).ToDictionary(g => g.Key, g => g.Sum(x => x.Min))) { Affixes = affixes };
        return new Poe2Monster(Body, variety.Row, 30, new MonsterObjectPoe2(x, y, 100_000, variety.Components), variety, Level,
            Poe2Monsters.AttackOf(variety, Level), Poe2Monsters.RangedOf(variety, Level))
            { Rolled = rolled, Helpers = Poe2ModHelper.Of(rolled, 30, Varieties.Value, Kits.Value) };
    }

    static InstanceSessionPoe2 World(params Poe2Monster[] monsters) => World(1, monsters);
    static InstanceSessionPoe2 World(int seed, params Poe2Monster[] monsters)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 232, GridY: 200, Life: 1_000_000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: monsters, random: new Random(seed)) { HitTypes = HitTypes.Value, AnimationClips = Clips.Value, MonsterSkillsEnabled = true };
        s.WalkArea = new Poe2Pathfinder.Area(600, 600, (_, _) => 255);
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        for (int i = 0; i < monsters.Length; i++) Hold(s, i, 0.1);     // without the wait after an arrival (ArrivalSeconds)
        return s;
    }

    // Each rare notices the player at its first decision and does nothing by itself after it.
    static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 s, double from, double until, int monsters = 1)
    {
        var sent = new List<(double, byte[])>();
        for (double t = from; t < until; t += 1 / 30.0)
        {
            foreach (var m in s.Tick(t)) sent.Add((t, m));
            for (int i = 0; i < monsters; i++) if ((bool)State(s, i).GetType().GetField("Aggro", Any)!.GetValue(State(s, i))!) Hold(s, i, 1000);
        }
        return sent;
    }

    static readonly byte[] TriggeredId = InstanceSkillsPoe2.TriggeredAction(1, 1, 1, 0, 0)[..2], StartedId = InstanceSkillsPoe2.ActionStarted(1, 0, 0, 0, 0, 1, 0)[..2],
        RemoveId = InstanceProtocolPoe2.RemoveObject(1)[..2];
    static List<(double At, uint Who)> Of(IEnumerable<(double At, byte[] Message)> sent, byte[] id) =>
        [.. sent.Where(x => x.Message.AsSpan(0, 2).SequenceEqual(id)).Select(x => (x.At, BinaryPrimitives.ReadUInt32BigEndian(x.Message.AsSpan(2))))];
    static uint HelperOf(InstanceSessionPoe2 s, int rare, int k = 0)
    {
        var helpers = (Array)((IDictionary)s.GetType().GetField("_modHelpers", Any)!.GetValue(s)!)[rare]!;
        return (uint)helpers.GetValue(k)!.GetType().GetField("Id", Any)!.GetValue(helpers.GetValue(k))!;
    }

    [Fact]
    public void The_beacons_come_from_the_game_data()
    {
        if (!Ready) return;
        foreach (var (mod, crossed) in new[] { (Flame, "Fire"), (Frost, "Cold"), (Lightning, "Lightning") })
        {
            var b = Assert.Single(Rare(0, 0, mod).Helpers).Fires!;
            var strike = b.Strike!;
            Assert.Equal(Cooldown, b.CooldownSeconds);
            Assert.Equal((4, 500, 25, 40), (b.Trigger.Waves, b.Trigger.DurationMs, b.Trigger.Outer, b.Trigger.Inner));
            Assert.Equal(20, strike.Shape.Data.Radius);
            Assert.NotNull(strike.BeamId);
            Assert.Equal($"GSMonsterModsOnDeath{crossed}Explosion", strike.Blast);
            Assert.True(strike.Damage.Max > strike.Damage.Min && strike.Damage.Min > 0);
        }
        bool Rolls(string id) => Poe2MonsterRarity.CanRoll(Mods.Value.Affixes.First(m => m.Id == id), full: true);
        Assert.True(Rolls(Flame) && Rolls(Frost) && Rolls(Lightning));
        Assert.True(Rolls(Storms) && Rolls(Plants) && Rolls(Exploder) && Rolls(Immune) && Rolls(ImmuneHeals) && Rolls(Nova));
        Assert.False(Rolls("MonsterFlamewaller1"));       // its helper is not built
        Poe2ModHelper.Enabled = false;
        Assert.Empty(Rare(0, 0, Flame, Storms, Plants, Exploder, Immune, ImmuneHeals, Nova).Helpers);
        Assert.False(Rolls(Storms) || Rolls(Plants) || Rolls(Exploder) || Rolls(Immune) || Rolls(ImmuneHeals) || Rolls(Flame) || Rolls(Frost) || Rolls(Lightning));
        Assert.True(Rolls(Nova));      // the rare casts it himself then (InstanceSessionPoe2.MonsterRecovery.cs)
    }

    // Without a value only the kinds the real client was seen drawing come; 1 (or all) brings the others too.
    [Fact]
    public void Only_the_helpers_seen_in_the_client_act_unless_all_are_asked_for()
    {
        if (!Ready) return;
        string[] unseen = [Exploder, Mirage, Mirage2, Siphon, Flame, "MonsterVolatilePlants2", Immune];
        string[] Rolling() => [.. Mods.Value.Affixes.Where(m => Poe2ModHelper.Built.Contains(m.Id) && Poe2MonsterRarity.CanRoll(m, full: false)).Select(m => m.Id).Distinct().Order()];
        Assert.Equal(Poe2ModHelper.Built.Order(), Rolling());
        Assert.Single(Rare(0, 0, Exploder).Helpers);
        Poe2ModHelper.All = false;
        Assert.Equal(Poe2ModHelper.Built.Except(unseen).Order(), Rolling());
        Assert.Empty(Rare(0, 0, unseen).Helpers);
        Assert.Equal(3, Rare(0, 0, Lightning, Storms, ImmuneHeals).Helpers.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Eight_seconds_after_the_rare_noticed_the_player_four_beams_and_four_blasts(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var s = World(Rare(200, 200, Flame));
        var sent = Run(s, 0.1, 1);
        Assert.Equal(on ? 1 : 0, s.ModHelperCount);
        if (!on)
        {
            Assert.Empty(Of(Run(s, 1, 12), TriggeredId));
            return;
        }
        uint helper = HelperOf(s, 0);
        sent.AddRange(Run(s, 1, 12));
        double fired = Assert.Single(Of(sent, StartedId), x => x.Who == helper).At;
        Assert.InRange(fired, Cooldown, Cooldown + 0.5);
        var points = Of(sent, TriggeredId).Where(x => x.Who == helper).Select(x => x.At).ToList();
        Assert.Equal(8, points.Count);
        // Four beams within half a second, each blast 954 ms after its beam.
        Assert.InRange(points[3] - points[0], 0.3, 0.45);
        for (int k = 0; k < 4; k++) Assert.InRange(points[4 + k] - points[k], 0.92, 1.02);
    }

    // Out of her sight (InstanceSessionPoe2.Sight.cs) a rare's helpers go with it and do nothing; back in sight and after her it has them again.
    [Fact]
    public void Out_of_sight_a_rares_helpers_go_with_it_and_come_again_with_it()
    {
        if (!Ready) return;
        var s = World(Rare(200, 200, Flame));
        s.SightRange = true;
        Run(s, 0.1, 1);
        uint helper = HelperOf(s, 0);
        Assert.True(s.Arrange("tp", 1, "560", "560").Result.Ok);
        Hold(s, 0, 1);
        var away = Run(s, 1.01, 20);
        Assert.True(s.OutOfSight(0));
        Assert.Contains(Of(away, RemoveId), x => x.Who == helper);
        Assert.Equal(0, s.ModHelperCount);
        Assert.Empty(Of(away, TriggeredId));
        Assert.True(s.Arrange("tp", 20, "232", "200").Result.Ok);
        Hold(s, 0, 20);
        // It is made again at the end of the first beat and decides at the next; Run would hold it before that.
        s.Tick(20.01);
        s.Tick(20.05);
        var back = Run(s, 20.1, 32);
        Assert.Equal(1, s.ModHelperCount);
        Assert.Equal(8, Of(back, TriggeredId).Count(x => x.Who == HelperOf(s, 0)));
    }

    // Only the rare is in her sight: the ally out of it, though within the wave, keeps the life it had, the near one is healed.
    [Fact]
    public void A_healing_nova_leaves_out_an_ally_that_is_out_of_sight()
    {
        if (!Ready) return;
        Poe2Monster Still(int x) => Rare(x, 200, Nova) with { Attack = null, Ranged = null, Rolled = null, Helpers = [] };
        var s = World(Rare(219, 200, Nova), Still(210), Still(235));
        s.SightRange = true;
        for (int k = 1; k <= 2; k++) Hold(s, k, 1000);
        s.CombatRules = true;
        for (int k = 1; k <= 2; k++) _ = s.DamageMonsterQuietly(k, 60_000, 0).Count();
        Run(s, 0.05, 0.1);
        ((Array)s.GetType().GetField("_onClient", Any)!.GetValue(s)!).SetValue(Enum.ToObject(s.GetType().GetNestedType("OnClient", Any)!, 2), 1);   // Away
        int[] low = [s.MonsterLife(1), s.MonsterLife(2)];
        Run(s, 0.1, 15);
        Assert.Equal(low[0], s.MonsterLife(1));
        Assert.True(s.MonsterLife(2) > low[1]);
    }

    // Lightning Storms: every 3.25 s five strikes over a second, 3 to 28 cells round where the player was, the first a second after the
    // cast's contact; no beam. Each strike is 10 cells wide, so a player who stands still is hit now and then.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Lightning_storms_strike_round_the_player(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var rare = Rare(200, 200, Storms);
        var s = World(rare);
        int before = Life(s), least = before;
        var sent = Run(s, 0.1, 1);
        if (on)
        {
            var b = Assert.Single(rare.Helpers).Fires!;
            Assert.Null(b.Strike!.BeamId);
            Assert.Equal((3.25, 5, 1000, 1000, 28, 3, 10), (b.CooldownSeconds, b.Trigger.Waves, b.Trigger.DurationMs, b.Trigger.DelayMs, b.Trigger.Outer, b.Trigger.Inner, b.Strike.Shape.Data.Radius));
            uint helper = HelperOf(s, 0);
            sent.AddRange(Run(s, 1, 6.5));
            double fired = Of(sent, StartedId).First(x => x.Who == helper).At;
            Assert.InRange(fired, 3.25, 3.75);
            var strikes = sent.Where(x => x.Message.AsSpan(0, 2).SequenceEqual(TriggeredId) && BinaryPrimitives.ReadUInt32BigEndian(x.Message.AsSpan(2)) == helper).ToList();
            Assert.Equal(5, strikes.Count);
            Assert.InRange(strikes[0].At - fired, 1, 2);
            Assert.InRange(strikes[4].At - strikes[0].At, 0.75, 0.85);
        }
        for (double t = 6.5; t < 60; t += 0.5) { Run(s, t, t + 0.5); least = Math.Min(least, Life(s)); }
        Assert.Equal(on, least < before);
    }

    static Poe2Monster KeptBack()
    {
        var v = Varieties.Value[Volatile];
        return Kits.Value.Equip(new Poe2Monster(Volatile, v.Row, 30, new MonsterObjectPoe2(200, 200, 500, v.Components), v, Level,
            Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level)))! with { Dormant = true };
    }
    static int Alive(InstanceSessionPoe2 s) => Enumerable.Range(1, 4).Count(k => s.MonsterLife(k) > 0);

    // Volatile Plants: every 10 s two roots, each of which becomes a volatile after its clip of 4 s; it goes to the player, explodes
    // and is gone. The four kept for a rare go again and again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Volatile_plants_grow_come_and_explode(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var rare = Rare(200, 200, Plants);
        var s = World([rare, KeptBack(), KeptBack(), KeptBack(), KeptBack()]);
        int before = Life(s);
        var sent = Run(s, 0.1, 13.5);
        Assert.Equal(0, Alive(s));
        Assert.Equal(before, Life(s));
        if (on)
        {
            var b = Assert.Single(rare.Helpers).Fires!;
            Assert.Null(b.Strike);
            Assert.Equal((10.0, 2, Volatile, 4000), (b.CooldownSeconds, b.Trigger.Waves, b.Plant!.Variety, b.Plant.Object.Objects[0].ClipMs));
            uint helper = HelperOf(s, 0);
            Assert.InRange(Assert.Single(Of(sent, StartedId), x => x.Who == helper).At, 10, 10.5);
        }
        // Its explosion is all it has: no swing beside it.
        var volatile_ = KeptBack();
        Assert.Null(volatile_.Attack);
        var explosion = Assert.Single(volatile_.Kit!.Moves);
        Assert.True(explosion.EndsIt);
        Assert.Equal(6, explosion.MaxCells);
        int most = 0, explosions = 0;
        for (double t = 13.5; t < 60; t += 1 / 30.0)
        {
            int was = Alive(s);
            sent.AddRange(Run(s, t, t + 0.001));
            most = Math.Max(most, Alive(s));
            explosions += Math.Max(0, was - Alive(s));
        }
        Assert.Equal(on, Life(s) < before);
        if (!on) { Assert.Equal(0, most); return; }
        Assert.InRange(explosions, 6, 10);
        Assert.InRange(most, 1, 4);
        Assert.NotEmpty(Of(sent, RemoveId));        // a dead one leaves before it goes again
    }

    [Fact]
    public void A_volatile_the_player_kills_gives_nothing_and_goes_again()
    {
        if (!Ready) return;
        var s = World([Rare(200, 200, Plants), KeptBack(), KeptBack()]);
        double t = 0.1;
        for (; t < 30 && s.MonsterLife(1) <= 0; t += 1 / 30.0) Run(s, t, t + 0.001);
        Assert.True(s.MonsterLife(1) > 0);
        long experience = s.Experience;
        _ = s.DamageMonsterQuietly(1, s.MonsterLife(1), t).Count();
        Assert.Equal(experience, s.Experience);
        for (; t < 60 && s.MonsterLife(1) <= 0; t += 1 / 30.0) Run(s, t, t + 0.001);
        Assert.True(s.MonsterLife(1) > 0);
    }

    // Two corpses 5 and 7 cells from the player, where the death clip carried them (250 units back, 23 cells): one use each, 0.6 s apart, and each explodes once, a second after its use.
    [Theory]
    [InlineData(true, true, false, 2)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, false, false, 0)]        // they are alive
    [InlineData(true, true, true, 0)]          // the rare dies while they burn
    public void The_corpses_near_the_player_explode(bool on, bool dead, bool rareDies, int blasts)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var rare = Rare(200, 200, Exploder);
        if (on)
        {
            var b = Assert.Single(rare.Helpers).Bursts!;
            Assert.Equal((0.6, new CorpseBlast(1, 24, 16, 1, 0)), (b.CooldownSeconds, b.Corpses!));
        }
        Poe2Monster Still(int x) => Rare(x, 177) with { Attack = null, Ranged = null, Rolled = null };
        var s = World(rare, Still(227), Still(225));
        Hold(s, 1, 1000);
        Hold(s, 2, 1000);
        if (dead) for (int k = 1; k <= 2; k++) _ = s.DamageMonsterQuietly(k, s.MonsterLife(k), 0).Count();
        var sent = new List<(double At, byte[] Message)>();
        int hurt = 0;
        for (double t = 0.1; t < 6; t += 1 / 30.0)
        {
            int was = Life(s);
            sent.AddRange(Run(s, t, t + 0.001));
            if (Life(s) < was) hurt++;
            if (rareDies && s.ModHelperCount > 0 && Of(sent, StartedId).Any(x => x.Who == HelperOf(s, 0))) _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), t).Count();
        }
        Assert.Equal(blasts, hurt);
        if (rareDies) Assert.Equal(0, s.ModHelperCount);
        else if (on) Assert.Equal(blasts, Of(sent, StartedId).Count(x => x.Who == HelperOf(s, 0)));       // no use without a corpse
    }

    // Every 8 s the rare's allies within 50 cells take no damage for 4.9 s; the rare itself and one 60 cells away do.
    [Theory]
    [InlineData(true, Immune)]
    [InlineData(true, ImmuneHeals)]
    [InlineData(false, Immune)]
    public void The_allies_of_the_rare_take_no_damage_for_a_while(bool on, string mod)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        Poe2Monster Still(int y) => Rare(200, y) with { Attack = null, Ranged = null, Rolled = null };
        var s = World(Rare(200, 200, mod), Still(240), Still(260));
        Hold(s, 1, 1000);
        Hold(s, 2, 1000);
        int Hurt(int i, double t) { int was = s.MonsterLife(i); _ = s.DamageMonsterQuietly(i, 1000, t).Count(); return was - s.MonsterLife(i); }
        Assert.Equal(1000, Hurt(1, 0));
        _ = s.DamageMonsterQuietly(1, 50_000, 0).Count();
        int low = s.MonsterLife(1);
        double from = -1, to = -1;
        for (double t = 0.1; t < 16; t += 1 / 30.0)
        {
            _ = Run(s, t, t + 0.001);
            bool immune = s.MonsterImmune(1, t);
            if (immune && from < 0) { from = t; Assert.Equal((0, 1000, 1000), (Hurt(1, t), Hurt(0, t), Hurt(2, t))); }
            if (!immune && from >= 0 && to < 0) { to = t; break; }
        }
        if (!on) { Assert.Equal(-1, from); return; }
        Assert.InRange(from, 8, 9.5);
        Assert.InRange(to - from, 4.85, 4.95);
        // 2000% of its life a minute for 4 s: more than it lacks.
        Assert.Equal(mod == ImmuneHeals ? 100_000 : low, s.MonsterLife(1));
        Assert.Equal(1000, Hurt(1, to));
    }

    // The wave reaches 50 cells in 0.55 s: the near ally before the far one, never the rare or one 60 cells away; the player, 13 cells
    // away, recovers 60% less for 4 s.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_healing_nova_heals_the_allies_and_slows_the_players_recovery(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        Poe2Monster Still(int y, MonsterRarity rarity = MonsterRarity.Normal)
        {
            var m = Rare(219, y) with { Attack = null, Ranged = null, Rolled = null };
            return m with { Object = m.Object with { Rarity = rarity } };
        }
        var s = World(Rare(219, 200, Nova), Still(210), Still(245), Still(260), Still(190, MonsterRarity.Unique));
        for (int k = 1; k <= 4; k++) Hold(s, k, 1000);
        s.CombatRules = true;
        for (int k = 0; k <= 4; k++) _ = s.DamageMonsterQuietly(k, 60_000, 0).Count();
        int[] low = [.. Enumerable.Range(0, 5).Select(s.MonsterLife)];
        double near = -1, far = -1, slowed = -1, over = -1, recharge = 0;
        double Recharge(double t) => (double)typeof(InstanceSessionPoe2).GetMethod("RechargeFactor", Any)!.Invoke(s, [t])!;
        double before = Recharge(0.1);
        for (double t = 0.1; t < 15; t += 1 / 30.0)
        {
            _ = Run(s, t, t + 0.001);
            if (near < 0 && s.HasBuff(s.MonsterId(1), Poe2ModHelper.RegenBuff, t)) near = t;
            if (far < 0 && s.HasBuff(s.MonsterId(2), Poe2ModHelper.RegenBuff, t)) far = t;
            int rate = s.CombatStats(t).GetValueOrDefault("life_recovery_rate_+%");
            if (slowed < 0 && rate == -60) (slowed, recharge) = (t, Recharge(t));
            if (slowed >= 0 && over < 0 && rate == 0) over = t;
        }
        int[] gained = [.. Enumerable.Range(0, 5).Select(k => s.MonsterLife(k) - low[k])];
        if (!on) { Assert.Equal((-1.0, -1.0, 0), (near, slowed, gained.Sum())); return; }
        Assert.Equal((219, 200), s.MonsterCell(0, near));       // it stood, so the ways below hold
        Assert.InRange(near, 8, 9.5);
        Assert.InRange(far - near, 0.3, 0.45);                  // 35 cells at 91 a second
        Assert.InRange(slowed - near, 0, 0.1);                 // 3 cells further than the near ally
        Assert.InRange(over - slowed, 3.9, 4.6);
        Assert.Equal((before * 0.4, before), (recharge, Recharge(14.9)));
        // 330% of 100 000 a minute for 4 s, a unique's 300% for 2 s, in whole steps.
        Assert.Equal((0, 22_000, 22_000, 0, 10_000), (gained[0], gained[1], gained[2], gained[3], gained[4]));
    }

    // One buff, one regeneration: put on again a moment after it ran out it heals as one does, and what puts it on last sets how fast.
    // Of 100 000 life a half-second step of 600% a minute is 5000, of 330% 2750, of 1000% 8333.
    [Theory]
    [InlineData(600, 600, 4.1, 16 * 5000)]
    [InlineData(330, 1000, 1.0, 2 * 2750 + 8 * 8333)]
    [InlineData(1000, 330, 1.0, 2 * 8333 + 8 * 2750)]
    public void A_regeneration_put_on_again_runs_once_and_at_its_own_rate(int first, int second, double after, int gained)
    {
        if (!Ready) return;
        var s = World(Rare(219, 200) with { Attack = null, Ranged = null, Rolled = null });
        Hold(s, 0, 1000);
        _ = s.DamageMonsterQuietly(0, 95_000, 0).Count();
        int low = s.MonsterLife(0);
        void Regains(int percent, double t) => typeof(InstanceSessionPoe2).GetMethod("MonsterRegains", Any)!.Invoke(s, [0, percent, 4.0, s.MonsterId(0), t]);
        Regains(first, 1);
        for (double t = 1; t < 1 + after - 0.001; t += 0.01) s.Tick(t);
        Regains(second, 1 + after);
        for (double t = 1 + after; t < 12; t += 0.01) s.Tick(t);
        Assert.Equal(gained, s.MonsterLife(0) - low);
    }

    // Clone.ot's Stats have enable_weapon_sets: the client reads the weapon set in use, two more lists of the same stats and three more pairs
    // of Life (0x14256b9d0, 0x1421edba0), as a player's. A table without the key gives no clone at all.
    [Fact]
    public void A_clones_object_has_the_weapon_sets_stats_and_life()
    {
        var clone = new Poe2Monsters.Variety("Metadata/Monsters/Clone/MonkLightningClone__", 1, [.. MonsterObjectPoe2.BaseComponents, "DiesAfterTime", "PlayerClass"], WeaponSets: true);
        var plain = clone with { WeaponSets = false };
        byte[] Blob(Poe2Monsters.Variety v) => Assert.Single(Poe2Monsters.InArea([new(v.Id, null, null, 100, 100, 0)], new Dictionary<string, Poe2Monsters.Variety> { [v.Id] = v },
            30, [.. Enumerable.Repeat(Level, 30)], [])).Object.Blob();
        byte[] stats = new BlobWriter().Stats([(Poe2CharacterStats.MaximumLife, (int)Poe2Monsters.Life(clone, Level))]).ToArray();
        byte[] longer = Blob(clone), shorter = Blob(plain);
        Assert.Equal(shorter.Length + 5 + 1 + 2 * (1 + stats.Length) + 3 * 6, longer.Length);
        int at = shorter.AsSpan().IndexOf(stats) + stats.Length;
        Assert.Equal(shorter[..at], longer[..at]);
        Assert.Equal([0, 0, 0, 0, 0, 2, 0x40, .. stats, 0x41, .. stats, 0, 0, 0, 0, 0, 0], longer[at..(at + 6 + 2 * (1 + stats.Length) + 6)]);
        Assert.Equal(clone.Id, Poe2ModHelper.CloneVariety("Monk", new Dictionary<string, Poe2Monsters.Variety> { [clone.Id] = clone }));
        Assert.Null(Poe2ModHelper.CloneVariety("Monk", new Dictionary<string, Poe2Monsters.Variety> { [clone.Id] = plain }));
    }

    // The last byte of Life (1.0.1: 0x1421fa3f0) says whether the client may use the body: with 0 it drops Raise Zombie and Profane Ritual.
    [Fact]
    public void A_monsters_life_says_whether_its_corpse_can_be_used()
    {
        var goblin = new Poe2Monsters.Variety("Metadata/Monsters/Goblin", 1, MonsterObjectPoe2.BaseComponents);
        MonsterObjectPoe2 Made(Poe2Monsters.Variety v) => Assert.Single(Poe2Monsters.InArea([new(v.Id, null, null, 100, 100, 0)],
            new Dictionary<string, Poe2Monsters.Variety> { [v.Id] = v }, 30, [.. Enumerable.Repeat(Level, 30)], [])).Object;
        var usable = Made(goblin);
        byte[] none = Made(goblin with { CorpseUnusable = true }).Blob(), own = usable.Blob();
        int at = Enumerable.Range(0, own.Length).Single(k => own[k] != none[k]);
        Assert.Equal((1, 0), (own[at], none[at]));
        Assert.Equal(3, Made(goblin with { CorpseStays = true }).Blob()[at]);
        // No slain ally's, and no unique monster's (its rarity stands in front, so the byte is counted from the end).
        Assert.Equal(0, (usable with { Team = InstanceSessionPoe2.MinionTeam }).Blob()[at]);
        Assert.Equal(0, (usable with { Rarity = MonsterRarity.Unique }).Blob()[^(own.Length - at)]);
    }

    static Poe2Monster KeptClone(string id, string skill)
    {
        var v = Varieties.Value[id];
        return Kits.Value.Equip(new Poe2Monster(id, v.Row, 30, new MonsterObjectPoe2(200, 200, 500, v.Components), v, Level,
            Poe2Monsters.AttackOf(v, Level), Poe2Monsters.RangedOf(v, Level)), ends: skill)! with { Dormant = true };
    }

    // Clone.ot's Stats have immune_to_auras_from_other_entities: the rare's speed aura is on the ally beside it and not on the clone, which
    // comes beside the rare. The look at the auras after the hit has nothing new to tell the client.
    [Fact]
    public void A_rares_aura_leaves_its_lightning_mirage_out()
    {
        if (!Ready || !Varieties.Value.Keys.Any(k => k.StartsWith("Metadata/Monsters/Clone/", StringComparison.Ordinal))) return;
        string id = Poe2ModHelper.CloneVariety("Ranger", Varieties.Value)!;
        Assert.True(id is not null, "the clones have no weaponSets (rerun scripts/re/poe2/monster_varieties.py)");
        var rare = Rare(219, 200, Mirage, "MonsterIncreasedSpeedAura1");       // so near that it stands
        var s = World(rare with { Attack = rare.Attack! with { MaximumDamage = 0, MinimumDamage = 0 } },
            Rare(219, 205) with { Attack = null, Ranged = null, Rolled = null }, KeptClone(id, "GSMonsterModLightningMirageAOE"));
        Hold(s, 1, 1000);
        _ = Run(s, 0.1, 2);
        Assert.Equal(["monster_mod_speed"], s.MonsterAuras(1));
        Assert.Equal((1.25, 1.25), (s.MonsterAttackSpeed(1, spell: true), s.MonsterMoveSpeed(1, 2)));
        Assert.Equal((1, 0), (s.ModHelperCount, s.MonsterLife(2)));
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 0, 1, 2.0, 0, false, true, false, false)!).Count();
        Assert.True(s.MonsterLife(2) > 0);
        var (at, stands) = (s.MonsterCell(0, 2), s.MonsterCell(2, 2));
        Assert.True(Math.Max(Math.Abs(at.X - stands.X), Math.Abs(at.Y - stands.Y)) < InstanceSessionPoe2.AreaCells(50) / 2, $"{at} {stands}");      // well within the aura's 50
        Assert.Empty(s.RefreshMonsterAuras(2));
        Assert.Empty(s.MonsterAuras(2));
        Assert.Equal((1.0, 1.0), (s.MonsterAttackSpeed(2, spell: true), s.MonsterMoveSpeed(2, 2)));
        Assert.Equal(["monster_mod_speed"], s.MonsterAuras(1));
    }

    // A hit brings a clone of the player's class, at most one each 2 s; it goes to the player, casts its circle of 16 cells once and is
    // gone. Nothing hurts it.
    [Theory]
    [InlineData(true, Mirage, "GSMonsterModLightningMirageAOE")]
    [InlineData(true, Mirage2, "GSMonsterModLightningMirageAOE2")]
    [InlineData(false, Mirage, "GSMonsterModLightningMirageAOE")]
    public void A_hit_brings_a_lightning_mirage(bool on, string mod, string skill)
    {
        if (!Ready || !Varieties.Value.Keys.Any(k => k.StartsWith("Metadata/Monsters/Clone/", StringComparison.Ordinal))) return;
        string id = Poe2ModHelper.CloneVariety("Ranger", Varieties.Value)!;
        Assert.True(id is not null, "the clones have no weaponSets (rerun scripts/re/poe2/monster_varieties.py)");
        Poe2ModHelper.Enabled = on;
        Assert.EndsWith("MonkLightningClone__", Poe2ModHelper.CloneVariety("Monk", Varieties.Value));
        Assert.Null(Poe2ModHelper.CloneVariety("Scion", Varieties.Value));
        Poe2Monster Clone() => KeptClone(id, skill);
        var only = Assert.Single(Clone().Kit!.Moves);
        Assert.Equal((skill, true), (only.Effect, only.EndsIt));
        Assert.Null(Clone().Attack);
        var rare = Rare(140, 200, mod) with { Attack = Rare(0, 0).Attack! with { MaximumDamage = 0, MinimumDamage = 0 } };
        var s = World(rare, Clone(), Clone(), Clone(), Clone());
        Assert.Equal(on ? 3 : 0, rare.Helpers.Sum(h => h.Clones!.Most));
        int before = Life(s), most = 0;
        var born = new List<double>();
        var ended = new List<double>();
        for (double t = 0.1; t < 24; t += 1 / 30.0)
        {
            int was = Alive(s);
            _ = Run(s, t, t + 0.001);
            ended.AddRange(Enumerable.Repeat(t, Math.Max(0, was - Alive(s))));
            was = Alive(s);
            if (t < 2) _ = s.DamageMonsterQuietly(0, 1, t).Count();            // damage over time is no hit
            else if (t < 14) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 0, 1, t, 0, false, true, false, false)!).Count();
            if (Alive(s) > was) born.Add(t);
            for (int k = 1; k <= 4; k++)
                if (s.MonsterLife(k) is > 0 and var life) { _ = s.DamageMonsterQuietly(k, 100_000, t).Count(); Assert.Equal(life, s.MonsterLife(k)); }
            most = Math.Max(most, Alive(s));
        }
        Assert.Equal(on, Life(s) < before);
        if (!on) { Assert.Empty(born); return; }
        Assert.InRange(born[0], 2, 2.1);
        Assert.All(born.Zip(born.Skip(1)), p => Assert.True(p.Second - p.First >= 2 - 1e-6));
        Assert.InRange(born.Count, 5, 6);
        Assert.Equal(born.Count, ended.Count);
        Assert.InRange(most, 1, 3);
        Assert.All(born.Zip(ended), p => Assert.InRange(p.Second - p.First, 0.3, 6.1));
        Assert.Equal(0, Alive(s));
    }

    // The ring goes with its rare: it comes over the player (28 to 38 cells), takes 40% of his mana a second, hurts him and lets him recover
    // none, until he stands in its hole.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mana_siphons_ring_drains_who_stands_in_it(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var rare = Rare(140, 200, Siphon);
        rare = rare with { Attack = rare.Attack! with { MaximumDamage = 0, MinimumDamage = 0 } };
        var s = World(rare);
        FieldInfo mana = typeof(InstanceSessionPoe2).GetField("_playerMana", Any)!, maximum = typeof(InstanceSessionPoe2).GetField("_maximumMana", Any)!;
        maximum.SetValue(s, 10_000);
        mana.SetValue(s, 10_000);
        int Mana() => (int)mana.GetValue(s)!;
        double from = -1, until = -1;
        int life = Life(s), lifeAtEnd = 0, manaAtEnd = 0;
        for (double t = 0.1; t < 20; t += 1 / 30.0)
        {
            _ = Run(s, t, t + 0.001);
            double away = 232 - s.MonsterCell(0, t).X;
            bool drained = s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, Poe2ModHelper.RingPart.Buff, t);
            if (drained) Assert.InRange(away, 25, 41);          // the server looks every 0.1 s
            else if (on) Assert.False(away is > 31 and < 35);
            if (drained && from < 0) from = t;
            if (!drained && from >= 0 && until < 0) (until, manaAtEnd, lifeAtEnd) = (t, Mana(), Life(s));
        }
        if (!on) { Assert.Equal((-1.0, life, 10_000), (from, Life(s), Mana())); return; }
        Assert.True(from > 0 && until > from);
        Assert.InRange(10_000 - manaAtEnd, 4_000 * (until - from - 0.15), 4_000 * (until - from + 0.15));
        Assert.InRange(life - lifeAtEnd, 1, life / 10);
        Assert.Equal(lifeAtEnd, Life(s));                       // nothing more in the hole
        Assert.True(Mana() > manaAtEnd);                        // and his mana comes back
    }

    // The client's script puts the ring on the helper's owner (ManaSiphonerDaemon.ot: owner.AddEffectPack( manaRing.epk )).
    [Fact]
    public void A_mana_siphons_helper_belongs_to_its_rare_so_that_the_ring_is_drawn()
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = true;
        var s = World(Rare(140, 200, Siphon));
        var sent = Run(s, 0.1, 1);
        uint helper = HelperOf(s, 0);
        byte[] create = InstanceProtocolPoe2.CreateObject(1, 1, [])[..2], owner = new byte[11];
        var message = Assert.Single(sent, x => x.Message.AsSpan(0, 2).SequenceEqual(create) && BinaryPrimitives.ReadUInt32BigEndian(x.Message.AsSpan(2)) == helper).Message;
        BinaryPrimitives.WriteUInt32LittleEndian(owner, MonsterObjectPoe2.OwnerKey);
        (owner[5], owner[6]) = (1, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(owner.AsSpan(7), s.MonsterId(0));
        Assert.True(message.AsSpan().IndexOf(owner) >= 0, Convert.ToHexString(message));
        Assert.Equal([1, 0, 1, 0x02, 0], message[^5..]);        // its state donut is 1
    }

    // It ends with the rare, with him standing in it, and mana from elsewhere does not come while it lasts.
    [Fact]
    public void A_mana_siphon_ends_with_its_rare()
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = true;
        var s = World(Rare(140, 200, Siphon));
        double t = 0.1;
        for (; t < 20 && !s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, Poe2ModHelper.RingPart.Buff, t); t += 1 / 30.0) _ = Run(s, t, t + 0.001);
        Assert.True(t < 20);
        object Recover() => typeof(InstanceSessionPoe2).GetMethod("RecoverPlayer", Any)!.Invoke(s, [InstanceCombatPoe2.ManaPool, 5.0, "test", null])!;
        typeof(InstanceSessionPoe2).GetField("_maximumMana", Any)!.SetValue(s, 1_000);
        typeof(InstanceSessionPoe2).GetField("_playerMana", Any)!.SetValue(s, 500);
        Assert.Empty((byte[][])Recover());
        _ = s.DamageMonsterQuietly(0, 10_000_000, t).Count();
        _ = Run(s, t, t + 0.2);
        Assert.False(s.HasBuff(InstanceSessionPoe2.DefaultPlayerId, Poe2ModHelper.RingPart.Buff, t + 0.2));
        Assert.NotEmpty((byte[][])Recover());
    }

    [Fact]
    public void The_immunity_ends_with_its_rare()
    {
        if (!Ready) return;
        var s = World(Rare(200, 200, Immune), Rare(200, 240) with { Attack = null, Ranged = null, Rolled = null });
        Hold(s, 1, 1000);
        double t = 0.1;
        for (; t < 12 && !s.MonsterImmune(1, t); t += 1 / 30.0) _ = Run(s, t, t + 0.001);
        Assert.True(s.MonsterImmune(1, t));
        _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), t).Count();
        Assert.False(s.MonsterImmune(1, t));
        _ = Run(s, t, t + 0.1);
        Assert.False(s.HasBuff(s.MonsterId(1), Poe2ModHelper.ImmuneBuff, t));
        int was = s.MonsterLife(1);
        _ = s.DamageMonsterQuietly(1, 1000, t).Count();
        Assert.Equal(was - 1000, s.MonsterLife(1));
    }

    // The player stands 32 cells from the rare, where some of the points fall within their 20 cells.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void They_hurt_the_player(bool on)
    {
        if (!Ready) return;
        Poe2ModHelper.Enabled = on;
        var s = World(Rare(200, 200, Flame));
        int before = Life(s), least = before;
        for (double t = 0.1; t < 60; t += 0.5) { Run(s, t, t + 0.5); least = Math.Min(least, Life(s)); }
        Assert.Equal(on, least < before);
    }

    [Fact]
    public void Two_rares_keep_to_their_own_moments()
    {
        if (!Ready) return;
        var s = World(Rare(200, 200, Flame), Rare(200, 210, Frost));
        Hold(s, 1, 2.5);
        var sent = Run(s, 0.1, 4, 2);
        uint first = HelperOf(s, 0), second = HelperOf(s, 1);
        sent.AddRange(Run(s, 4, 12, 2));
        var starts = Of(sent, StartedId);
        double a = starts.First(x => x.Who == first).At, b = starts.First(x => x.Who == second).At;
        Assert.InRange(b - a, 2, 2.6);
    }

    // The rare's death, the player's, the player out of its range: the helper goes, and nothing it had begun goes on.
    [Theory]
    [InlineData("rare")]
    [InlineData("player")]
    [InlineData("far")]
    [InlineData("area")]
    public void It_goes_with_what_it_belongs_to(string why)
    {
        if (!Ready) return;
        var s = World(Rare(200, 200, Flame, Frost, Lightning));
        Run(s, 0.1, 1);
        Assert.Equal(3, s.ModHelperCount);
        uint[] ids = [HelperOf(s, 0, 0), HelperOf(s, 0, 1), HelperOf(s, 0, 2)];
        var sent = Run(s, 1, 8.8);          // in the midst of the beams
        Assert.NotEmpty(Of(sent, TriggeredId));
        double t = 8.8;
        switch (why)
        {
            case "rare": _ = s.DamageMonsterQuietly(0, s.MonsterLife(0), t).Count(); break;
            case "player": PlayerLife.SetValue(s, 0); break;
            case "far":
                var walk = State(s, 0).GetType().GetField("Walk", Any)!.GetValue(State(s, 0))!;
                walk.GetType().GetMethod("Place", Any)!.Invoke(walk, [(500, 500), t]);
                Hold(s, 0, t);
                break;
            case "area": Assert.NotNull(s.LeaveFor(1)); break;
        }
        var after = Run(s, t, t + 5);
        Assert.DoesNotContain(Of(after, TriggeredId), x => ids.Contains(x.Who));
        if (why == "area")
        {
            Assert.Empty(after);        // the client drops the area's objects itself; the next entry is another session
            return;
        }
        Assert.Equal(0, s.ModHelperCount);
        Assert.Equal(ids.Order(), Of(after, RemoveId).Select(x => x.Who).Where(ids.Contains).Order());
    }

    // Measured by what it allocates, as KillHitchPoe2Tests does: twenty monsters, five of them rares with three helpers each.
    [Fact]
    public void They_do_not_make_a_packs_death_dear()
    {
        if (!Ready) return;
        long Dies(bool on, out long fires)
        {
            Poe2ModHelper.Enabled = on;
            long bytes = 0, most = 0;
            for (int round = 0; round < 2; round++)       // the second without what is made once
            {
                var s = World([.. Enumerable.Range(0, 20).Select(k => Rare(190 + k % 5 * 6, 190 + k / 5 * 6, k < 5 ? [Flame, Frost, Lightning] : []))]);
                Run(s, 0.1, 1, 20);
                Assert.Equal(on ? 15 : 0, s.ModHelperCount);
                most = 0;
                for (double t = 1; t < 12; t += 1 / 30.0)
                {
                    long was = GC.GetAllocatedBytesForCurrentThread();
                    s.Tick(t);
                    most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - was);
                    for (int i = 0; i < 20; i++) Hold(s, i, 1000);
                }
                for (int i = 0; i < 20; i++) _ = s.DamageMonsterQuietly(i, s.MonsterLife(i), 12).Count();
                long before = GC.GetAllocatedBytesForCurrentThread();
                s.Tick(12.05);
                bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.Equal(0, s.ModHelperCount);
            }
            fires = most;
            return bytes;
        }
        long without = Dies(false, out long quiet), with = Dies(true, out long busy);
        Assert.True(with - without < 200_000, $"{with} bytes at the deaths with helpers, {without} without");
        Assert.True(busy - quiet < 500_000, $"{busy} bytes in the dearest tick with helpers, {quiet} without");
    }
}
