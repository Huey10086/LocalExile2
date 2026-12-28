using System.Diagnostics;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    // A pack's death played once at the start (Poe2WarmUp), on a thread below the others: a login during it is served first.
    // Game_POE2_WARM_UP=0 leaves it out, to measure the first pack without it.
    // The runtime compiles a method for speed only after 30 calls (its default), and a round has one full use of a skill: with two
    // rounds the player's first dozen shots ran the slow code (31 to 45 ms each, live 2026-12-26).
    const int WarmUpRounds = 32;

    static void StartPoe2WarmUp()
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_WARM_UP") == "0") return;
        new Thread(() =>
        {
            long start = Stopwatch.GetTimestamp();
            try
            {
                int died = Poe2WarmUp.Run(new(Poe2ItemTypes.Value, Poe2GemTable.Value, Poe2ModTable.Value, Poe2PassiveNodes.Value, Poe2Varieties.Value,
                    Poe2MonsterLevels.Value, Poe2Experience.LevelStarts, session =>
                    {
                        session.Buffs = Poe2BuffTable.Value;
                        session.Uniques = Poe2Uniques.Current.DropPool(Poe2ItemTypes.Value);
                        session.MonsterLevels = Poe2MonsterLevels.Value;
                        session.SetUpPassiveRules(Poe2PassiveTreeTable.Value, Poe2PassiveRulesOn, Poe2AscendancyOn, Poe2PassiveDamageOn);
                    }, monster => WithKit(monster, Poe2MonsterSkillTable.Value) ?? monster), rounds: WarmUpRounds, sent: messages => { foreach (var message in messages) _ = DescribePoe2(message); });
                Console.WriteLine($"[gateway] warm-up: {died} monsters in {Stopwatch.GetElapsedTime(start).TotalSeconds:0.0} s");
            }
            // It only saves a pause: without it the server runs as before.
            catch (Exception e) { Console.WriteLine($"[gateway] warm-up: {e.GetType().Name}: {e.Message}"); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "warm-up" }.Start();
    }
}
