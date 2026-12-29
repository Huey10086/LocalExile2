using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skeleton gems' Command skills: a second skill of the gem (<see cref="HandRules"/>, <c>skill_is_command</c>) that costs mana
/// and "will cause one of your Minions to carry out the Command" (KeywordPopups Command). The client finds the minion's part as the
/// first of its skill records with <c>is_commandable_skill</c> (0x141c7daa0), so the minions carry their varieties' skills
/// (<see cref="Poe2MonsterSkills.Equip"/>), whose cooldown each minion has for itself.
/// <para>Ours: of the minions that are ready, the one nearest the aim obeys, from where it stands
/// (<c>minions_do_not_move_to_skill_target</c>), and its skill works at its clip's contact.</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static HandRule CommandRule(string summon, string command, CommandEffect effect) => new(summon, command,
        Release: (s, cast, now) => s.Obey(cast, effect, now), Ready: (s, now) => s.Commandable(summon, now).Count > 0);

    private delegate IEnumerable<byte[]> CommandEffect(InstanceSessionPoe2 s, Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, HandSkill hand, double now);

    private static HandRule[] CommandRules() =>
    [
        .. DjinnRules(),
        CommandRule("SummonSkeletalReaversPlayer", "CommandSkeletalReaversPlayer", (s, by, skill, _, _, _, now) => s.Enrage(by.SkillId, skill, now)),
        CommandRule("SummonSkeletalBrutesPlayer", "CommandSkeletalBrutesPlayer", (s, by, skill, _, _, _, now) => s.ShatteringRoar(by, skill, now)),
        CommandRule("SummonSkeletalFrostMagesPlayer", "CommandSkeletalFrostMagePlayer", (s, by, skill, aim, _, _, now) => s.IceArmour(by, skill, aim, now)),
        CommandRule("SummonSkeletalStormMagesPlayer", "CommandSkeletalStormMagePlayer", (s, by, skill, aim, _, _, now) => s.DeathStorm(by, skill, aim, now)),
        CommandRule("SummonSkeletalArsonistsPlayer", "CommandSkeletalArsonistPlayer", (s, by, skill, aim, target, hand, now) => s.ExplosiveDemise(by, skill, aim, target, hand, now)),
        CommandRule("SummonSkeletalSnipersPlayer", "CommandSkeletalSniperPlayer", (s, by, skill, aim, _, _, now) => s.GasShot(by, skill, aim, now)),
        // The companions' (InstanceSessionPoe2.CompanionMoves.cs).
        CommandRule("SummonAzmerianWolfPlayer", "CommandPackleaderPlayer", (s, by, skill, aim, _, _, now) => s.EternalHunt(by, skill, aim, now)),
        CommandRule("SummonMistRavenPlayer", "CommandMistRavenPlayer", (s, by, skill, aim, _, _, now) => s.MirrorBreaker(by, skill, aim, now)),
        CommandRule(FlockEffect, "CommandMadFlightPlayer", (s, by, skill, aim, _, hand, now) => s.MadFlight(by, skill, aim, hand, now)) with
            { Ready = (s, now) => s.Commandable(FlockEffect, now).Count > 0 && s.FlightReady() },   // InstanceSessionPoe2.RavenFlock.cs
        CommandRule(Poe2SkillKinds.SupportingFire, "CommandDeathFromAbovePlayer", (s, by, skill, aim, target, _, now) => s.DeathFromAbove(by, skill, aim, target, now)),   // InstanceSessionPoe2.SupportingFire.cs
    ];

    private List<Minion> Commandable(string summon, double now) => SocketedSkill(summon) is not uint id ? []
        : [.. _minions.Where(m => m.SkillId == id && m.Life > 0 && m.Monster.Kit?.Command is not null && now >= m.CommandAt && !MinionFrozen(m, now))];

    // The seconds until one of the skill's minions can obey again; null when it has none that could.
    private double? CommandReadyIn(string summon, double now) => SocketedSkill(summon) is not uint id ? null
        : _minions.Where(m => m.SkillId == id && m.Life > 0 && m.Monster.Kit?.Command is not null).Select(m => (double?)Math.Max(0, m.CommandAt - now)).Min();

    private IEnumerable<byte[]> Obey(SkillCastPoe2 cast, CommandEffect effect, double now)
    {
        if (HandSkillOf(cast.SkillId) is not { } hand) yield break;
        (int X, int Y) aim = cast.Target is uint t && (TargetCell(t, now) is { } cell) ? cell : (cast.From.X + cast.Aim.X, cast.From.Y + cast.Aim.Y);
        if (Commandable(hand.Rule.Reservation, now).MinBy(m => Distance(MinionCell(m, now), aim)) is not { } by) yield break;
        var skill = by.Monster.Kit!.Command!;
        by.CommandAt = now + CommandCooldown(by, skill);
        RevivesOnCommand(cast.SkillId, now);
        foreach (var might in MightOnCommand([by], now)) yield return might;
        foreach (var cured in CuresOnCommand(now)) yield return cured;
        foreach (var stack in GainPuppets(PassiveStat(PuppetOnCommand), now)) yield return stack;
        foreach (var gained in ArchonOnCommand(now)) yield return gained;
        if (IsSquad(by)) by.Walk.Place(Walk.Cell(now), now);
        var at = MinionCell(by, now);
        if (by.Walk.Stop(now) is { } stop) yield return SendWalk(by.Id, by.Walk, stop, now);
        ushort sequence = NextActionSequence(by.Id);
        double contact = skill.CastSeconds * ContactPoint, seconds = skill.CastSeconds;
        if (ClockedAction(by.Monster, skill.Animation, at, aim, (int)Math.Round(seconds * 1000), melee: false, sequence) is { } clocked)
            (contact, seconds) = (clocked.Contact, clocked.Duration);
        double more = CommandSpeed(by, now);
        (contact, seconds) = (contact / more, seconds / more);
        (by.Hit, by.HitTarget, by.FreeAt, by.Focus) = (null, -1, now + seconds, -1);
        yield return InstanceSkillsPoe2.ActionStarted(by.Id, at.X, at.Y, aim.X, aim.Y, skill.SkillId, MonsterActionFlags, cast.Target, sequence);
        // The client marks the minion that obeys only when told which it is (CommandMinion's 0x141775ee0), once its action runs.
        if (_deployed.FirstOrDefault(d => d.Value.ObjectId == by.Id && !d.Value.Waiting).Key is not 0 and var entry)
            yield return InstanceSkillsPoe2.ActionData(PlayerId, (ushort)hand.Effect.Effect.Action, cast.SkillId, _clientSequence, InstanceSkillsPoe2.CommandData(entry, skill.SkillId));
        Schedule(now + contact, when => by.Life > 0 && _minions.Contains(by) ? effect(this, by, skill, aim, cast.Target, hand, when).ToList() : []);
    }

    // A commanded skill's hit on the monsters round a cell, with its own damage type and as a minion's hit.
    private List<byte[]> CommandHits(Minion by, (int X, int Y) centre, double radius, Poe2SkillKinds.Element element, Func<int> roll, double now, bool command = true, Poe2MonsterSkills.Skill? skill = null)
    {
        var sent = new List<byte[]>();
        var (own, types, before, with) = (by.Elements, by.OwnTypes, by.Commanded, by.With);
        (by.Elements, by.OwnTypes, by.Commanded, by.With) = (element, false, command, skill);
        radius *= MinionReach(by);
        try
        {
            for (int i = 0; i < _monsters.Count; i++)
                if (MonsterAlive(i) && InArea(i, centre, AreaCells(radius), now)) sent.AddRange(MinionDamagesMonster(by, i, roll(), now));
        }
        finally { (by.Elements, by.OwnTypes, by.Commanded, by.With) = (own, types, before, with); }
        return sent;
    }

    private Func<int> RollIn((int Min, int Max) damage) => () => MinionRoll(damage.Min, damage.Max);

    // "Enrage all Skeletal Reavers, causing them to lose life over time and gain Rage on hit": "Lose 1% of maximum Life per second,
    // 20% more Life loss each second", "Gain 2 Rage on Hit"; the gem has attack_speed_+%_per_rage 3.
    private IEnumerable<byte[]> Enrage(uint summon, MinionCommand skill, double now)
    {
        // "Increased Rage effect" is the gem's quality.
        double effect = 1 + MinionGemStat(summon, "minion_rage_effect_+%") / 100.0;
        double speed = SkillKind(summon) is { } gem ? SkillCooldownPoe2.SkillStats(gem.Gem, GemOf(summon)?.Level ?? 1).GetValueOrDefault("attack_speed_+%_per_rage") / 100.0 * effect : 0;
        foreach (var m in _minions.Where(m => m.SkillId == summon && m.Life > 0 && double.IsNaN(m.EnragedAt)).ToList())
        {
            (m.EnragedAt, m.EnragePaid, m.RageSpeed, m.RageEffect) = (now, 0, speed, effect);
            foreach (var msg in ShowBuff(m.Id, "reaver_enrage_buff", double.PositiveInfinity, now,
                         values: [skill.Stat("reaver_enrage_base_life_%_degen_per_minute"), skill.Stat("reaver_enrage_decay_rate_increase_+%_final"),
                             skill.Stat("gain_x_rage_on_attack_hit")])) yield return msg;
        }
    }

    // The enraged minions' life loss, each full second; it can kill.
    private IEnumerable<byte[]> EnrageTick(double now)
    {
        foreach (var m in _minions.Where(m => !double.IsNaN(m.EnragedAt) && m is { Life: > 0, DiesAt: null }).ToList())
        {
            if (m.Monster.Kit?.Command is not { } skill) continue;
            while (m.EnragePaid + 1 <= now - m.EnragedAt + 1e-9 && m is { Life: > 0, DiesAt: null })
            {
                double percent = skill.Stat("reaver_enrage_base_life_%_degen_per_minute") / 60.0
                    * Math.Pow(1 + skill.Stat("reaver_enrage_decay_rate_increase_+%_final") / 100.0, m.EnragePaid++);
                LoseLife(m, (int)Math.Round(m.MaximumLife * percent / 100, MidpointRounding.AwayFromZero), now);
                if (m.Life > 0) yield return InstanceCombatPoe2.LifeUpdate(m.Id, m.Life);   // at 0 the minions' own tick removes it
            }
        }
    }

    // KeywordPopups Rage: 1 % more attack damage each, at most 30, gained by one hit every 0.5 seconds, held for 4 seconds after
    // that and then lost at 1 every 0.2 seconds.
    private static double MinionRage(Minion m, double now) => m.Rage <= 0 ? 0 : Math.Max(0, m.Rage - Math.Max(0, Math.Floor((now - Math.Max(m.RageAt, m.RageHeld) - 4) / 0.2)));

    private double _alliesRageFrom = double.NaN;

    // "Allies in your Presence Regenerate {0} Rage per second if you have gained Rage Recently" (track_rage_gained_recently, 0x1427a22c0).
    // A whole point regenerated is Rage gained, as the player's (InstanceSessionPoe2.Rage.cs).
    private void AlliesRageTick(double now)
    {
        double from = double.IsNaN(_alliesRageFrom) ? now : _alliesRageFrom;
        _alliesRageFrom = now;
        if (now - _rageGainedAt > RecentlySeconds || PassiveStat("allies_in_presence_regenerate_X_rage_per_minute_if_you_gained_rage_recently") is not > 0) return;
        foreach (var m in _minions)
        {
            double gained = m.RageRest + PresenceStat(m, "allies_in_presence_regenerate_X_rage_per_minute_if_you_gained_rage_recently", now) / 60.0 * (now - from);
            int whole = (int)(gained + 1e-9);
            m.RageRest = Math.Max(0, gained - whole);
            if (whole > 0) (m.Rage, m.RageHeld) = (Math.Min(RagePoe2.BaseMaximum, MinionRage(m, now) + whole), now);
        }
    }

    private static void GainMinionRage(Minion m, double now)
    {
        if (double.IsNaN(m.EnragedAt) || m.Monster.Kit?.Command is not { } skill || now - m.RageAt < 0.5) return;
        GiveMinionRage(m, skill.Stat("gain_x_rage_on_attack_hit"), now);
    }

    private static void GiveMinionRage(Minion m, int amount, double now)
    {
        if (amount <= 0 || now - m.RageAt < RagePoe2.HitSeconds - 1e-9) return;
        (m.Rage, m.RageAt) = (Math.Min(RagePoe2.BaseMaximum, MinionRage(m, now) + amount), now);
    }

    // "Intimidating nearby enemies and Consuming Freeze on enemies and allies to deal damage in an Area around them." Ice Armour
    // counts as Frozen.
    private IEnumerable<byte[]> ShatteringRoar(Minion by, MinionCommand skill, double now)
    {
        var at = MinionCell(by, now);
        double radius = skill.Stat("active_skill_base_area_of_effect_radius"), burst = skill.Stat("active_skill_base_secondary_area_of_effect_radius");
        var bursts = new List<(int X, int Y)>();
        for (int i = 0; i < _monsters.Count; i++)
        {
            if (!MonsterTargetable(i, now) || !InArea(i, at, AreaCells(radius), now)) continue;
            foreach (var msg in IntimidateMonster(i, skill.Stat("base_skill_effect_duration") / 1000.0, now)) yield return msg;
            if (!IsMonsterFrozen(i, now)) continue;
            foreach (var msg in ConsumeFreeze(i, now)) yield return msg;
            bursts.Add(MonsterCell(i, now));
        }
        foreach (var m in _minions.Where(m => now < m.IceUntil && Distance(MinionCell(m, now), at) <= AreaCells(radius)).ToList())
        {
            m.IceUntil = now;
            foreach (var msg in HideBuff(m.Id, "rimeshield_buff", now)) yield return msg;
            bursts.Add(MinionCell(m, now));
        }
        foreach (var centre in bursts)
            foreach (var msg in CommandHits(by, centre, burst, Poe2SkillKinds.Element.Cold, RollIn(skill.Damage), now, skill: skill.Skill)) yield return msg;
    }

    // The Brute's Bonebreaker: "A Strike that causes a Heavy Stun on enemies that are Primed for Stun. Upon causing a Heavy Stun it
    // will also create a Shockwave, dealing a large amount of damage in an area."
    private List<byte[]> Bonebreaker(Minion m, MinionBreaker breaker, int i, (int X, int Y) at, double now)
    {
        var sent = new List<byte[]>();
        bool before = _hitStunnedHeavily;
        (_bonebreaker, _hitStunnedHeavily) = (m, false);
        bool stunned;
        try
        {
            sent.AddRange(MinionDamagesMonster(m, i, RollIn(breaker.Damage)(), now));
            stunned = _hitStunnedHeavily;
        }
        finally { (_bonebreaker, _hitStunnedHeavily) = (null, before); }
        if (stunned) sent.AddRange(CommandHits(m, at, breaker.WaveRadius, m.Elements, RollIn(breaker.Wave), now));
        return sent;
    }

    // "apply Ice Armour to Minions in an area, reducing damage taken from Hits, causing damage to enemies that Hit them".
    private IEnumerable<byte[]> IceArmour(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        double seconds = skill.Stat("base_skill_effect_duration") / 1000.0;
        int taken = skill.Stat("rime_damage_taken_+%_final");
        foreach (var m in _minions.Where(m => m.Life > 0 && !m.Untargetable
                     && Distance(MinionCell(m, now), aim) <= AreaCells(skill.Stat("active_skill_base_area_of_effect_radius"))).ToList())
        {
            (m.IceUntil, m.IceTaken, m.IceDamage, m.IceSkill) = (now + seconds, 1 + taken / 100.0, skill.Damage, skill.Skill);
            foreach (var msg in ShowBuff(m.Id, "rimeshield_buff", seconds, now, values: [taken])) yield return msg;
        }
    }

    // A monster's hit on a minion in Ice Armour is paid back in Cold damage.
    private IEnumerable<byte[]> IceArmourStrikesBack(Minion m, int i, double now)
    {
        if (now >= m.IceUntil || !MonsterAlive(i)) return [];
        var had = (m.Elements, m.OwnTypes, m.Commanded, m.With);     // it may be in the middle of a Command itself
        (m.Elements, m.OwnTypes, m.Commanded, m.With) = (Poe2SkillKinds.Element.Cold, false, true, m.IceSkill);
        try { return MinionDamagesMonster(m, i, RollIn(m.IceDamage)(), now).ToList(); }
        finally { (m.Elements, m.OwnTypes, m.Commanded, m.With) = had; }
    }

    // "Lightning bolts strike all fallen Skeletons in the area, creating Shocked Ground around them."
    private IEnumerable<byte[]> DeathStorm(Minion by, MinionCommand skill, (int X, int Y) aim, double now)
    {
        double around = skill.Stat("active_skill_base_secondary_area_of_effect_radius");
        foreach (var fallen in _minionCorpses.Where(c => c.SkillId != 0
                     && Distance(c.Cell, aim) <= AreaCells(skill.Stat("active_skill_base_area_of_effect_radius"))).ToList())
        {
            foreach (var msg in CommandHits(by, fallen.Cell, around, Poe2SkillKinds.Element.Lightning, RollIn(skill.Damage), now, skill: skill.Skill)) yield return msg;
            foreach (var msg in AddGround(new("ShockedGround", skill.Stat("ground_lightning_art_variation"), fallen.Cell, AreaCells(around),
                         skill.Stat("base_skill_effect_duration") / 1000.0, Hostile: false, Dot: [], Key: $"deathstorm:{fallen.Id}"), now)) yield return msg;
        }
    }

    /// <summary>Whether Explosive Demise takes a minion of a skill with Sacrificial Lamb II at any life: on unless <c>Game_POE2_ALWAYS_DETONATABLE=0</c>.
    /// sacrificial_lamb_minion_always_detonatable; that the threshold is what makes a minion Detonatable is inferred from the skill's text.</summary>
    public static bool AlwaysDetonatable { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ALWAYS_DETONATABLE") != "0";

    private static bool CanDetonate(Minion m, int most) =>
        m.Life <= most || AlwaysDetonatable && m.Supports?.Stat("sacrificial_lamb_minion_always_detonatable") is not (null or 0);

    // "Detonate an allied Minion whose current Life is below a threshold, dealing heavy Attack damage to nearby enemies": the aimed
    // one, else the nearest within command_minion_target_ally_search_radius; its own damage and "8% of Minion's maximum Life", as Fire.
    private IEnumerable<byte[]> ExplosiveDemise(Minion by, MinionCommand skill, (int X, int Y) aim, uint? target, HandSkill hand, double now)
    {
        var stats = HandStats(hand).Stats;
        int most = stats.GetValueOrDefault("command_minion_target_ally_below_x_life");
        double search = AreaCells(stats.GetValueOrDefault("command_minion_target_ally_search_radius"));
        var near = _minions.Where(m => m != by && m.Life > 0 && CanDetonate(m, most) && !m.Untargetable && m.TotemRadius <= 0).ToList();
        var victim = near.Find(m => m.Id == target) ?? near.Where(m => Distance(MinionCell(m, now), aim) <= search).MinBy(m => Distance(MinionCell(m, now), aim));
        if (victim is null) yield break;
        var at = MinionCell(victim, now);
        int life = (int)Math.Round(victim.MaximumLife * skill.Stat("arsonist_destructive_link_%_of_life_as_fire_damage") / 100.0, MidpointRounding.AwayFromZero);
        victim.Life = 0;
        foreach (var msg in Unsummon(_minions.IndexOf(victim), now)) yield return msg;
        var roll = RollIn(skill.Damage);
        foreach (var msg in CommandHits(by, at, skill.Stat("active_skill_base_area_of_effect_radius"), Poe2SkillKinds.Element.Fire, () => roll() + life, now, skill: skill.Skill)) yield return msg;
    }
}
