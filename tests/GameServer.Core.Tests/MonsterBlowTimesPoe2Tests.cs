using System.Globalization;
using System.Text;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Every attack of every monster and boss of the data on a player who stands still, near and far: when the server takes his life against the
/// contacts of the clip the client plays (animation-clips.json). A table, no judgment: Game_POE2_MONSTER_BLOW_TIMES names its file.
/// Of a boss each move is played alone, without what its script does beside the blow.</summary>
public partial class StartDistancePoe2Tests
{
    static string KindOf(BossMovePoe2 move, Poe2Bosses.Skill skill) => string.Join(' ', new[]
    {
        "boss", move.Shape.ToString(), skill.Active, move.BodyMove ? "body-move" : "", move.HitEffect is { } part && part != move.Effect ? "part:" + part : "", move.Hits > 1 ? "hits:" + move.Hits : "",
        move.HitPerContact ? "per-contact" : "", move.DelaySeconds is { } d ? string.Create(CultureInfo.InvariantCulture, $"script:{d * 1000:0}") : "", move.Use is not null ? "use" : "",
        skill.Geometry is { } g ? $"expand:{g.ExpandMs} step:{g.StepMs}" : "",
    }.Where(w => w.Length > 0));

    static string KindOf(MonsterMove move) => string.Join(' ', new[]
    {
        "monster", move.Kind.ToString(), move.Shot is not null ? "shot" : "", move.Released is { } r ? "released:" + r.ContactMs : "", move.Spawns is not null ? "spawns" : "", move.Ground is not null ? "ground" : "",
        move.Dot is not null ? "dot" : "", move.Channels ? "channel" : "", move.CarriesItself ? "carries" : "", move.Geometry is not null ? "shape" : "",
    }.Where(w => w.Length > 0));

    // The plain swing of each variety, which All() leaves out.
    static IEnumerable<Attack> Swings(string data)
    {
        string In(string file) => Path.Combine(data, file);
        var clips = Poe2AnimationClips.Load(In("animation-clips.json"));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            foreach (var (id, known) in File.Exists(In(file)) ? Poe2Monsters.Load(In(file)) : new Dictionary<string, Poe2Monsters.Variety>())
            {
                if (!seen.Add(id) || known.MaximumAttackDistance <= 0 || known.AttackEffect < 0) continue;      // one without a melee effect does not swing
                var v = known with { MovementSpeed = 0, MaxAgroRange = 1000, Components = MonsterObjectPoe2.BaseComponents, SharedStates = null };
                var attack = new Poe2Monsters.Attack(1000, 1000, 1000, v.MaximumAttackDistance, 1, 1);
                var monster = new Poe2Monster(id, 1, 10, new MonsterObjectPoe2(X, Y, 100_000, MonsterObjectPoe2.BaseComponents), v, new Poe2Monsters.LevelStats(10, 100, 10, 10, 10, 10, 10), attack);
                int touch = v.Body.Size + Poe2ClientReach.Player.Size;
                yield return new($"{id.Split('/')[^1]}:swing", attack.SkillId, touch, touch + 1, touch + 1, d => new(Player with { GridX = X - d }, monsters: [monster], random: new Zero())
                    { AnimationClips = clips, MonsterSkillsEnabled = true }) { Variety = id, Key = "Melee", Kind = "monster swing" };
            }
    }

    static readonly Lazy<Dictionary<string, Poe2Monsters.Variety>> Bodies = new(() =>
    {
        var all = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.Ordinal);
        foreach (var file in (string[])["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json"])
            if (Path.Combine(Root()!, file) is var path && File.Exists(path)) foreach (var (id, v) in Poe2Monsters.Load(path)) all.TryAdd(id, v);
        return all;
    });

    // The first use's start (its message) and the first loss of life after it.
    static string? BlowRow(Attack a, int d, Poe2AnimationClips clips)
    {
        var s = a.At(d);
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        double? start = null, hit = null;
        ushort sequence = 0;
        int life = s.PlayerLife, others = 0;
        for (double t = 0; t < (start is { } b ? b + 10 : a.Boss ? 6 : 4) && hit is null; t += 0.005)
        {
            foreach (var m in s.Tick(t))
                if (start is null && Starts(m, a.SkillId)) (start, sequence, life) = (t, (ushort)(m[^3] << 8 | m[^2]), s.PlayerLife);
                else if (start is not null && IsAction(m)) others++;
            if (start is not null && s.PlayerLife < life) hit = t;
        }
        if (start is null) return null;
        // As the server asks for it (TimedSwing): the facing and the reach say when a sweep first touches him.
        var body = Bodies.Value.GetValueOrDefault(a.Variety);
        var (timing, gap) = a.Key is null ? (null, "no animation") : clips.Swing(a.Variety, a.Key, sequence, null,
            body is null ? (-1, 0) : Poe2AnimationClock.SwingFacing((-d, 0), body.MaximumAttackDistance), (-d, 0), 1,
            a.Kind is "monster swing" || a.Kind.StartsWith("monster Melee", StringComparison.Ordinal),
            body is null ? null : new Poe2AnimationClock.Reach(body.ModelSizeMultiplier / 100.0, body.Body.Size, Poe2ClientReach.Player));
        static string Ms(double v) => (v * 1000).ToString("0", CultureInfo.InvariantCulture);
        return string.Join('\t', a.Name, a.Variety, a.Kind, d, a.Key, timing?.Clip, timing?.Source, timing is null ? "" : Ms(timing.DurationSeconds),
            timing is null ? "" : string.Join(' ', timing.ContactsSeconds.Select(Ms)), hit is { } h ? Ms(h - start.Value) : "", others, gap);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_table_of_the_monsters_blows_is_written()
    {
        if (Root() is not { } data || Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BLOW_TIMES") is not { Length: > 0 } file) return;
        var clips = Poe2AnimationClips.Load(Path.Combine(data, "animation-clips.json"));
        var text = new StringBuilder("attack\tvariety\tkind\tcells\tkey\tclip\tsource\taction_ms\tcontacts_ms\thit_ms\tothers\tgap\n");
        foreach (var a in Swings(data).Concat(All(data)).Concat(All(data, shaped: false, special: true)))
            foreach (int d in new[] { a.Least, Math.Clamp((a.Least + Math.Min(a.Most, 60)) / 2, a.Least, Math.Max(a.Least, a.Most)) }.Distinct())
            {
                string? row;
                try { row = BlowRow(a, d, clips); }
                catch (Exception e) { row = string.Join('\t', a.Name, a.Variety, a.Kind, d, a.Key, "", "", "", "", "", "", "error " + e.GetType().Name + " " + e.Message.Split('\n')[0]); }
                text.Append(row ?? string.Join('\t', a.Name, a.Variety, a.Kind, d, a.Key, "", "", "", "", "", "", "not started")).Append('\n');
            }
        File.WriteAllText(file, text.ToString());
    }
}
