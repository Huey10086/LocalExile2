using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What items and passives say of raised zombies, undead minions, consumed corpses and the minions' death and revival, each by
/// its text in the client's stat descriptions.</summary>
public sealed partial class InstanceSessionPoe2
{
    // "Raise Zombie does not Consume a Corpse or Power Charge".
    private bool ZombiesAreFree => PassiveStat("raise_zombie_does_not_consume_corpse_or_power_charge") > 0;

    // "Undead Minions cannot be killed": what would kill one leaves it at one point of life.
    private int UndeadLeft(Minion m, int life) => life > 0 || !IsUndead(m) || PassiveStat("undead_minions_cannot_die") <= 0 ? life : 1;

    // "Undead Minions deal {0}% more damage per 5% of maximum Life they have missing".
    private double UndeadMore(Minion m) => PassiveStat("undead_minions_damage_+%_final_per_5%_of_maximum_life_missing") is not 0 and var each && IsUndead(m)
        ? Math.Max(0, 1 + each * (int)Math.Floor(20.0 * (m.MaximumLife - Math.Max(0, m.Life)) / m.MaximumLife + 1e-9) / 100.0) : 1;

    // One of the player's minions was killed: "Recover {0}% of maximum Runic Ward when one of your Reviving Minions is Killed".
    // ("{0} Physical Damage taken on Minion Death": no hit, so armour does not count; inferred.)
    private IEnumerable<byte[]> OnMinionKilled(Minion m, double now)
    {
        GainMinionDeathEnergy(m, now);
        if (PassiveStat("physical_damage_taken_on_minion_death") is > 0 and var hurts)
            foreach (var msg in GroundDamagePlayer(hurts, now)) yield return msg;
        if (!m.Persistent || PassiveStat("recover_x%_of_maximum_ward_on_persistent_minion_death") is not (> 0 and var share) || _maximumWard <= 0 || _playerWard >= _maximumWard) yield break;
        _playerWard = Math.Min(_maximumWard, _playerWard + (int)Math.Round(_maximumWard * share / 100.0, MidpointRounding.AwayFromZero));
        yield return WardUpdate();
    }

    // The player's minions that are up: no totems and images; an offering's spike is one ("Offering Skills are themselves damageable
    // Minions", KeywordPopups Offering).
    private IEnumerable<Minion> ActiveMinions(double now) => _minions.Where(m => m is { Life: > 0, IsTotem: false, Illusion: null } && now < m.Expires);

    // A stat "... per Undead Minion".
    private int PerUndead(IReadOnlyDictionary<string, int> s, string stat, double now) => S(s, stat) is not 0 and var each ? each * ActiveMinions(now).Count(IsUndead) : 0;

    // The percent of a life flask's recovery the minions get too: the flask's own, and "Your Life Flask also applies to your Minions".
    private int LifeFlaskToMinions(IReadOnlyDictionary<string, int> flask, IReadOnlyDictionary<string, int> stats) =>
        flask.GetValueOrDefault("local_flask_minion_heal_%") + (stats.GetValueOrDefault("your_life_flasks_also_apply_to_your_minions") != 0 ? 100 : 0);

    private bool IsSpectre(Minion m) => m.SkillId != 0 && GemOf(m.SkillId)?.Gem.Effect.Id == SpectreEffect;

    // "Minions in your Presence have Onslaught while you are on Low Runic Ward", as long as both hold.
    private bool OnslaughtOfLowWard(Minion m, double now) => _maximumWard > 0 && _playerWard <= _maximumWard * LowWardFraction
        && PassiveStat("minions_in_presence_have_onslaught_while_you_are_on_low_ward") != 0 && Distance(MinionCell(m, now), Walk.Look(now)) <= PresenceCells();

    // "Take Physical Damage equal to {0}% of your maximum Life plus maximum Energy Shield when you Raise a Zombie".
    private IEnumerable<byte[]> ZombieHurts(double now) => PassiveStat("raise_zombie_self_physical_damage_%_of_maximum_life_and_energy_shield") is > 0 and var share
        ? GroundDamagePlayer((int)Math.Round((_maximumLife + _maximumEnergyShield) * share / 100.0, MidpointRounding.AwayFromZero), now) : [];

    // "-{0} seconds to Minion Revival timer when you cast Bunkerbuster": the minions that revive by a time of their own too.
    private IEnumerable<byte[]> BunkerbusterRevives(uint skillId)
    {
        if (PassiveStat("minion_resummon_time_ms_removed_on_bunkerbuster_use") is not (not 0 and var ms) || GemOf(skillId)?.Gem.Effect.Id != "BunkerbusterPlayer") return [];
        double seconds = Math.Abs(ms) / 1000.0;
        _reviveAt -= seconds;
        for (int i = 0; i < _resummons.Count; i++) if (_resummons[i].Item3) _resummons[i] = (_resummons[i].Item1, _resummons[i].Item2 - seconds, true);
        return [];
    }

    // "Spells you cast remove {0}% of your maximum Life from a nearby Minion to deal {1}% more Damage": the nearest in the Presence.
    // One with less life dies of it: the wand takes all of the player's and names the kill (Raise Husk). A channel's repeats are one use.
    private readonly HashSet<uint> _drainingSpells = [];
    private IEnumerable<byte[]> SpellDrains(uint skillId, double now)
    {
        int share = PassiveStat("spells_remove_%_of_maximum_life_from_a_nearby_minion");
        if (share <= 0 || GemOf(skillId)?.Gem.Effect.Is("Spell") != true || Channels(skillId)) return [];
        _drainingSpells.Remove(skillId);
        int life = _maximumLife * share / 100;
        var player = Walk.Cell(now);
        double reach = PresenceCells();
        if (ActiveMinions(now).Where(m => m is { DiesAt: null, Spike: null } && Distance(MinionCell(m, now), player) <= reach)
            .MinBy(m => Distance(MinionCell(m, now), player)) is not { } drained) return [];
        _drainingSpells.Add(skillId);
        var fell = MinionCell(drained, now);
        var sent = HurtMinion(drained, life, now).ToList();
        if (drained.Life <= 0) sent.AddRange(RaiseHusk(fell, now));   // "Trigger Raise Husk if a Minion is killed this way"
        return sent;
    }

    private double DrainedMore(uint skillId) => _drainingSpells.Contains(skillId) ? 1 + PassiveStat("spells_deal_%_more_damage_when_life_removed_from_a_nearby_minion") / 100.0 : 1;
}
