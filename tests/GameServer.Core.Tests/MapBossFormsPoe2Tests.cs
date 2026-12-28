using System.Reflection;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The map copies of the campaign's bosses of several forms: Tavakai in the Jade Isles, the King in the Mists in the
/// Crux of Nothingness, Doryani in the Stone Citadel (Poe2BossesLate.NextForms). One form fights at a time, and the one that
/// gave way leaves at its clip's event.</summary>
public class MapBossFormsPoe2Tests
{
    const string M = "Metadata/Monsters/", Chief = M + "KaruiChieftain/KaruiCaptainBoss_Map", Fallen = M + "KaruiChieftain/KaruiCaptainBoss_2Map",
        Consumed = M + "KaruiChieftain/KaruiCaptainBoss_3Map", King = M + "VoodooKing/VoodooKingBoss2MAP", Treant = M + "VoodooKing/VoodooKingBoss3MAP",
        Doryani = M + "Doryani/DoryaniInThePast/DoryaniPastMap", MechMap = M + "DoryaniMechSuit/DoryaniMechMap", Mech = M + "DoryaniMechSuit/DoryaniMech";
    static readonly Poe2Monsters.LevelStats Level = new(2, 20, 10, 10, 0, 0, 0);

    static BossScriptPoe2 Script(string id, string? change = null) => InstanceSessionPoe2.LateScript(new(id, 1, "Boss", [new("MapTest", "Map", 65, "pinnacle")],
        AttackDistance: [0, 6], Skills: [.. new[] { "MeleeAtAnimationSpeedBoss", change }.OfType<string>().Select(s => new Poe2BossesLate.Skill(s, 1,
            s == change ? "empty_action_spell" : "melee", s == change ? "SpellBuffFire" : "Melee", "clip", 1000, null, 4000, 1, [new Poe2BossesLate.StatSet(s, 1, 0)]))]), [Level]);

    // The first form's clip of the change (an ACT key) with its event, the next one's ChangeToStance1.
    static Poe2AnimationClips Clips(string first, string key, string leavesAt, int ms, string next, int arrivesMs) =>
        Poe2AnimationClips.Parse(JsonSerializer.Serialize(new
        {
            animations = new { }, fallbacks = new { }, gaps = Array.Empty<string>(),
            rigs = new Dictionary<string, object>
            {
                ["a.ao"] = new { amd = "a.amd", clips = new { change = new { length = 12000, events = new Dictionary<string, int[]> { [leavesAt] = [ms] } } } },
                ["b.ao"] = new { amd = "b.amd", clips = new { arrive = new { length = arrivesMs } } },
            },
            varieties = new Dictionary<string, object> { [first] = Variety("a.ao", key, "change"), [next] = Variety("b.ao", "ChangeToStance1", "arrive") },
        }));

    static object Variety(string ao, string key, string clip) => new
    {
        aos = new[] { ao }, skills = new { }, slowToIdle = false, usesAnimationLength = true,
        acts = new Dictionary<string, object> { [key] = new { pool = new[] { new { clip } } } },
    };

    static InstanceSessionPoe2 World(Poe2AnimationClips clips, string? change, params (string Id, BossScriptPoe2 Script, string[] States)[] forms)
    {
        var table = Poe2Bosses.Parse(JsonSerializer.Serialize(new
        {
            bosses = forms.Select((f, n) => new
            {
                id = f.Id, row = n + 1, name = "Boss", areas = new[] { new { area = "MapTest", level = 65 } }, bar = true,
                skills = n > 0 || change is null ? [] : new[] { new { effect = 7, id = change, active = "empty_action_spell", castMs = 1000, levels = new[] { new[] { 1, 500, 600 } }, animation = "SpellBuffFire" } },
            }),
        }));
        var monsters = forms.Select((f, n) =>
        {
            var v = new Poe2Monsters.Variety(f.Id, (ushort)(n + 1), [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
                SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", .. f.States], AttackSpeed: 1500, MaximumAttackDistance: 6,
                MovementSpeed: 30, MaxAgroRange: 60, AttackEffect: 100, AttackLevels: [[1, 500, 600]]);
            return new Poe2Monster(f.Id, (ushort)(n + 1), 2, new MonsterObjectPoe2(210, 200, 1000, v.Components, SharedStates: v.SharedStates), v, Level,
                Poe2Monsters.AttackOf(v, Level)) { Dormant = n > 0 };
        }).ToList();
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 5_000_000,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: monsters, random: new Random(1)) { BossTable = table, AnimationClips = clips };
        foreach (var (id, script, _) in forms) session.OverrideBoss(id, script);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return session;
    }

