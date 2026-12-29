using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The cold essence's helper at work (<see cref="Poe2ModHelper.OrbPart"/>, with what was recorded and what is ours).</summary>
public sealed partial class InstanceSessionPoe2
{
    // Set on the rare's cell in every frame, also while it stands (recorded: from the second frame to the rare's death).
    private List<byte[]> HelperKeepsUp(ModHelper h, double now)
    {
        if (h.Gone || !MonsterAlive(h.Rare)) return [];
        Schedule(now + HelperStep, t => HelperKeepsUp(h, t));
        h.At = MonsterCell(h.Rare, now);
        return [InstanceMovementPoe2.Teleport(h.Id, h.At.X, h.At.Y)];
    }

    private List<byte[]> HelperOrbs(ModHelper h, Poe2ModHelper.OrbPart orbs, double now)
    {
        var run = new GeometryTriggerRun(orbs.Trigger, h.At, h.At, (1, 0), _random);
        for (int w = 0; w < orbs.Trigger.Waves; w++)
            foreach (var point in run.Wave(w, q => StraightWay(run.Origin, q)))
                Schedule(now + HelperStep + orbs.Trigger.WaveSeconds(w), t => OrbComes(h, orbs, point, t));
        return [HelperTriggers(h, orbs.TriggerId, h.At)];
    }

    private byte[] HelperTriggers(ModHelper h, uint skill, (int X, int Y) at, (int X, int Y)? start = null) =>
        InstanceSkillsPoe2.TriggeredAction(h.Id, skill, NextActionSequence(h.Id), at.X, at.Y, OrbFlags, start: start, block: true);

    // As recorded: 0x281, and 0x2281 with a start.
    private const ushort OrbFlags = 0x0081;

    private List<byte[]> OrbComes(ModHelper h, Poe2ModHelper.OrbPart orbs, (int X, int Y) at, double now)
    {
        if (h.Gone) return [];
        // Recorded: 50 bytes, not which. Ours has 39 with its clip; the other 11 are as many as one script variable takes (the small crystals'), its name not known. Its size
        // of 150 % is the type's own, which the client multiplies in by itself (0x14210d7d9). That it is orb_open is inferred (ice_orb.ao: orb_idle 1, explosion 2, orb_open 3, the
        // first of its group orb_idle_grp).
        var body = new ServerObjectPoe2(orbs.Orb.Type, at.X, at.Y, orbs.Orb.Components!, SharedStates: orbs.Orb.SharedStates) { SharedTimers = orbs.Orb.SharedTimers, Clip = (3, 0, 1) };
        var (id, create) = SpawnObject(orbs.Orb.Type, body.Blob(), now, Poe2ModHelper.OrbPart.Stays);
        // Its clips by their place in the rig, as told: the orb, twice back to a tenth, the explosion.
        Schedule(now + Poe2ModHelper.OrbPart.Shown, _ => [ChestObjectPoe2.PlayClip(id, 1)]);
        Schedule(now + Poe2ModHelper.OrbPart.Again, _ => [ChestObjectPoe2.ClipProgress(id, 0.1f)]);
        Schedule(now + Poe2ModHelper.OrbPart.Explodes, _ =>
        {
            var ends = body with { SharedStates = [1, 0] };
            return [ChestObjectPoe2.ClipProgress(id, 0.1f), ChestObjectPoe2.PlayClip(id, 2), InstanceProgressionPoe2.ComponentUpdate(id, (byte)ends.ComponentIndex("StateMachine"), ends.StateMachineData())];
        });
        Schedule(now + Poe2ModHelper.OrbPart.NovaAfter, t => OrbNova(h, orbs, at, t));
        return [HelperTriggers(h, orbs.SpawnId, at), create];
    }

    private List<byte[]> OrbNova(ModHelper h, Poe2ModHelper.OrbPart orbs, (int X, int Y) from, double now)
    {
        if (h.Gone) return [];
        const double step = 1 / 30.0, between = Math.Tau / Poe2ModHelper.OrbPart.Shots;
        double first = Math.Atan2(h.At.Y - from.Y, h.At.X - from.X), width = Poe2ModHelper.OrbPart.ShotRadius + Poe2ClientReach.Player.Size;
        var aim = h.At;
        void Flies(double t, double flown)
        {
            if (flown > Poe2MonsterVolley.DefaultRangeCells) return;
            Schedule(t, u =>
            {
                if (_playerLife <= 0) return [];
                var her = Walk.Cell(u);
                double far = Distance(her, from), to = flown + step * Poe2ModHelper.OrbPart.CellsPerSecond;
                if (far > to + width) { Flies(u + step, to); return []; }
                // The front is past her: struck when one of the lines goes by near enough and nothing is in its way.
                double off = Math.IEEERemainder(Math.Atan2(her.Y - from.Y, her.X - from.X) - first, between);
                if (far < flown - width || far * Math.Abs(Math.Sin(off)) > width || !ShotLineClear(from, her)) return [];
                byte angle = InstanceSkillsPoe2.HitAngle(her.X - from.X, her.Y - from.Y);
                return HitOnPlayer(InstanceSkillsPoe2.ActionHit(h.Id, PlayerId, MonsterShotHitFlags, angle, sequence: null),
                    DamagePlayer(KitAttack(h.Rare, orbs.Damage, effect: orbs.Nova), u, h.Rare));
            });
        }
        Flies(now + step, 0);
        return [HelperTriggers(h, orbs.NovaId, aim, from)];
    }
}
