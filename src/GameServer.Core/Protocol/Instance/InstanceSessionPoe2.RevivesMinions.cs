using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The rare monster's affix that lets its pack stand up again (Mods MonsterRevivesMinions1 and 2: no stat in the data says what they do).
/// Recorded on the official server, 28 Dec, 1.0.1, ONE rare one (G1_13_1, four soldiers with it): while it lived each of them stood up where it
/// lay 1.976 to 1.985 s after its death, with full life (8 of 8, each twice), and from the first time on gave no drops and no experience
/// (monster_no_drops_or_experience is set on it then). After its death none did (4 of 4).
/// <para>Not known: one that lies there when the rare one dies (here it stays down, ours). Not made: the shape
/// Metadata/Monsters/MonsterMod/RevivingMinions, which the official server puts with each of them, and the rising itself: the body goes and
/// the monster stands there.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Env <c>Game_POE2_REVIVES_MINIONS</c>, on unless "0".</summary>
    public static bool RevivesMinions { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_REVIVES_MINIONS") != "0";
    public const double RevivedAfterSeconds = 1.98;

    private void RevivedByRare(int i, double now)
    {
        if (!RevivesMinions || _monsters[i].RevivalBand is not { } band || _monsters[i].Rolled?.Rarity == MonsterRarity.Rare) return;
        if (Enumerable.Range(0, _monsters.Count).FirstOrDefault(k => _monsters[k].RevivalBand == band && _monsters[k].Rolled?.Rarity == MonsterRarity.Rare, -1) is not (>= 0 and var rare)) return;
        Schedule(now + RevivedAfterSeconds, t => MonsterDead(i) && MonsterAlive(rare) && !_usedCorpses.Contains(i) && _playerLife > 0 ? StandsUpAgain(i, t) : []);
    }

    private IEnumerable<byte[]> StandsUpAgain(int i, double now)
    {
        var (x, y) = MonsterCell(i, now);
        yield return InstanceProtocolPoe2.RemoveObject(MonsterId(i));
        ForgetMonster(i);
        _usedCorpses.Remove(i);
        _contagiousCorpses.Remove(i);
        _noRewards.Add(i);
        _monsterLife[i] = (int)_monsters[i].Object.Life;
        var s = _monsterStates[i];
        (s.Hit, s.FreeAt, s.NextDecision) = (null, now, now);
        s.Walk.Place((x, y), now);
        foreach (var m in MonsterCreated(i, CurrentObject(i) with { GridX = x, GridY = y })) yield return m;
    }
}
