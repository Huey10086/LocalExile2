using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Freythorn's ritual altars (Agents/docs/poe2-act1-bosses.md, "The ritual altars of Freythorn"). What dies near an altar feeds it; with four left it can be clicked;
/// then all that died at it and at the altars before stand up again round it, and with the last of them it is finished. The fourth, the boss's, needs the
/// other three; the King in the Mists comes out of it. Recorded once on the official server (28 Dec 2026, 1.0.1): four altars, times beside the constants.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private enum AltarStep { Inactive, Ready, Active, Finished }

    private sealed class RitualAltar
    {
        public required int Altar, Ring, Light;
        public required bool Boss;
        public List<int> Guards = [];       // all that feed it, the area's own near it too
        public List<int> Extras = [];       // the Pitiful Fabrications its ritual makes
        public int Field = -1;              // the boss's: the force field on it
        public int Fed;                 // of its guards, those that have died
        public AltarStep Step;
        public List<int> Called = [];
        public IReadOnlyList<Poe2RitualAltars.Call> Calls = [];
        public int Risen;
        public uint? Blocker;
        public double? KingAt;
        public int King = -1;
    }

    // Recorded: 2.0 s from the click to the first (four of four); the rest as in Poe2RitualAltars.Calls, by which of the visit's rituals it is.
    private const double RitualCallsAfter = 2.0, RitualLightGoes = 1.02, RitualPoolSeconds = 12, KingComesAfter = 0.26, KingStands = 0.65;
    // The ring's progress when all its guards are dead (0.185 for each of six), and how much the light's size, 1 at first, grows with it (five sizes, all on this line).
    private const double RitualFull = 10 / 9.0, RitualLightOf = 9.978261;
    // ritual progress of the ring (its GEAL variable; the name behind the hash is not known).
    private const uint RitualProgress = 0x460e6134;
    // Called again a monster pays less each time (about 95 gains at four altars), and it takes a fifth of the damage at first, all of it after 6 s (315 hits).
    private static readonly double[] RitualExperience = [1, .6, .4, .2, 0];
    private const double RitualTakesFirst = 0.2, RitualTakesAllAfter = 6;
    private const string RitualTaken = "kitava_heart_damage_taken";
    private const ushort RitualVoice = 631, RitualLine = 10199;

    private List<RitualAltar>? _ritualAltars;
    private readonly Dictionary<int, (int Times, double Born)> _ritualCalls = [];

    /// <summary>What the altars are at: guards, those fed, the state (tests).</summary>
    public IReadOnlyList<(int X, int Y, bool Boss, int Guards, int Fed, int State, int Called)> RitualAltarsNow
    {
        get { lock (_lock) return [.. (_ritualAltars ?? []).Select(a => (_objects[a.Altar].GridX, _objects[a.Altar].GridY, a.Boss, a.Guards.Count, a.Fed, (int)a.Step, a.Called.Count))]; }
    }

    private bool RitualAltarReady(int i) => _ritualAltars?.Any(a => a.Altar == i && a.Step == AltarStep.Ready) == true;

    private List<RitualAltar> FindRitualAltars()
    {
        var found = new List<RitualAltar>();
        for (int i = 0; i < _objects.Length; i++)
            if (Poe2RitualAltars.Is(_objects[i].TypePath))
                found.Add(new() { Altar = i, Boss = Poe2RitualAltars.IsBoss(_objects[i].TypePath), Ring = At(Poe2RitualAltars.Ring, i), Light = At(Poe2RitualAltars.Light, i), Field = At(Poe2RitualAltars.ForceField, i),
                    // Finished on an earlier visit to this instance (Poe2RitualAltars.Of).
                    Step = _objects[i].State("current_state") == Poe2RitualAltars.Finished ? AltarStep.Finished : AltarStep.Inactive });
        if (found.Count == 0) return found;
        for (int k = 0; k < _monsters.Count; k++)
        {
            bool made = _dormant[k] && Poe2RitualAltars.IsFabrication(_monsters[k].VarietyId);
            if (_dormant[k] && !made) continue;
            var cell = (_monsters[k].Object.GridX, _monsters[k].Object.GridY);
            var near = found.MinBy(a => Distance(cell, (_objects[a.Altar].GridX, _objects[a.Altar].GridY)))!;
            if (Distance(cell, (_objects[near.Altar].GridX, _objects[near.Altar].GridY)) <= (made ? Poe2RitualAltars.GuardCells : Poe2RitualAltars.FeedCells))
                (made ? near.Extras : near.Guards).Add(k);
        }
        return found;

        int At(string type, int i) => Enumerable.Range(0, _objects.Length).FirstOrDefault(k => string.Equals(_objects[k].TypePath, type, StringComparison.OrdinalIgnoreCase)
            && (_objects[k].GridX, _objects[k].GridY) == (_objects[i].GridX, _objects[i].GridY), -1);
    }

    private List<byte[]> RitualTick(double now)
    {
        if (!Poe2RitualAltars.Enabled || !InWorld) return [];
        var sent = new List<byte[]>();
        if (_ritualAltars is null)
        {
            _ritualAltars = FindRitualAltars();
            // (A level without the boss's altar: he stands there as before, or he would never come.)
            if (!_ritualAltars.Any(a => a.Boss))
                foreach (int king in DormantOf(Act1BossScripts.KingInTheMists)) sent.AddRange(WakeDormant(king, (_monsters[king].Object.GridX, _monsters[king].Object.GridY), now, emerge: false));
        }
        foreach (var a in _ritualAltars) sent.AddRange(RitualTick(a, now));
        return sent;
    }

    private List<byte[]> RitualTick(RitualAltar a, double now)
    {
        var sent = new List<byte[]>();
        switch (a.Step)
        {
            case AltarStep.Inactive or AltarStep.Ready:
                int dead = a.Guards.Count(MonsterDead);
                if (dead > a.Fed)
                {
                    foreach (int k in a.Guards.Where(k => MonsterDead(k) && _ritualFed.Add(k) && !_monsters[k].Killed))
                        sent.Add(SpawnObject(Poe2RitualAltars.BloodPool, new ServerObjectPoe2(Poe2RitualAltars.BloodPool, MonsterCell(k, now).X, MonsterCell(k, now).Y,
                            ["Positioned", "BaseEvents", "Animated", "Transitionable"]).Blob(), now, RitualPoolSeconds).Create);
                    a.Fed = dead;
                    sent.AddRange(ShowProgress(a, RitualFull * dead / a.Guards.Count));
                }
                bool ready = a.Guards.Count - a.Fed <= Poe2RitualAltars.LeftWhenReady(a.Boss) && (!a.Boss || _ritualAltars!.All(o => o.Boss || o.Step == AltarStep.Finished));
                if (a.Step == AltarStep.Inactive && ready) sent.AddRange(RitualGoes(a, AltarStep.Ready));
                break;
            case AltarStep.Active when a.Risen == a.Called.Count && a.Called.All(MonsterDead):
                if (!a.Boss) { sent.AddRange(FinishRitual(a, now)); break; }
                if (a.King < 0)
                {
                    a.KingAt ??= now + KingComesAfter;
                    if (now < a.KingAt) break;
                    a.King = DormantOf(Act1BossScripts.KingInTheMists).FirstOrDefault(-1);
                    if (a.King < 0) { sent.AddRange(FinishRitual(a, now)); break; }
                    var (at, king) = ((_monsters[a.King].Object.GridX, _monsters[a.King].Object.GridY), BossTable.Find(Act1BossScripts.KingInTheMists));
                    // Recorded once: created in his start clip, with no order for it, and his first move 0.65 s after his creation. So his fight begins in this frame.
                    var starts = BornActing(a.King, at, king?.SkillId(IntroStanceEffect), ChangeToStance1Row);
                    sent.AddRange(WakeDormant(a.King, at, now, emerge: false, starts).ToList());
                    if (starts is not null && _bosses.TryGetValue(a.King, out var comes))
                        sent.AddRange(StartFight(a.King, comes, at, Walk.Cell(now), now).Where(m => !IsActionStart(m)).ToList());
                    // Without that: busy for 0.65 s, then his fight begins with an order for the start.
                    else BossBusy(a.King, now + KingStands);
                }
                else if (_bosses.TryGetValue(a.King, out var king) && king.Dead) sent.AddRange(FinishRitual(a, now));
                break;
        }
        return sent;
    }

    // ChangeToStance1 in Animation.dat, the clip of his start (teleport_in_01).
    private const ushort ChangeToStance1Row = 100;
    private readonly HashSet<int> _ritualFed = [];
    private const ushort RitualBlankBuff = 3;   // the buff's number on an altar

    /// <summary>The cells of the finished altars, which stay so in this instance.</summary>
    public IReadOnlyList<(int X, int Y)> FinishedRitualAltars
    {
        get { lock (_lock) return [.. (_ritualAltars ?? []).Where(a => a.Step == AltarStep.Finished).Select(a => (_objects[a.Altar].GridX, _objects[a.Altar].GridY))]; }
    }

    // The ring that is closed while a ritual runs: no way through it for the player, in the client and here.
    private Func<int, int, bool>? WithRitualRing(Func<int, int, bool>? walkable) =>
        !Poe2RitualAltars.Enabled || !_objects.Any(o => Poe2RitualAltars.Is(o.TypePath)) ? walkable : (x, y) =>
        {
            foreach (var a in _ritualAltars ?? [])
                if (a.Blocker is not null && Poe2RitualAltars.RingBlocks(a.Boss, x - _objects[a.Altar].GridX, y - _objects[a.Altar].GridY)) return false;
            return walkable is null || walkable(x, y);
        };

    // The click on a ready altar.
    private List<byte[]> UseRitualAltar(int i, double now)
    {
        if (_ritualAltars?.FirstOrDefault(x => x.Altar == i) is not { Step: AltarStep.Ready } a || _ritualAltars.Any(x => x.Step == AltarStep.Active)) return [];
        var sent = new List<byte[]>();
        if (Buffs.Find("ritual_blank_buff") is { } blank)
            sent.Add(InstanceBuffsPoe2.AddBuff(ServerObjectId(i), RitualBlankBuff, (ushort)blank.Row, aura: (0x57, 2)));   // byte for byte (three of three)
        sent.AddRange(RitualGoes(a, AltarStep.Active));
        var o = _objects[i];
        (a.Blocker, var create) = SpawnObject(Poe2RitualAltars.Blocker, new ServerObjectPoe2(Poe2RitualAltars.Blocker, o.GridX, o.GridY,
            ["Positioned", "BaseEvents", "Animated", "TriggerableBlockage"]) { Shut = true, Pose = new(System.Numerics.Quaternion.Identity, Poe2RitualAltars.BlockerSize(a.Boss), false) }.Blob(), now);
        sent.Add(create);
        sent.AddRange(SetQuestFlags([Poe2RitualAltars.ExitsShut]));
        // Of the league's, those that died at the altars before and its own: 6, 13, 26 and 36; and what this ritual makes.
        a.Called = [.. _ritualAltars.Where(x => x == a || x.Step == AltarStep.Finished).SelectMany(x => x.Guards).Where(k => MonsterDead(k) && Poe2RitualAltars.IsGuard(_monsters[k].VarietyId)), .. a.Extras];
        for (int n = a.Called.Count - 1; n > 0; n--) { int k = _random.Next(n + 1); (a.Called[n], a.Called[k]) = (a.Called[k], a.Called[n]); }
        // The kinds in the recorded order as far as they are there (other guards may have been fought first), the rest in the places left.
        a.Calls = Poe2RitualAltars.Calls[a.Boss ? ^1 : Math.Min(_ritualAltars.Count(x => x.Step == AltarStep.Finished), 2)];
        var left = a.Called;
        var order = a.Calls.Select(c => left.FindIndex(k => string.Equals(_monsters[k].VarietyId, c.Kind, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? TakeAt(left, at) : -1).ToList();
        for (int n = 0; n < order.Count; n++) if (order[n] < 0 && left.Count > 0) order[n] = TakeAt(left, 0);
        a.Called = [.. order.Where(k => k >= 0), .. left];
        for (int n = 0; n < a.Called.Count; n++)
        {
            int number = n;
            double after = n < a.Calls.Count ? a.Calls[n].At : a.Calls[^1].At + (n - a.Calls.Count + 1) * 0.3;
            Schedule(now + RitualCallsAfter + after, t => RitualRaises(a, number, t));
        }
        return sent;
    }

    private static int TakeAt(List<int> from, int at) { int k = from[at]; from.RemoveAt(at); return k; }

    // What a called magic one was before: it is so for that one call.
    private readonly Dictionary<int, Poe2Monster> _ritualPlain = [];

    // Which modifiers the two recorded ones had was not read; here they are drawn as any magic monster's.
    private void RitualRarity(int k, bool magic)
    {
        if (!_ritualPlain.Remove(k, out var plain)) plain = _monsters[k];
        var goes = plain;
        if (magic && plain.Object.Rarity == MonsterRarity.Normal)
        {
            _ritualPlain[k] = plain;
            goes = Poe2MonsterRarity.With(plain, Poe2MonsterRarity.Roll(MonsterMods, plain.VarietyId, plain.Level, MonsterRarity.Magic, _random));
        }
        if (!ReferenceEquals(goes, _monsters[k])) _monsters = [.. _monsters.Select((m, n) => n == k ? goes : m)];
    }

    private IEnumerable<byte[]> RitualRaises(RitualAltar a, int number, double now)
    {
        a.Risen++;
        int k = a.Called[number];
        var o = _objects[a.Altar];
        // Where it was recorded; if nobody can stand there, at the corners of a square round the altar, 42 cells to each side for the first and 27 for the last.
        double half = 42 - 15.0 * number / 35;
        (int X, int Y) cell = (o.GridX, o.GridY);
        bool placed = false;
        if (number < a.Calls.Count && WalkableCell(o.GridX + a.Calls[number].X, o.GridY + a.Calls[number].Y))
            (cell, placed) = ((o.GridX + a.Calls[number].X, o.GridY + a.Calls[number].Y), true);
        for (int tries = 0; tries < 40 && !placed; tries++)
        {
            (int X, int Y) at = (o.GridX + (int)Math.Round((_random.Next(2) * 2 - 1) * (half - _random.Next(8))), o.GridY + (int)Math.Round((_random.Next(2) * 2 - 1) * (half - _random.Next(8))));
            if (!WalkableCell(at.X, at.Y)) continue;
            cell = at;
            break;
        }
        _ritualCalls[k] = (_ritualCalls.GetValueOrDefault(k).Times + 1, now);
        var sent = KeepBackAgain(k, now).ToList();
        RitualRarity(k, number < a.Calls.Count && a.Calls[number].Magic);
        sent.AddRange(WakeDormant(k, StandingCell(k, cell, now), now));
        sent.AddRange(ApplyBuff(MonsterId(k), RitualTaken, RitualTakesAllAfter, now, sourceId: NobodysBuff));
        return sent;
    }

    private List<byte[]> FinishRitual(RitualAltar a, double now)
    {
        var sent = new List<byte[]>();
        uint id = ServerObjectId(a.Altar);
        int before = _ritualAltars!.Count(x => x.Step == AltarStep.Finished);
        if (!a.Boss) sent.Add(InstanceNpcsPoe2.TextAudio(id, RitualVoice, (ushort)(RitualLine + 3 * before)));
        sent.Add(InstanceBuffsPoe2.RemoveBuff(id, RitualBlankBuff));
        sent.AddRange(ClearQuestFlags(Poe2RitualAltars.ExitsShut));
        sent.AddRange(ShowProgress(a, 0, light: false));
        sent.AddRange(RitualGoes(a, AltarStep.Finished));
        var (blocker, light) = (a.Blocker, a.Light);
        Schedule(now + RitualLightGoes, _ => (a.Blocker = null) is null ? RitualGone() : []);
        byte[][] RitualGone() => [.. light >= 0 ? [RemoveWorldObject(ServerObjectId(light))] : Array.Empty<byte[]>(), .. blocker is { } b ? [RemoveWorldObject(b)] : Array.Empty<byte[]>()];
        // "Summon Finn" beside it shows; and the boss's altar counts the finished ones.
        int finn = a.Boss ? -1 : Enumerable.Range(0, _objects.Length).Where(k => string.Equals(_objects[k].TypePath, Poe2QuestObjects.SummonFinnFreythorn, StringComparison.OrdinalIgnoreCase))
            .Where(k => Distance((_objects[k].GridX, _objects[k].GridY), (_objects[a.Altar].GridX, _objects[a.Altar].GridY)) <= Poe2RitualAltars.GuardCells).FirstOrDefault(-1);
        if (finn >= 0) sent.AddRange(RitualObject(finn, o => o.WithHeldState("visible", 1)));
        foreach (var boss in _ritualAltars!.Where(x => x.Boss && x.Step != AltarStep.Finished || x == a && x.Boss))
        {
            sent.AddRange(RitualObject(boss.Altar, o => o.WithState("encounters_finished", before + 1)));
            // The force field goes with the last of the others (it was gone when she next saw the altar; the moment itself was out of her sight).
            if (boss.Field >= 0 && _ritualAltars!.All(x => x.Boss || x.Step == AltarStep.Finished))
            {
                sent.Add(RemoveWorldObject(ServerObjectId(boss.Field)));
                boss.Field = -1;
            }
        }
        return sent;
    }

    // The altar, its ring and its light go into a state; only a ready altar can be clicked.
    private List<byte[]> RitualGoes(RitualAltar a, AltarStep step)
    {
        a.Step = step;
        bool open = step == AltarStep.Ready;
        var sent = new List<byte[]>();
        sent.AddRange(RitualObject(a.Altar, o =>
        {
            o = o.WithState("current_state", (int)step).WithState("interaction_enabled", open ? 1 : 0) with { CannotInteract = !open };
            return a.Boss && step == AltarStep.Finished ? o.WithState("boss_killed", 1) : o;
        }));
        foreach (int k in new[] { a.Ring, a.Light }) if (k >= 0) sent.AddRange(RitualObject(k, o => o.WithState("current_state", (int)step)));
        return sent;
    }

    private IEnumerable<byte[]> RitualObject(int i, Func<ServerObjectPoe2, ServerObjectPoe2> change)
    {
        var before = _objects[i];
        _objects[i] = change(before);
        return InPlaceUpdates(i, before, _objects[i]);
    }

    private IEnumerable<byte[]> ShowProgress(RitualAltar a, double progress, bool light = true)
    {
        yield return RitualProgressOf(ServerObjectId(a.Altar), (float)progress);
        if (a.Ring >= 0) yield return RitualProgressOf(ServerObjectId(a.Ring), (float)progress);
        // The light grows: Positioned's size (its flag 0x20, three factors).
        if (light && a.Light >= 0)
            yield return InstanceProgressionPoe2.ComponentUpdate(ServerObjectId(a.Light), 0, new BlobWriter().U8(0x20).U8(0).U8(0).F32((float)(1 + progress * RitualLightOf)).F32(1).F32(1).ToArray());
    }

    /// <summary>S→C 0x2fe with the one float the official server sends an altar and its ring.</summary>
    internal static byte[] RitualProgressOf(uint objectId, float value)
    {
        var data = new byte[12];
        data[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(1), RitualProgress);
        (data[6], data[7]) = (1, 0x0c);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), value);
        return InstanceGealPoe2.SetVariablesRaw(objectId, data);
    }

    private double RitualExperienceOf(int k) => _ritualCalls.TryGetValue(k, out var call) ? RitualExperience[Math.Min(call.Times, RitualExperience.Length - 1)] : 1;

    private int RitualAdjustDamage(int k, int damage, double now)
    {
        if (damage <= 0 || !_ritualCalls.TryGetValue(k, out var call)) return damage;
        double share = RitualTakesFirst + (1 - RitualTakesFirst) * Math.Clamp((now - call.Born) / RitualTakesAllAfter, 0, 1);
        return Math.Max(1, (int)Math.Round(damage * share));
    }
}
