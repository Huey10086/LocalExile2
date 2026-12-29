using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// What a modifier stolen from a rare monster (Behead, Einhar's Beastrite, Ritual Sacrifice) does beyond its stats. Mods has a player's version of each
/// (PlayerMonster…), most with a daemon of its own; the numbers are the client's texts for the modifiers (KeywordPopups Monster…):
/// <list type="bullet">
/// <item><b>PeriodicEnrage1, 2</b>: 30 % increased damage, 25 % increased skill and movement speed and 33 % less damage taken, for 5 seconds
/// every 10, or always; both together count once;</item>
/// <item><b>HinderAura1</b>: hinders enemies within 3.6 metres;</item>
/// <item><b>TemporalAura1</b>: enemies within 3.2 metres are slowed by 25 % and effects on them expire 40 % slower;</item>
/// <item><b>PreventRecoveryAura1</b>: the life of enemies within 4.2 metres does not recover past half;</item>
/// <item><b>ProximalTangibility1</b>: no hit of an enemy further away than 3 metres damages the player;</item>
/// <item><b>ImmuneAura1, 2</b>: a nova every 12 seconds (the cooldown of EGPlayerMonsterModPeriodImmune) makes allies within 5 metres
/// invulnerable for 5 seconds;</item>
/// <item><b>HealingNova1</b>: a nova heals allies within 5 metres by 5.5 % of their maximum life a second for 4 seconds and takes 60 % of
/// the enemies' recovery rate for as long (<see cref="Poe2MonsterHeals.Nova"/>).</item>
/// </list>
/// Inferred: the periods and the novas begin with the theft; a nova does not act on its bearer, as a monster's does not; an enemy stays
/// hindered up to a second after it has left. MinionsTakeLifeInstead1, StrongerMinions1 and RevivesMinions1, 2 act by the modifier they give
/// a pack's minions (ArchnemesisMinionMod), which the player's versions lack, so they give nothing.
/// Open: a monster's cooldowns under the Temporal Aura (−60 % recovery rate), damage over time from further away than 3 metres, and the
/// daemons that deal damage or lay ground (grounds, beacons, mirages, walls, storms, plants, rocks, barrier, corpses, siphons, shrouds).
/// Their skills are in the client's data (GSPlayerMonsterMod…, GTPlayerMods…), but not built; the size of a walker's grounds is in no file.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string TemporalAuraMod = "MonsterTemporalAura1", HinderAuraMod = Poe2MonsterModEffects.HinderAuraMod;

    /// <summary>The Temporal Aura: percent of action speed, and how much slower effects expire.</summary>
    internal const int BubbleSlow = 25, BubbleExpiry = 40;

    // The radii in area units, ten to the metre.
    private const int BubbleUnits = 32, HinderUnits = 36, RecoveryUnits = 42, NovaUnits = 50, TangibleUnits = 30;
    private const double GuardEvery = 12, GuardSeconds = 5;

    private readonly Dictionary<string, double> _stolenNovas = [];      // when each modifier's next nova is due
    private readonly Dictionary<int, double> _stolenRecoveryUntil = [];

    // The modifiers that do something here for the player who has them, by their stats or by what is above.
    private static readonly HashSet<string> StolenEffects = ["MonsterPeriodicEnrage1", "MonsterPeriodicEnrage2", HinderAuraMod, TemporalAuraMod,
        "MonsterPreventRecoveryAura1", "MonsterProximalTangibility1", "MonsterImmuneAura1", "MonsterImmuneAura2", "MonsterHealingNova1"];

    private static bool HelpsPlayer(Poe2MonsterRarity.Mod mod) => StolenEffects.Contains(mod.Id) || mod.Stats.Any(s => s.Min != 0 && StolenKeys.ContainsKey(s.Stat));

    private bool Stole(string mod, double now) => _stolen.Count > 0 && _stolen.TryGetValue(mod, out var s) && now < s.Until;

    private bool StolenEnrage(double now) => Stole("MonsterPeriodicEnrage2", now)
        || Stole("MonsterPeriodicEnrage1", now) && (now - _stolen["MonsterPeriodicEnrage1"].From) % EnragesEvery < EnragedSeconds;

    private bool InStolenAura(string mod, int i, int units, double now) => Stole(mod, now) && InArea(i, Walk.Cell(now), AreaCells(units), now);

    private bool InStolenBubble(int i, double now) => InStolenAura(TemporalAuraMod, i, BubbleUnits, now);

    // How far the i-th monster's life can recover, and how fast.
    private int StolenRecoveryLimit(int i, int maximum, double now) => InStolenAura("MonsterPreventRecoveryAura1", i, RecoveryUnits, now) ? maximum / 2 : maximum;

    private double StolenRecoveryRate(int i, double now) =>
        MonsterHeals.Nova is { } nova && now < _stolenRecoveryUntil.GetValueOrDefault(i) ? Math.Max(0, 1 + nova.Debuff.Value / 100.0) : 1;

    private bool OutOfStolenReach(int monster, double now) => monster >= 0 && Stole("MonsterProximalTangibility1", now)
        && !InArea(monster, Walk.Cell(now), AreaCells(TangibleUnits), now);

    private static double StolenHealing(Minion m, double now) => now < m.StolenHealUntil ? m.StolenHealPerSecond : 0;

    private List<byte[]> StolenEffectsTick(double now)
    {
        var sent = new List<byte[]>();
        if (_playerLife <= 0) return sent;
        if (Stole(HinderAuraMod, now))
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InStolenAura(HinderAuraMod, i, HinderUnits, now)) sent.AddRange(HinderFor(i, HinderPercent, 1, 0, now));
        foreach (string mod in new[] { "MonsterImmuneAura1", "MonsterImmuneAura2" })
            if (NovaDue(mod, GuardEvery, now))
                foreach (var m in AlliesInNova(now)) m.StolenGuardUntil = Math.Max(m.StolenGuardUntil, now + GuardSeconds);
        if (MonsterHeals.Nova is { } nova && MonsterHeals.Of(nova.Heal) is { } heal && NovaDue(nova.Mod, (nova.CastMs + nova.CooldownMs) / 1000.0, now))
        {
            var (seconds, perMinute) = heal.For(MonsterRarity.Normal);
            foreach (var m in AlliesInNova(now)) (m.StolenHealUntil, m.StolenHealPerSecond) = (now + seconds, m.MaximumLife * perMinute / 100.0 / 60);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, Walk.Cell(now), AreaCells(nova.Debuff.Radius), now)) _stolenRecoveryUntil[i] = now + nova.Debuff.Seconds;
        }
        sent.AddRange(GiveStolen(now));     // the enraged times come and go
        return sent;
    }

    private bool NovaDue(string mod, double every, double now)
    {
        if (!Stole(mod, now)) { _stolenNovas.Remove(mod); return false; }
        if (_stolenNovas.TryGetValue(mod, out double due) && now < due) return false;
        _stolenNovas[mod] = now + every;
        return true;
    }

    private List<Minion> AlliesInNova(double now) =>
        [.. _minions.Where(m => m.Life > 0 && Distance(MinionCell(m, now), Walk.Cell(now)) <= AreaCells(NovaUnits))];
}
