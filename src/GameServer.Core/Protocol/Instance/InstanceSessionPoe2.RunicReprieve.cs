using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Runic Reprieve (build 27491293): "Channelling to create a protective bubble all around you, Blocking Hits against you. While
/// Channelling this Skill, you cannot be Light Stunned by Hits you Block, and damage you take from Hits is also removed from Runic Ward.
/// Blocking Hits this way causes you to accumulate Heavy Stun buildup. You cannot recover Runic Ward while this Skill is active."
/// <list type="bullet">
/// <item>It starts with the current ward at rune_ward_requires_%_maximum_ward_to_perform of the maximum or more. The client asks before
/// it starts the action (0x141c73be0, called at 0x141c19dc5 beside the costs), not while it goes on.</item>
/// <item>The share taken of a blocked hit is base_block_%_damage_taken, the stat of its buff rune_ward_bubble, with the skill's
/// rune_ward_block_%_damage_taken. The client adds it to the other sources (0x1427c8aa0: that stat and, while blocking so,
/// block_%_damage_taken_while_active_blocking).</item>
/// <item>non_ward_damage_taken_from_blocked_hits_is_taken_to_ward_as_well: the ward loses what the energy shield, mana and life lost by
/// the hit. No code of the client reads the stat, so that this is after every reduction is inferred from its name.</item>
/// </list>
/// The buff itself waits for the lab (Game_POE2_UNTRIED=rune_ward_bubble); the player's stats are told without it.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string RunicReprieve = "RunicReprievePlayer", WardBubble = "rune_ward_bubble",
        AlsoToWard = "non_ward_damage_taken_from_blocked_hits_is_taken_to_ward_as_well";

    /// <summary>Whether the bubble of Runic Reprieve is up.</summary>
    public bool WardBubbleUp { get { lock (_lock) return InBubble; } }

    private bool InBubble => _block is { Effect.Id: RunicReprieve };

    private static void RegisterRunicReprieve(SkillRegistryPoe2 registry) =>
        registry.Add(RunicReprieve, new SkillBehaviourPoe2((s, cast) => [.. s.RaiseBlock(cast), .. s.BubbleStats(cast.Now)])
        {
            Echo = false, WhileMoving = true, Release = (s, cast) => [.. s.LowerBlock(cast), .. s.BubbleStats(cast.Now)],
            ReAim = (s, cast) => { if (s._block is { } up) s._block = up with { Aim = cast.Aim }; return []; },
            Seconds = cast => (cast.Effect?.Sets?[0].Stats.GetValueOrDefault("base_minimum_channel_time_ms") ?? 0) / 1000.0,
        });

    private bool BubbleRefused(uint skillId) => GemOf(skillId)?.Gem.Effect is { Id: RunicReprieve, Sets: [var main, ..] }
        && _playerWard < _maximumWard * main.Stats.GetValueOrDefault("rune_ward_requires_%_maximum_ward_to_perform") / 100.0;

    private int BubbleStat(string id) => InBubble && GemCombat(_block!.SkillId) is { } combat ? _block.Effect!.Stat(combat, 0, id) : 0;

    // The stats of the bubble while it is up, however it ends (let go, a heavy stun, another skill, death).
    private IEnumerable<byte[]> BubbleStats(double now)
    {
        if (InBubble && !BlockStands(_block!, now)) _block = null;
        if (!InBubble) return _spiritStats.ContainsKey(RunicReprieve) ? [.. GiveSpiritStats(RunicReprieve, now), .. RemoveBuff(PlayerId, WardBubble)] : [];
        bool up = _spiritStats.ContainsKey(RunicReprieve);
        return
        [
            .. GiveSpiritStats(RunicReprieve, now, ("base_block_%_damage_taken", Poe2Build.Stat(0x2287), BubbleStat("rune_ward_block_%_damage_taken")), ("cannot_recover_ward", Poe2Build.Stat(0x61a9), 1)),
            .. up ? [] : ApplyBuff(PlayerId, WardBubble, double.PositiveInfinity, now, _block!.SkillId),
        ];
    }

    // What of a blocked hit the player takes, percent; the second stat counts while the shield or the bubble is up (0x1427c8aa0).
    private int BlockedTakenPercent(double now)
    {
        var s = CombatStatsLocked(now);
        return Poe2PassiveStats.Block(s).TakenPercent + (ActiveBlocking && Poe2PassiveStats.Enabled ? S(s, "block_%_damage_taken_while_active_blocking") : 0);
    }

    private int PlayerPools => _playerEnergyShield + _playerMana + _playerLife;

    // A hit the bubble blocked has taken this much of the pools beside the ward.
    private IEnumerable<byte[]> BubbleLosesWard(int taken, double now)
    {
        int lost = _block?.Effect?.Sets?[0].Flags.Contains(AlsoToWard) == true ? Math.Min(taken, _playerWard) : 0;
        if (lost <= 0) return [];
        _playerWard -= lost;
        measure?.Emit("pool", now, null, PlayerId, new { pool = "ward", cause = "blocked", before = _playerWard + lost, after = _playerWard, maximum = _maximumWard, lost });
        return [WardUpdate()];
    }
}
