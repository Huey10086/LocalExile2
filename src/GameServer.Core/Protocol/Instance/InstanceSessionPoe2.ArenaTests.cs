using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The tests of the Trial of the Ancestors (<see cref="Poe2ArenaTests"/>): their monsters are kept back with the area's
/// and come wave by wave.</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The area's tests, where the level has them.</summary>
    public IReadOnlyList<Poe2ArenaTests.Placed> ArenaTests { get; init; } = [];

    // The wave each started test is at, by its index; -1 once it is passed. A new visit starts it again.
    private readonly Dictionary<int, int> _testWaves = [];

    // The clicked objects that start a test (Poe2ArenaTests.Test.Use), until its tick.
    private readonly HashSet<string> _usedForTests = new(StringComparer.OrdinalIgnoreCase);

    private void StartArenaTest(string used)
    {
        if (ArenaTests.Any(t => string.Equals(t.Test.Use, used, StringComparison.OrdinalIgnoreCase))) _usedForTests.Add(used);
    }

    // The fallen Karui (FallenKaruiBase.ot) are created unseen: visible 1 fades them in, 2 takes the fade's effect off again.
    private readonly List<(int Monster, double At)> _fadingIn = [];

    private IEnumerable<byte[]> ArenaTestTick(double now)
    {
        foreach (var due in _fadingIn.Where(f => now >= f.At).ToList())
        {
            _fadingIn.Remove(due);
            foreach (var m in SetMonsterState(due.Monster, Poe2ArenaTests.Visible, 2)) yield return m;
        }
        for (int t = 0; t < ArenaTests.Count; t++)
        {
            var (test, cx, cy, _) = ArenaTests[t];
            if (!_testWaves.TryGetValue(t, out int wave))
            {
                if (_playerLife <= 0 || !test.Starts(_questFlags)) continue;
                var (x, y) = Walk.Cell(now);
                if (test.Use is not null && _usedForTests.Remove(test.Use)) { }
                else if (test.Use is not null && (test.Resume is not { } begun || !_questFlags.Contains(begun))) continue;
                else if (Math.Abs(x - cx) > Poe2ArenaTests.Radius || Math.Abs(y - cy) > Poe2ArenaTests.Radius) continue;
                if (test.Started.Length > 0) foreach (var m in SetQuestFlags(test.Started)) yield return m;
                foreach (var m in ChangeTotem(t, o => o.WithHeldState(test.Active.State, test.Active.Value))) yield return m;
                _testWaves[t] = wave = 0;
                foreach (var m in WakeWave(t, wave, now)) yield return m;
            }
            if (wave < 0) continue;
            // A wave that the data cannot fill has nobody to kill: it never holds the test up.
            while (!WaveOf(t, wave).Any(k => _dormant[k] || _monsterLife[k] > 0) && ++wave < test.Waves.Length)
                foreach (var m in WakeWave(t, wave, now)) yield return m;
            _testWaves[t] = wave;
            if (wave < test.Waves.Length) continue;
            _testWaves[t] = -1;
            foreach (var m in ChangeTotem(t, o => Poe2ArenaTests.Finished(o, test))) yield return m;
            if (test.Drop is { } drop) foreach (var m in DropQuestItemAt(cx, cy, drop)) yield return m;
            if (test.Passed.Length > 0) foreach (var m in SetQuestFlags([test.Passed])) yield return m;
        }
    }

    private IEnumerable<int> WaveOf(int test, int wave) =>
        Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k].ArenaWave is { } w && w.Wave == wave && w.Controller == (ArenaTests[test].X, ArenaTests[test].Y));

    private IEnumerable<byte[]> WakeWave(int test, int wave, double now)
    {
        foreach (int k in WaveOf(test, wave).ToList())
        {
            var at = (_monsters[k].Object.GridX, _monsters[k].Object.GridY);
            foreach (var m in WakeDormant(k, ArenaTests[test].Test.Waves[wave].Pack ? StandingCell(k, at, now) : at, now)) yield return m;
            if (_monsters[k].Object.State(Poe2ArenaTests.Visible) is null) continue;
            foreach (var m in SetMonsterState(k, Poe2ArenaTests.Visible, 1)) yield return m;
            _fadingIn.Add((k, now + Poe2ArenaTests.FadeSeconds));
        }
    }

    private IEnumerable<byte[]> ChangeTotem(int test, Func<ServerObjectPoe2, ServerObjectPoe2> change)
    {
        if (Poe2ArenaTests.TotemOf(_objects, ArenaTests[test]) is not (>= 0 and var i)) yield break;
        var before = _objects[i];
        _objects[i] = change(before);
        foreach (var m in InPlaceUpdates(i, before, _objects[i])) yield return m;
    }
}
