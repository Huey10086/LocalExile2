using System.Buffers.Binary;
using System.Text.Json.Nodes;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every action the server starts for a monster or a boss has an animation in the client's actor file
/// (PORTING-POE2.md, "Actions the client can play"), over all of the data, and Siro's fight, in which the client hung and
/// ended on two that had none.</summary>
[Collection(SharedState.Name)]
public class ActionsHaveAnimationsPoe2Tests : IDisposable
{
    // The monsters with a StateMachine too, as the Gateway creates them.
    readonly bool _extras = MonsterObjectPoe2.AllowNoDataExtras;
    public ActionsHaveAnimationsPoe2Tests() => MonsterObjectPoe2.AllowNoDataExtras = true;
    public void Dispose() => MonsterObjectPoe2.AllowNoDataExtras = _extras;

    const string Siro = "Metadata/Monsters/GemlingPetMiniboss/GemlingBoss";
    static string Table(string name) => PresetWorldPoe2.Table(name);
    static bool Ready => File.Exists(Table("animation-clips.json")) && File.ReadAllText(Table("animation-clips.json")).Contains("\"asks\":", StringComparison.Ordinal);

    static readonly Lazy<string> ClipText = new(() => File.ReadAllText(Table("animation-clips.json")));
    static readonly Lazy<Poe2AnimationClips> Clips = new(() => Poe2AnimationClips.Parse(ClipText.Value));
    static readonly Lazy<JsonNode> Raw = new(() => JsonNode.Parse(ClipText.Value)!);
    static readonly Lazy<Poe2Bosses> Bosses = new(() => Poe2Bosses.Load(Table("bosses.json")));
    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Varieties = new(() =>
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in new[] { "monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json" })
            if (File.Exists(Table(file))) foreach (var (id, v) in Poe2Monsters.Load(Table(file))) all.TryAdd(id, v);
        return all;
    });

    // The client's lookup, read from the file by itself: the key or a fallback at the ACT's top level or in the stance ("*": any).
    static bool? InAct(string variety, int effect, string? stance)
    {
        if (Raw.Value["varieties"]![variety] is not { } v) return null;
        string e = effect.ToString();
        if ((v["skills"]?[e] ?? v["asks"]?[e])?.GetValue<string>() is not { } key) return null;
        HashSet<string> Added(string? s) => s is null ? [] : [.. (v["stances"]?[s] as JsonArray ?? []).Select(x => x!.GetValue<string>())];
        var found = v["acts"]!.AsObject().Select(x => x.Key).ToHashSet();
        if (stance != "*") found.ExceptWith(Added(v["stance"]?.GetValue<string>()));
        foreach (string s in stance == "*" ? (v["stances"] as JsonObject ?? []).Select(x => x.Key) : stance is null ? [] : [stance]) found.UnionWith(Added(s));
        for (string? k = key; k is not null; k = Raw.Value["fallbacks"]![k]?.GetValue<string>()) if (found.Contains(k)) return true;
        return false;
    }

    static BossScriptPoe2 WholeScript(Poe2Bosses.Boss b, IReadOnlyDictionary<string, Poe2BossesLate.Boss> late)
    {
        if (InstanceSessionPoe2.BossScripts.Find(b.Id) is { } own) return own;
        if (late.TryGetValue(b.Id, out var l) && InstanceSessionPoe2.LateScript(l, Levels) is var script && script.Phases.Any(p => p.Moves.Count > 0)) return script;
        return BossScriptPoe2.FromData(b);
    }

    static readonly Poe2Monsters.LevelStats[] Levels = [.. Enumerable.Range(1, 100).Select(l => new Poe2Monsters.LevelStats(l, 100 + l * 10, 10 + l * 2.5, 0, 0, 0, 0))];

    [Fact]
    public void Every_action_of_every_boss_and_monster_has_an_animation_in_its_act()
    {
        if (!Ready) return;
        var lines = new List<string>();
        var wrong = new List<string>();
        int bosses = 0, bossesLess = 0, monsters = 0, monstersLess = 0;
        var late = Poe2BossesLate.Load(Table("bosses-late.json"));
        foreach (var b in Bosses.Value.All)
        {
            bosses++;
            var whole = WholeScript(b, late);
            var (script, dropped) = Poe2ActionStart.Of(Clips.Value, b, whole);
            var parts = InstanceSessionPoe2.BossScripts.Find(b.Id) is null && !late.ContainsKey(b.Id)
                ? b.Skills.Where(s => s.IsMove && Poe2ActionStart.IsPart(s.Active, s.Animation)).Select(s => s.Id).ToList() : [];
            var left = script.Phases.SelectMany(p => p.Moves).Select(m => m.Effect).Distinct().ToList();
            if (dropped.Count > 0 || parts.Count > 0) bossesLess++;
            if (dropped.Count > 0 || parts.Count > 0 || left.Count < 2)
                lines.Add($"boss\t{b.Id}\t{b.Name}\tleft {left.Count}\t{string.Join("; ", dropped.Select(d => $"{d.Effect} [{d.Phase}: {d.Why}]"))}\tparts: {string.Join(", ", parts)}");
            for (int n = 0; n < script.Phases.Count; n++)
                foreach (var m in script.Phases[n].Moves)
                {
                    var skill = b.Skills.FirstOrDefault(s => s.Id == m.Effect) ?? b.Skills[0];
                    bool? found = InAct(b.Id, skill.Effect, m.InStance ?? Poe2ActionStart.StanceIn(Clips.Value, b, whole, n));
                    // The client ends on a projectile skill that reads the contacts of a clip that is not there.
                    if (found == false || found is null && Clips.Value.HasVariety(b.Id) && skill.Flags?.Contains(Poe2ActionStart.ReadsContacts) == true) wrong.Add($"{b.Id} {skill.Id}");
                    else if (Clips.Value.HasVariety(b.Id) && Clips.Value.AskedKey(b.Id, skill.Effect) is null) lines.Add($"unknown\t{b.Id}\t{skill.Id}\t{skill.Active}");
                }
        }
        var kits = Poe2MonsterSkills.Load(Table("monster-skills.json"));
        foreach (var v in Varieties.Value.Values)
        {
            if (Bosses.Value.Find(v.Id) is not null) continue;
            var made = Poe2Monsters.InArea([new(v.Id, null, null, 200, 200, 0)], Varieties.Value, 60, Levels, []).SingleOrDefault();
            if (made is null) continue;
            monsters++;
            var before = made with { Kit = Poe2MonsterSkills.Build(kits.Find(v.Id), made) };
            var (m, dropped) = Poe2ActionStart.Of(Clips.Value, before);
            int left = (m.Kit?.Moves.Count(x => !x.Generic) ?? 0) + (m.Attack is not null && !m.NoSwing && m.Kit?.BasicShot != true ? 1 : 0) + (m.Kit is null && m.Ranged is not null ? 1 : 0);
            if (dropped.Count > 0) { monstersLess++; lines.Add($"monster\t{v.Id}\t\tleft {left}\t{string.Join("; ", dropped.Select(d => $"{d.Effect} [{d.Why}]"))}"); }
            // A manifested weapon stands as the weapon it copies; which of these attacks it has is in CompanionStatsPoe2Tests.
            string? stance = v.Id == Poe2SkillKinds.ManifestedWeapon ? Poe2ActionStart.AnyStance : null;
            foreach (var move in m.Kit?.Moves ?? [])
            {
                if (InAct(v.Id, move.Row, stance) == false) wrong.Add($"{v.Id} {move.Effect}");
                else if (Clips.Value.HasVariety(v.Id) && Clips.Value.AskedKey(v.Id, move.Row) is null) lines.Add($"unknown\t{v.Id}\t{move.Effect}\t{move.Kind}");
            }
            if (m.Attack is not null && !m.NoSwing && InAct(v.Id, v.AttackEffect, stance) == false) wrong.Add($"{v.Id} swing");
        }
        lines.Add($"total\tbosses {bosses}, with less {bossesLess}\tmonsters {monsters}, with less {monstersLess}");
        if (Environment.GetEnvironmentVariable("Game_POE2_ACTION_LIST") is { Length: > 0 } to) File.WriteAllLines(to, lines);
        Assert.True(bosses > 150 && monsters > 500, $"{bosses} bosses, {monsters} monsters");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // A boss with one skill of a class that reads a contact (Poe2ActionStart.ReadsOneContact), and the clips of its ACT.
    static (BossScriptPoe2 Script, IReadOnlyList<(string Phase, string Effect, string Why)> Dropped) Left(string active, string? animation, params (string Key, bool Contact)[] act)
    {
        const string id = "Metadata/Monsters/Test/Slammer", ao = "slammer.ao";
        var boss = new Poe2Bosses.Boss(id, 1, "Slammer", [], null, true, 100, 100,
            [new(1, "Swing", "melee", 1000, [[1, 1, 1]], "Melee"), new(2, "Slam", active, 5000, [[1, 1, 1]], animation, CooldownMs: 15000)]);
        var clips = new Poe2AnimationClips(
            act.Length == 0 ? [] : new() { [id] = new([ao], false, true, act.ToDictionary(a => a.Key, a => new Poe2AnimationClips.Key([new(a.Key + "_01")]))) },
            new() { [ao] = new(null, act.ToDictionary(a => a.Key + "_01", a => new Poe2AnimationClips.Clip(1000, a.Contact ? new() { ["contact"] = [400] } : null))) }, []);
        return Poe2ActionStart.Of(clips, boss, new BossScriptPoe2 { Phases = [new BossPhasePoe2("one") { Moves =
            [BossMovePoe2.Melee("Swing", weight: 1), BossMovePoe2.Circle("Slam", 16, 3)] }] });
    }

    [Fact]
    public void A_skill_that_reads_the_contact_of_a_clip_without_one_is_not_started()
    {
        void Out(string active, string? animation, params (string, bool)[] act)
        {
            var (script, dropped) = Left(active, animation, act);
            Assert.Equal("Slam", Assert.Single(dropped).Effect);
            Assert.Equal(["Swing"], script.Phases[0].Moves.Select(m => m.Effect));   // the boss goes on with what is left
        }
        // The Executioner's: no Animation, so no clip that ends the channel, whatever the ACT has and also when it is not known.
        Out("supercharged_slam", null, ("Melee", true), ("ChannelEnd", true), ("SuperchargedSlam", true), ("SuperchargedSlamEnd", true));
        Out("supercharged_slam", null);
        Out("supercharged_slam", "SuperchargedSlam", ("Melee", true), ("SuperchargedSlam", true));
        Out("supercharged_slam", "SuperchargedSlam", ("Melee", true), ("SuperchargedSlam", true), ("SuperchargedSlamEnd", false));
        Out("comet", "CometStationary", ("Melee", true), ("CometStationary", false));
        // With the contact it is started; a class that asks nothing of it needs none.
        Assert.Empty(Left("supercharged_slam", "SuperchargedSlam", ("Melee", true), ("SuperchargedSlam", false), ("SuperchargedSlamEnd", true)).Dropped);
        Assert.Empty(Left("comet", "CometStationary", ("Melee", true), ("CometStationary", true)).Dropped);
        Assert.Empty(Left("empty_action_attack", "Taunt", ("Melee", true), ("Taunt", false)).Dropped);
    }

    [Fact]
    public void Nobody_starts_a_skill_that_reads_a_contact_its_clip_does_not_have()
    {
        if (!Ready) return;
        // The clip and its contacts, read from the file by itself. Null: the clip is not known.
        bool? HasContact(string variety, string? key)
        {
            if (key is null) return false;
            if (Raw.Value["varieties"]![variety] is not { } v) return null;
            for (string? k = key; k is not null; k = Raw.Value["fallbacks"]![k]?.GetValue<string>())
                if (v["acts"]![k]?["pool"] is JsonArray pool)
                    return v["aos"]!.AsArray().All(ao => pool.All(e => Raw.Value["rigs"]?[ao!.GetValue<string>()]?["clips"]?[e!["clip"]!.GetValue<string>()]?["events"]?["contact"] is JsonArray { Count: > 0 }));
            return false;
        }
        string? KeyRead(string variety, string active, int effect, string? animation) =>
            !Poe2ActionStart.ReadsOneContact[active] ? animation ?? Clips.Value.AskedKey(variety, effect) : animation is null ? null : animation + "End";
        var wrong = new List<string>();
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        var late = Poe2BossesLate.Load(Table("bosses-late.json"));
        foreach (var b in Bosses.Value.All)
        {
            var script = Poe2ActionStart.Of(Clips.Value, b, WholeScript(b, late)).Script;
            foreach (string effect in script.Phases.SelectMany(p => p.Moves.Select(m => m.Effect).Append(p.EnterEffect)).OfType<string>().Distinct())
                if (b.Skills.FirstOrDefault(s => s.Id == effect) is { } s && Poe2ActionStart.ReadsOneContact.ContainsKey(s.Active))
                {
                    seen.Add($"{b.Id} {s.Id}");
                    if (HasContact(b.Id, KeyRead(b.Id, s.Active, s.Effect, s.Animation)) == false) wrong.Add($"{b.Id} {s.Id}");
                }
        }
        var kits = Poe2MonsterSkills.Load(Table("monster-skills.json"));
        foreach (var v in Varieties.Value.Values)
        {
            if (Bosses.Value.Find(v.Id) is not null) continue;
            var made = Poe2Monsters.InArea([new(v.Id, null, null, 200, 200, 0)], Varieties.Value, 60, Levels, []).SingleOrDefault();
            if (made is null) continue;
            foreach (var move in Poe2ActionStart.Of(Clips.Value, made with { Kit = Poe2MonsterSkills.Build(kits.Find(v.Id), made) }).Monster.Kit?.Moves ?? [])
                if (move.Active is { } active && Poe2ActionStart.ReadsOneContact.ContainsKey(active))
                {
                    seen.Add($"{v.Id} {move.Effect}");
                    if (HasContact(v.Id, KeyRead(v.Id, active, move.Row, move.Animation)) == false) wrong.Add($"{v.Id} {move.Effect}");
                }
        }
        if (Environment.GetEnvironmentVariable("Game_POE2_CONTACT_LIST") is { Length: > 0 } to) File.WriteAllLines(to, seen);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.DoesNotContain(seen, x => x.EndsWith(" ExecutionerChannelledSlam", StringComparison.Ordinal));
        Assert.Contains(seen, x => x.EndsWith(" MastodonNecroMeteor", StringComparison.Ordinal));
    }

    [Fact]
    public void Every_clip_of_the_players_skills_that_read_a_contact_has_one()
    {
        if (!File.Exists(Table("player-clips.json"))) return;
        var clips = JsonNode.Parse(File.ReadAllText(Table("player-clips.json")))!["clips"]!.AsObject();
        // The timelines of those skills' animations (supercharged_slam.atl: also the clip that ends the channel).
        string[] timelines = ["supercharged_slam", "comet", "verisium_comet", "shattering_palm", "freezing_salvo", "bonestorm", "bind_spectre"];
        foreach (string t in timelines)
        {
            var of = clips.Where(c => c.Key.Contains($"/{t}.atl|", StringComparison.Ordinal)).ToList();
            Assert.True(of.Count > 0, t);
            Assert.All(of, c => Assert.True(c.Value!["contact"] is JsonArray { Count: > 0 }, c.Key));
        }
        Assert.Contains(clips, c => c.Key.Contains("|supercharged_slam_end_", StringComparison.Ordinal));
    }

    [Theory]
    // What the real client refused ("PeekCombo failed", seen up to 2026-12-26), in the stance it named.
    [InlineData(Siro, "GAWhirlingBladeTickDamage", "SpellAreaOfEffect")]
    [InlineData(Siro, "GSGemlingBossGemBlast", "SpellAreaOfEffect")]
    [InlineData(Siro, "GAGemlingBossGemBlastSlam", "GroundSlam")]
    [InlineData(Siro, "MPWGemlingBossPorcupineSkyFall", "Throw")]
    public void The_client_refuses_what_it_refused_live(string variety, string effect, string key)
    {
        if (!Ready) return;
        var skill = Bosses.Value.Find(variety)!.Skills.Single(s => s.Id == effect);
        Assert.Equal(key, Clips.Value.AskedKey(variety, skill.Effect));
        Assert.NotNull(Poe2ActionStart.Refusal(Clips.Value, variety, skill.Effect, skill.Animation, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Siro_starts_only_what_he_can_play_and_hits_only_in_it(bool warcry)
    {
        if (!Ready || !Varieties.Value.TryGetValue(Siro, out var v)) return;
        var boss = Bosses.Value.Find(Siro)!;
        var made = Poe2Monsters.InArea([new(Siro, null, null, 215, 200, 0)], Varieties.Value, 60, Levels, []).Single();
        var monster = made with { Object = made.Object with { Skills = Poe2Bosses.SkillsFor(boss, 60, made.Attack!) } };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [monster], random: new Random(5))
            // (Where he stands, so that all his skills are in range: his combo leaves him 31 to 33 cells from a player who
            // stands still in the open, and most of them reach 30.)
            { BossTable = Bosses.Value, AnimationClips = Clips.Value, ClipMovesEnabled = false };
        // His warcry is left out of his moves (Poe2BossesLate.LeftOut); started all the same, it hurts nobody.
        var own = BossScriptPoe2.FromData(boss);
        if (warcry) session.OverrideBoss(Siro, own with { Phases = [.. own.Phases.Select(p => p with { Moves = [.. p.Moves,
            BossMovePoe2.Circle("GAGemlingBossEmpoweringWarcry", BossScriptPoe2.DefaultRadiusCells, 0, cooldown: 12.5, maxCells: 30) with { Harmless = true }] })] });
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        var used = new Dictionary<string, int>();
        (string Id, double At)? current = null;
        int life = session.PlayerLife;
        for (int k = 0; k < 33 * 240; k++)
        {
            double t = k / 33.0;
            foreach (var m in session.Tick(t).Where(m => m.Length > 14 && m[0] == 0x01 && m[1] == 0xc8))
            {
                // The Actor skill id stands four bytes before the end but for the sequence and one more byte.
                uint id = BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(m.Length - 7));
                var skill = boss.Skills[(int)(id - ActorSkillsPoe2.FirstSkillId)];
                if (skill.Id != InstanceSessionPoe2.IntroStanceEffect)
                {
                    Assert.True(InAct(Siro, skill.Effect, null) == true, skill.Id);
                    Assert.False(Poe2ActionStart.IsPart(skill.Active, skill.Animation), skill.Id);
                }
                used[skill.Id] = used.GetValueOrDefault(skill.Id) + 1;
                current = (skill.Id, t);
            }
            if (session.PlayerLife < life)
            {
                // No loss without an action begun before it, and none in one that deals no damage.
                Assert.True(current is { } c && t > c.At && t - c.At < 9, $"a hit at {t:0.00} s after {current}");
                Assert.NotEqual("GAGemlingBossEmpoweringWarcry", current!.Value.Id);
            }
            life = session.PlayerLife;
        }
        Assert.Contains("GemlingBossGemBlastCombo", used.Keys);
        // (He moves up to a player who stands, so the slip attacks, from farther away, need not come: they are still his.)
        Assert.Contains(session.ScriptFor(Siro)!.Phases.SelectMany(p => p.Moves), m => m.Effect == "GAGemlingBossSlipAttackLeft");
        Assert.Contains("GPGemlingBossPorcupineNova", used.Keys);
        Assert.Contains("MeleeAtAnimationSpeedBoss", used.Keys);
        Assert.Equal(warcry, used.ContainsKey("GAGemlingBossEmpoweringWarcry"));
    }
}
