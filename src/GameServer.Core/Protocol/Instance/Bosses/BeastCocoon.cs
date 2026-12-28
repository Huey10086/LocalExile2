using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Elemental Cocoon of the Beast's second form (its skill "Manifest Corruption"): he shuts himself in, nothing reaches him, three rings go off one after
/// the other (fire next to him, cold, lightning farthest out) and he breaks out with eleven lines of lightning.
/// <para>From the client: the skills and the shapes of their hits, manifest_corruption_start_01 (4.47 s), and of manifest_corruption_end_01 (BeastSphinx.ao) the
/// eleven markers and their contacts at 3.57 s, where the shell bursts ("endorb"), and its curves to 7 s. From guides: that it first comes about halfway through
/// the form, that no attack gets through, the order fire, cold, lightning. OURS: exactly 50 %, the 2.5 s from ring to ring, the even spread of the eleven lines
/// (the client has them on bones), and that he can be hurt again as the shell bursts.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string BeastTwo = "Metadata/Monsters/TheBeast/Phase2/TheBeastPhase2_", BeastCocoon = "TheBeastPhase2ManifestCorruptionPhaseStart";
    const string CocoonEnds = "GSTheBeastPhase2ManifestCorruptionPhaseEnd";
    static readonly string[] CocoonRings = ["GSTheBeastPhase2ManifestCorruptionFireBlast", "GSTheBeastPhase2ManifestCorruptionColdBlast", "GSTheBeastPhase2ManifestCorruptionLightningBlast"];
    const double CocoonRingSeconds = 2.5, BurstsAt = 3.57, CocoonEndSeconds = 7;
    const int BurstLines = 11;

    /// <summary>The second form with its cocoon: as the phase that unlocks it begins, and by its own cooldown (90 s) after that.</summary>
    static BossScriptPoe2 WithCocoon(BossScriptPoe2 script, Poe2BossesLate.Boss b, IReadOnlyList<Poe2BossesLate.Move> all, IReadOnlyList<Poe2Monsters.LevelStats> levels)
    {
        // (Its data names no animation key, so it is none of the plan's moves; its end has one, the change of the stance, and is no move by itself.)
        var again = BossMovePoe2.Custom(BeastCocoon, (ctx, cast) => Cocoon(ctx, cast.Start), cooldown: (all.FirstOrDefault(m => m.Effect == BeastCocoon)?.CooldownMs ?? 90000) / 1000.0);
        return script with
        {
            Phases = [.. script.Phases.Select(p => p with { Moves = [.. p.Moves.Where(m => m.Effect != CocoonEnds)] }).Select((p, n) => n == 0 ? p : p with
            {
                EnterEffect = BeastCocoon,
                OnEnter = (ctx, now) => Cocoon(ctx, now),
                Moves = [.. p.Moves, again],
            })],
        };

        IEnumerable<byte[]> Cocoon(BossContextPoe2 ctx, double now)
        {
            double ends = now + (ctx.ClipSeconds(ctx.Index, "manifest_corruption_start_01") ?? 4.466) + CocoonRingSeconds * CocoonRings.Length;
            for (int n = 0; n < CocoonRings.Length; n++)
            {
                string ring = CocoonRings[n];
                ctx.Schedule(ends - CocoonRingSeconds * (CocoonRings.Length - 1 - n), t => Goes(ctx, t, ring, [ctx.Cell(t)]));
            }
            // The clip that ends it is the stance change's own (TheBeastPhase2.act, stance3: ChangeToStance1).
            ctx.Schedule(ends, t => ctx.MonsterAlive(ctx.Index) ? ctx.BasicAction(ctx.Index, "ChangeToStance1", t, CocoonEndSeconds).ToList() : []);
            ctx.Schedule(ends + BurstsAt, t =>
            {
                var (x, y) = ctx.Cell(t);
                return Goes(ctx, t, CocoonEnds, [.. Enumerable.Range(0, BurstLines).Select(n => 2 * Math.PI * n / BurstLines)
                    .Select(a => (x + (int)Math.Round(100 * Math.Cos(a)), y + (int)Math.Round(100 * Math.Sin(a))))]);
            });
            ctx.Untargetable(ends + BurstsAt - now, now);
            ctx.Busy(ends + CocoonEndSeconds);
            return [];
        }

        // One part goes off: shown once, and it strikes her once, whichever of its lines has her.
        List<byte[]> Goes(BossContextPoe2 ctx, double t, string effect, (int X, int Y)[] towards)
        {
            if (!ctx.MonsterAlive(ctx.Index) || ctx.SkillData(effect) is not { } skill) return [];
            if (all.FirstOrDefault(m => m.Effect == effect) is { } part && ctx.Level >= 1 && ctx.Level <= levels.Count
                && Poe2BossesLate.SpellHit(part, b, levels[ctx.Level - 1], ctx.Hit) is { } hit)
            {
                bool struck = false;
                foreach (var to in towards)
                    ctx.HitGeometry(skill, ctx.Cell(t), to, hit, t, takes: _ => { bool first = !struck; struck = true; return first; });
            }
            return [ctx.TriggeredPart(effect, ctx.Cell(t))];
        }
    }
}
