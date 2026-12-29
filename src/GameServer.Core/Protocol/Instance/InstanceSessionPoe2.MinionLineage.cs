using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The lineage supports of the minions' gems: Brutus' Brain, Tecrod's Revenge, Romira's Requital, Tangmazu's Thurible, Viridi's Lead,
/// Catha's Brilliance and Kurgal's Leash, by the texts of their stats and KeywordPopups (Soul Eater, Recoup, Deflect, Unholy Might).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static int Lineage(Minion m, string stat) => m.TotemRadius > 0 ? 0 : m.Supports?.Stat(stat) ?? 0;

    // What a new minion has of them from the start, once the client knows it.
    private List<byte[]> LineageOnSpawn(Minion m, double now)
    {
        var sent = new List<byte[]>();
        if (Lineage(m, "companion_tangmazu_thurible_visual_effect") != 0) sent.AddRange(ApplyBuff(m.Id, "support_tangmazu_thurible_visuals", double.PositiveInfinity, now));
        if (Lineage(m, BlindAuraRadius) > 0) sent.AddRange(ApplyBuff(m.Id, "cathas_brilliance_visual", double.PositiveInfinity, now));
        return sent;
    }

    private IEnumerable<byte[]> LineageTick(double now) => [.. SoulsTick(now), .. BlindAuraTick(now)];

    // ---- Brutus' Brain ----

    // "Minions from Supported Skills deal no Damage" and "cannot be Damaged": their hits land and do nothing; life can still be taken from them.
    private static bool DealsNoDamage(Minion m) => Lineage(m, "minions_deal_no_damage") != 0;
    private static bool Undamageable(Minion m, double now) => now < m.ImmuneUntil || now < m.StolenGuardUntil || m.SwarmReach > 0 /* its MinionType is Invulnerable */ || Lineage(m, "minions_cannot_be_damaged") != 0;

    // ---- Tecrod's Revenge ----

    // KeywordPopups Soul Eater: 1 % increased Skill Speed a Soul, up to 50, one lost every 0.5 seconds after 4 without a new one: the count
    // and its loss are the covenant's (InstanceSessionPoe2.Covenants.cs, SoulsOf), and so is what they give the speed (MinionSpeedMore).

    // "Minions from Supported Skills gain Soul Eater when their Life is reduced to 0", "gain {0}% increased Attack and Cast Speed ...".
    private static int UndyingSpeed(Minion m, double now) => m.DiesAt is null ? 0
        : Lineage(m, "support_last_gasp_attack_and_cast_speed_+%_while_undying");

    // "Eat the Souls of enemies that die in your Presence": the minion's own, of the base radius.
    private void MinionsEatSoul((int X, int Y) dead, double now)
    {
        foreach (var m in _minions)
            if (m.DiesAt is not null && Lineage(m, "support_last_gasp_minion_soul_eater_while_undying") != 0 && Distance(MinionCell(m, now), dead) <= AreaCells(PresenceRadius))
                (m.Souls, m.AteAt) = (Math.Min(MostSouls, SoulsOf(m, now) + 1), now);
    }

    private List<byte[]> SoulsTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var m in _minions.Where(m => m.Souls > 0 || m.SoulsShown > 0).ToList())
        {
            int souls = SoulsOf(m, now);
            if (souls == m.SoulsShown) continue;
            m.SoulsShown = souls;
            sent.AddRange(souls > 0 ? ApplyBuff(m.Id, "soul_eater", double.PositiveInfinity, now, stacks: souls) : RemoveBuff(m.Id, "soul_eater"));
        }
        return sent;
    }

    // ---- Romira's Requital ----

    // "You Recoup {0}% of Damage taken from Supported Minions' Life this way as Life".
    private void RecoupRedirected(Minion m, int taken, double now)
    {
        if (Lineage(m, "loyalty_%_of_redirected_damage_recouped_as_life_for_owner") is not (> 0 and var share) || !Poe2PassiveStats.LifeRecoveryAllowed(PassiveStatBag())) return;
        if (double.IsNaN(_recoupFrom)) _recoupFrom = now;
        double amount = taken * share / 100.0;
        _recoup.Add(new Recoup { Pool = InstanceCombatPoe2.LifePool, Left = amount, PerSecond = amount / RecoupSeconds });
    }

    // ---- Tangmazu's Thurible ----

    // "Companions from Supported Skills have +{0} to Evasion Rating per 10 Evasion Rating you have", and Deflection Rating: each whole 10 (ours).
    private double LineageEvasion(Minion m, double now) =>
        Lineage(m, "companion_evasion_rating_+_per_10_summoner_evasion_rating") is > 0 and var each ? each * Math.Floor(PlayerEvasion(now) / 10) : 0;

    // What a deflection by the minion leaves of a hit: as the player's (0x142b94f10), 40 % of it prevented.
    private double MinionDeflects(Minion m, int monster, double now)
    {
        if (Lineage(m, "companion_deflection_rating_+_per_10_summoner_deflection_rating") is not (> 0 and var each)
            || _monsters[monster].LevelStats?.Accuracy is not (> 0 and var accuracy)) return 1;
        double chance = DeflectChance(accuracy, each * (DeflectionLocked(now) / 10));
        return chance > 0 && CombatRandom.NextDouble() < chance ? 1 - BaseDamageDeflected / 100.0 : 1;
    }

    // ---- Viridi's Lead ----

    private readonly List<double> _attackCriticals = [];     // the player's critical hits with attacks

    private void NoteAttackCritical(double now)
    {
        _attackCriticals.RemoveAll(at => now - at >= RecentlySeconds);
        _attackCriticals.Add(now);
    }

    // "{0}% increased Critical Hit Chance for each time you've Critically Struck Recently with an Attack, up to {1}%", and Critical Bonus.
    private (int Chance, int Bonus) PerAttackCritical(Minion m, double now)
    {
        if (Lineage(m, "minion_critical_strike_chance_+%_per_recent_attack_crit_up_to_cap") is not (> 0 and var chance)) return default;
        int times = _attackCriticals.Count(at => now - at < RecentlySeconds);
        return (Math.Min(times * chance, Lineage(m, "minion_critical_strike_chance_+%_per_recent_attack_crit_cap")),
            Math.Min(times * Lineage(m, "minion_critical_strike_multiplier_+_per_recent_attack_crit_up_to_cap"), Lineage(m, "minion_critical_strike_multiplier_+_per_recent_attack_crit_cap")));
    }

    // ---- Catha's Brilliance ----

    private const string BlindAuraRadius = "minion_cathas_brilliance_blind_aura_radius";

    // "Minions from Supported Skills Blind Enemies within a {0} metre radius"; the burning is Infernal Legion's. A Blind lasts its own
    // time and is put on again with a second to go (ours).
    private List<byte[]> BlindAuraTick(double now)
    {
        var sent = new List<byte[]>();
        foreach (var m in _minions.Where(m => m.Life > 0 && Lineage(m, BlindAuraRadius) > 0).ToList())
        {
            double radius = AreaCells(Lineage(m, BlindAuraRadius), m.Supports!.RadiusMultiplier) + AreaSlack;
            var at = MinionCell(m, now);
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, at, radius, now) && !HasBuff(MonsterId(i), BlindBuff, now + 1))
                    sent.AddRange(HitWith(m.Elements, m, () => BlindMonster(i, now, m.SkillId)));
        }
        return sent;
    }

    // ---- Kurgal's Leash ----

    private bool _commandMight;
    private double _commandMightUntil = double.NegativeInfinity;

    // "Gain Unholy Might for {0} seconds on Commanding Minions from Supported Skills"; "Minions from Supported Skills gain Unholy Might
    // for {0} seconds when Commanded": those that obey.
    private List<byte[]> MightOnCommand(IReadOnlyList<Minion> obeying, double now)
    {
        var sent = new List<byte[]>();
        foreach (var by in obeying)
            if (Lineage(by, "minion_gain_unholy_might_for_X_ms_on_command") is > 0 and var theirs)
            {
                by.MightUntil = now + theirs / 1000.0;
                sent.AddRange(ApplyBuff(by.Id, UnholyMightBuff, theirs / 1000.0, now));
            }
        if (obeying.Select(by => Lineage(by, "gain_unholy_might_for_X_ms_on_command")).DefaultIfEmpty(0).Max() is not (> 0 and var own)) return sent;
        (_commandMight, _commandMightUntil) = (true, now + own / 1000.0);
        ForgetCombatStats();
        Schedule(_commandMightUntil, CommandMightEnds);
        sent.AddRange(ShowCommandMight(now));
        return sent;
    }

    private List<byte[]> CommandMightEnds(double now)
    {
        if (!_commandMight || now < _commandMightUntil - 1e-6) return [];
        _commandMight = false;
        ForgetCombatStats();
        return [];
    }

    // What a Djinn's and the Corpse Beetles' Commands give, as the skeletons' do (Obey): "when you use a Command Skill" names no minion.
    private List<byte[]> CommandGives(uint skillId, IReadOnlyList<Minion> obeying, double now)
    {
        RevivesOnCommand(skillId, now);
        return [.. MightOnCommand(obeying, now), .. CuresOnCommand(now), .. GainPuppets(PassiveStat(PuppetOnCommand), now), .. ArchonOnCommand(now)];
    }

    // Beside Necromantic Conduit's, which has no end, it is not shown.
    private IEnumerable<byte[]> ShowCommandMight(double now) =>
        _commandMight && !_unholyMight && now < _commandMightUntil ? ApplyBuff(PlayerId, UnholyMightBuff, _commandMightUntil - now, now) : [];
}
