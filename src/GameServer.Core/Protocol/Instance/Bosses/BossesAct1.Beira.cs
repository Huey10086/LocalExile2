namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Beira's fight as two recordings of the official server show it (27 and 28 Dec 2026, build 1.0.1; PORTING-POE2.md, "Beira as recorded").
/// <c>Game_POE2_BEIRA_RECORDED=0</c>: the script from the guides, as before.
/// </summary>
public static class BeiraRecordedPoe2
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BEIRA_RECORDED") != "0";
}

public static partial class Act1BossScripts
{
    static BossScriptPoe2 BeiraRecorded => BeiraByGuides with
    {
        // Recorded: one action follows the other at once (18 of 19), and she never walked, with the player up to 86 cells off: so the arena reaches that far (ours).
        Rest = _ => 0,
        Arena = new BossArenaPoe2 { RadiusCells = 95, ResetAfterSeconds = 8 },
        // The life each was seen first at: at the latest from there; her data names no threshold. The wolves were her first action below it in both fights (87.1 and
        // 85.6 %; the actions before had begun at 100 and 97.2), and again one action after they were ready: three choices of four, which the weight 40 gives.
        Phases =
        [
            new BossPhasePoe2("one", EnterBelow: 1.0) { Moves = BeiraRecordedMoves },
            new BossPhasePoe2("wolves", EnterBelow: 0.87) { States = [("raising_wolves", 1)], Moves = [.. BeiraRecordedMoves, BeiraWolfSummon with { Weight = 40 }] },
            new BossPhasePoe2("spikes", EnterBelow: 0.81)
            {
                Moves =
                [
                    .. BeiraRecordedMoves, BeiraWolfSummon with { Weight = 40 },
                    BeiraRunes("GTCarrionCroneIceSpikeField", around: BossAim.Self, count: 18, spreadCells: 32, cooldown: 15, weight: 2),
                    // Seen once, at 51 % and from 49 cells; from 80 % as before.
                    BossMovePoe2.Custom("GTCarrionCroneFrostWaves", BeiraFrostWaves, weight: 1, cooldown: 11, maxCells: 50),
                    // Never seen in this fight; as before.
                    BossMovePoe2.Cone("HagExpandingConeTest", rangeCells: 35, halfAngle: 30, delaySeconds: 0, weight: 1, cooldown: 8).Spell(2.5),
                ],
            },
        ],
    };

    // The weights are ours, by the recorded counts of 20 actions: the spears eight times (from 10 to 79 cells), the shards four (22 to 56), the bursting corpses twice (42 and 62, her
    // first action), the runes round the player once (from 86). Never seen: her staff (she was never nearer than 10 cells), as before.
    static BossMovePoe2[] BeiraRecordedMoves =>
    [
        BossMovePoe2.Melee("MeleeAtAnimationSpeedUnique", weight: 2),
        BeiraIceSpears(weight: 4).Tune(max: 90),
        BeiraIcicleCleave.Tune(max: 60),
        BeiraRunes("GTCarrionCroneIceSpikeFieldEnemyTargeted", around: BossAim.Target, count: 9, spreadCells: 16, cooldown: 10, weight: 1).Tune(max: 90),
        BeiraCorpsesRecorded,
    ];

    /// <summary>
    /// "Be still!": at her clip's detonate_corpses two of the corpses within 50 cells of the player burst after 2 s. ExecuteGEAL row 235 has the 50, HagBossDetonateDead
    /// the two (upheaval_number_of_spikes) and the 2000 ms. Recorded: one burst where one lay within 50 cells of the player, two of the five the other time (not the
    /// nearest: drawn at random here), each gone 2.61 to 2.63 s after her action. The dead wolves of her arena count. On each corpse the server puts an object for 2 s
    /// (the pale ball), and another for 2 s as it bursts; the client refuses the skill as an action of its own.
    /// </summary>
    static BossMovePoe2 BeiraCorpsesRecorded => BossMovePoe2.Custom("EGCarrionCroneCorpseDetonate", (b, cast) =>
    {
        double at = cast.Start + (b.SkillEventSeconds("EGCarrionCroneCorpseDetonate", "detonate_corpses") is [var s, ..] ? s : 0.614);
        var damage = SpellDamage(b, 12.5);
        double area = 1 + (b.SkillData(CorpseBurst)?.Stat("active_skill_area_of_effect_radius_+%_final") ?? -20) / 100.0;
        b.Schedule(at, t =>
        {
            if (!b.MonsterAlive(b.Index)) return [];
            var near = b.CorpsesWithin(b.PlayerCell(t), CorpseReach, t).ToList();
            var sent = new List<byte[]>();
            for (int k = 0; k < 2 && near.Count > 0; k++)
            {
                int corpse = near[b.Random.Next(near.Count)];
                near.Remove(corpse);
                b.TakeCorpse(corpse);
                var cell = b.CorpseCell(corpse, t);
                sent.Add(b.ShowEffect(CorpseBall, cell, t, 2));
                b.Schedule(t + 2, u => [b.ShowEffect(CorpseIce, cell, u, 2), .. b.HitAs(CorpseBurst, () => b.HitCircle(cell, World.CorpseBlast.RadiusBase * area, damage, u)), b.RemoveCorpse(corpse)]);
            }
            return sent;
        });
        return [];
    }, weight: 3, cooldown: 10, maxCells: 90) with { When = (b, now) => b.CorpsesWithin(b.PlayerCell(now), CorpseReach, now).Count > 0 };

    // MiscAnimated MonsterDetonateDeadAreaRuneIce and MonsterDetonateDeadAreaBlastIce.
    const string CorpseBall = "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceCorpse_Explode_Cast.ao",
        CorpseIce = "Metadata/Effects/Spells/monsters_effects/Act1_FOUR/CarrionCrone/IceCorpse_Explode.ao";
    const string CorpseBurst = "HagBossDetonateDead";
    const double CorpseReach = 50;
}
