namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The starting commands are GrantedEffects 334, 337, 341, not SkillGems
    // rows. Use the existing chat route until the native sub-skill id is known.
    private static readonly Dictionary<int, int[]> DjinnCost = new()
    {
        [583] = [7, 8, 10, 11, 13, 15, 17, 20, 23, 25, 29, 32, 36, 40, 45, 50, 55, 61, 68, 75],
        [590] = [3, 4, 5, 5, 6, 7, 8, 10, 11, 12, 14, 16, 18, 20, 22, 25, 27, 30, 34, 37],
        [586] = [2, 3, 4, 4, 5, 6, 7, 7, 9, 10, 11, 12, 14, 15, 17, 19, 21, 24, 26, 29]
    };
    private int _bubbleLife;
    private double _chilledUntil, _sliceUntil;
    private bool OnIce(double now) => _chilledUntil > now && Distance(_bubble, Walk.Cell(now)) <= 60;

    private IReadOnlyList<byte[]> DjinnBaseOrder(int row, double now)
    {
        if (!AscendancySkillsOn || _playerLife <= 0 || LeavingTo is not null || _area?.Town == true ||
            !DjinnCost.TryGetValue(row, out var costs) ||
            !_ascendantGrants.TryGetValue(AscendantSkillBase + (uint)row, out var g) || g.Level is < 1 or > 20 ||
            CompanionOf(g.Gem.Effect.Id) is not { } actor) return [];
        if (actor.FreeAt > now || _companionReady.GetValueOrDefault(g.Id) > now)
            return [InstanceShopPoe2.ChatLine("Djinn not ready.")];
        var at = MinionCell(actor, now);
        int index = ClosestCompanionTarget(at, MinionAggro, now);
        if (index < 0 && row != 583) return [InstanceShopPoe2.ChatLine("No nearby enemy.")];
        var goal = row == 583 ? Walk.Cell(now) : MonsterCell(index, now);
        if (!SpendMana(g.Id, costs[g.Level - 1], out var cost)) return [InstanceShopPoe2.ChatLine("Not enough mana.")];
        actor.FreeAt = now + .4 + (row == 583 ? 2 : row == 590 ? .8 : .6);
        _companionReady[g.Id] = now + (row == 583 ? 15 : row == 590 ? 5 : 1);
        Schedule(actor.FreeAt, t =>
        {
            if (!StillCommands(actor, g)) return [];
            if (row == 583)
            {
                _bubble = goal;
                _bubbleLife = _maximumMana * 60 / 100;
                _bubbleUntil = t + 5;
                _waveUntil = t + 4;
                _chilledUntil = 0;
                return [InstanceShopPoe2.ChatLine("Navira's bubble active.")];
            }
            if (row == 590) return DjinnBlast(actor, goal, 30, 1.79, t);
            Schedule(t + 3, u => StillCommands(actor, g)
                ? DjinnBlast(actor, MonsterAliveInWorld(index) ? MonsterCell(index, u) : goal, 20, 2.63, u) : []);
            return [];
        });
        return [.. cost, InstanceSkillsPoe2.ActionStarted(actor.Id, at.X, at.Y, goal.X, goal.Y,
            ActorSkillsPoe2.FirstSkillId, MonsterActionFlags, null, NextActionSequence(actor.Id))];
    }
}