    // Runs until the condition holds; when that was.
    static double Until(InstanceSessionPoe2 s, double from, Func<bool> done, int hurt = -1)
    {
        for (double t = from; t < from + 60; t += 0.05)
        {
            if (hurt >= 0) Damage(s, hurt, 100_000, t);
            _ = s.Tick(t).ToList();
            if (done()) return t;
        }
        throw new Xunit.Sdk.XunitException("it never came");
    }

    static void Damage(InstanceSessionPoe2 s, int monster, int amount, double now) =>
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(s, [monster, amount, now])!).ToList();

    [Theory]
    [InlineData(Chief, Fallen, 0.50, "KaruiCaptainBossPhase1ToPhase2", "SpellBuffFire", "invis1", "invis", 1)]
    [InlineData(Fallen, Consumed, 0.20, "KaruiCaptainBossPhase2ToPhase3", "SpellBuffFire", "invis1", "invis", 1)]
    [InlineData(King, Treant, 0.25, "EASVoodooKingBecomeATree", "SpellBuffFire", "unhighlightable", "hidden", 1)]
    [InlineData(Doryani, MechMap, 0.50, null, "ChangeToStance3", "attach_to_mech", "no_collision", 1)]
    public void A_map_boss_gives_way_to_his_next_form_and_leaves(string first, string next, double below, string? change, string key, string leavesAt, string state, int value)
    {
        var script = Script(first, change);
        Assert.Equal((next, below), (script.NextVariety, script.Phases[^1].EnterBelow));
        var session = World(Clips(first, key, leavesAt, 5000, next, 7000), change, (first, script, [state]), (next, Script(next), ["enabled", "invis"]));
        _ = Until(session, 0, () => session.BossFighting(0));
        Assert.True(session.IsDormant(1));

        double changes = Until(session, 2, () => !session.IsDormant(1), hurt: 0);
        Assert.Equal((int)(1000 * below), session.MonsterLife(0));
        Assert.False(session.IsDormant(0));                                      // his clip plays
        double fights = Until(session, changes, () => session.BossFighting(1));  // its first decision, the treant's after its Emerge
        Assert.InRange(Until(session, fights, () => session.IsDormant(0)) - changes, 4.9, 5.1);
        Assert.Equal(value, session.BossStateValue(0, state));

        // The next form takes no damage in its own clip, and is in the fight after it.
        Damage(session, 1, 100, fights + 5.2);
        Assert.Equal((1000, 0), (session.MonsterLife(1), session.BossStateValue(1, "enabled")));
        Assert.InRange(Until(session, fights + 5.2, () => session.BossStateValue(1, "enabled") == 2) - fights, 6.9, 7.1);
        Damage(session, 1, 100, fights + 7.5);
        Assert.Equal(900, session.MonsterLife(1));
        Assert.Empty(session.QuestFlags);                                        // the campaign's chase is not the map's
    }

    [Fact]
    public void Tavakais_map_copy_has_the_campaigns_phases() =>
        Assert.Equal([1.0, 0.95, 0.80, 0.50], Script(Chief, "KaruiCaptainBossPhase1ToPhase2").Phases.Select(p => p.EnterBelow));

    // DoryaniMech.ot: enabled 0, its state when created, is DisableTargetable.
    [Fact]
    public void The_campaigns_mech_can_be_aimed_at_once_it_has_risen()
    {
        var session = World(Clips("none", "Idle", "none", 1, Mech, 7000), null, (Mech, InstanceSessionPoe2.BossScripts.Find(Mech)!, ["enabled"]));
        double begins = Until(session, 0, () => session.BossFighting(0));
        Assert.Equal(0, session.BossStateValue(0, "enabled"));
        Assert.InRange(Until(session, begins, () => session.BossStateValue(0, "enabled") == 2) - begins, 6.9, 7.2);
    }
}
