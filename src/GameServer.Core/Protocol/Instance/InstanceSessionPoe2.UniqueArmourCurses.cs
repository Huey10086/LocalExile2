using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The curses that unique armour turns on its wearer, and two rules of single pieces:
/// <list type="bullet">
/// <item>Shackles of the Wretched, "Curses you inflict are reflected back to you" (curses_reflected_to_self): once a curse is on an enemy the
/// wearer has it as well, for as long, with the values it has there before the enemy's own resistance to curses (inferred: the client has no
/// code for it);</item>
/// <item>Soul Mantle, "Inflicts a random Curse on you when your Totems die, ignoring Curse limit"
/// (randomly_cursed_when_totems_die_curse_level): one of the curse gems that a player can cut (not Flammability, Hypothermia and Conductivity: no tier) at the level the stat names. A totem dies when it is killed, at its
/// time's end and when a new one takes its place (of the first game's item, taken over: inferred);</item>
/// <item>Maligaro's Virtuosity, "Your Critical Hit Chance cannot be Rerolled": no luck and no second roll (0x142743ae4 and 0x142743bda);</item>
/// <item>Idle Hands, "You count as on Full Mana while at 90% of maximum Mana or above": 0x1427aedfc, the share to the nearest whole.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private (string Buff, double At) _reflected;
    private bool _mirrorsCurse;

    private IEnumerable<byte[]> ReflectWornCurse(Debuff curse, double now)
    {
        // Atziri's Allure has reflected its own already; a curse that the player reflects onto a monster is none he inflicts.
        if (_mirrorsCurse || CurseSupport(curse, "curses_reflected_to_self") != 0) return [];
        if (curse.Kind != Poe2SkillKinds.Kind.Curse || curse.Buff is not { } buff || _reflected == (buff, now) || !WornFlag("curses_reflected_to_self")) return [];
        _reflected = (buff, now);      // one cast, however many enemies it takes
        return CurseOnSelf(curse, now, ignoresLimit: false);
    }

    private IEnumerable<byte[]> CurseOnSelf(Debuff curse, double now, bool ignoresLimit)
    {
        if (curse.Buff is not { } buff || Buffs.Find(buff) is not { } row) return [];
        return CursePlayer(buff, curse.Until - now, [.. row.Stats.Zip(curse.Shown(1))], now, PlayerId, ignoresLimit);
    }

    private IEnumerable<byte[]> CurseOfDeadTotem(Minion m, double now)
    {
        if (m.TotemRadius <= 0 || !Poe2PassiveStats.Enabled || S(PassiveStatBag(), "randomly_cursed_when_totems_die_curse_level") is not (> 0 and var level)) return [];
        var gems = _gemTable.Gems.Where(g => Poe2SkillKinds.Of(g.Effect.Id)?.Kind == Poe2SkillKinds.Kind.Curse && g.CutFrom(0) && g.At(level)?.Combat is not null)
            .DistinctBy(g => g.Effect.Id).OrderBy(g => g.Effect.Id, StringComparer.Ordinal).ToList();
        if (gems.Count == 0) return [];
        var gem = gems[_random.Next(gems.Count)];
        var combat = gem.At(level)!.Combat!;
        double seconds = combat.Stat("base_skill_effect_duration", 6000) / 1000.0;
        return CurseOnSelf(CurseDebuff(gem.Effect.Id, Poe2SkillKinds.Of(gem.Effect.Id)!, combat, now + seconds, seconds), now, ignoresLimit: true);
    }

    private bool CriticalRerolls => !WornFlag("critical_strike_chance_cannot_be_rerolled");}
