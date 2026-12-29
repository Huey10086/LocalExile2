using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The skills that use up Runic Ward beyond their cost, or give it (build 27491293). What such a skill "spends" is its cost and all that is
/// left at its contact (that the cost counts too, and the moment, are ours).
/// <list type="bullet">
/// <item><b>Hollow Shell</b>: "Pulse spends 100% of your Runic Ward to grant Allies Guard equal to {0}% of Runic Ward spent", not to the same one
/// "more than once every {0} seconds". "You do not count as your own Ally" (KeywordPopups row 138), so its minions get it, the player does not.</item>
/// <item><b>Refutation</b>: the buff runic_fortress has always_block, player_is_not_inherently_immune_to_heavy_stun, heavy_stun_does_not_decay and
/// passive_block_does_not_prevent_heavy_stun_build_up; its value is stun_threshold_+%_final_from_runic_fortress, and the skill's cooldown stands
/// still under it (refutation_cooldown_does_not_recover).</item>
/// <item><b>Wardbound Minions</b>: "Summon one Wardbound Minion on Skill use and an additional Minion for each additional {0} Runic Ward spent";
/// they "disperse after casting {0} Spells".</item>
/// <item><b>Eternal March</b>: "Spends up to {0} Runic Ward to Revive Minions with total maximum Life" of so much for each point (the stat is in
/// hundredths). The most powerful first: by maximum life, and one there is too little for is passed over (ours, as Grim Resurrection's text has it).</item>
/// <item><b>Animus Exchange</b>: life for ward that can Overflow. "Sacrificing Life cannot reduce you below 1 Life".</item>
/// <item><b>Skyfall</b>: a comet that needs Glory from the ward spent (InstanceSessionPoe2.GemGlory.cs); where it lands three of its spawn come,
/// three more when it took a Verisium Infusion.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    public const string RefutationBuff = "runic_fortress";
    private const string SkyfallEffect = "SkyfallPlayer";
    internal const string VerisiumCometSpawn = "Metadata/Monsters/LeagueExpeditionNew/PlayerSummoned/OctopusParasitePlayerSummoned";
    internal const string WardboundCaster = "Metadata/Monsters/LeagueExpeditionNew/PlayerSummoned/WardboundMinionPlayerSummoned";

    private static void RegisterWardSkills(SkillRegistryPoe2 registry)
    {
        registry.Add("HollowShellPlayer", OnContact((s, cast, t) => s.HollowShell(cast, t)));
        registry.Add("RefutationPlayer", OnContact((s, cast, t) => s.Refute(cast, t)));
        registry.Add("WardboundMinionsPlayer", OnContact((s, cast, t) => s.SummonWardbound(cast, t)));
        registry.Add("AnimusExchangePlayer", OnContact((s, cast, t) => s.ExchangeAnimus(cast, t)));
        registry.Add(SkyfallEffect, new((s, cast) => s.SpellUse(cast)) { Held = false });
        registry.Add("EternalMarchPlayer", new((s, cast) => s.MarchOn(cast)) { Instant = true, Held = false });
    }

    private static SkillBehaviourPoe2 OnContact(Func<InstanceSessionPoe2, SkillCastPoe2, double, IEnumerable<byte[]>> does) => new((s, cast) =>
    {
        double contact = s.PlayerContacts(cast.Effect?.Id ?? cast.Key, cast.SkillId, cast.Seconds) is [var first, ..] ? first : cast.Seconds;
        s.Schedule(cast.Start + contact, t => does(s, cast, t), cancellable: true);
        return [];
    }) { Held = false };

    // A stat of the skill's first set, its level's added.
    private static int SkillStat(SkillCastPoe2 cast, string stat) => (cast.Effect?.Sets is [var main, ..] ? main.Stats.GetValueOrDefault(stat) : 0)
        + (cast.Combat?.Sets?.FirstOrDefault(s => s.Set == 0)?.Stats.GetValueOrDefault(stat) ?? 0);

    private double SkillSeconds(SkillCastPoe2 cast) => SkillStat(cast, "base_skill_effect_duration") / 1000.0 * GemModifiers(cast.SkillId).DurationMultiplier;

    // The rest of the ward goes; what the skill has spent in all.
    private int SpendAllWard(SkillCastPoe2 cast, List<byte[]> sent)
    {
        int rest = _playerWard;
        SpendWard(rest, cast.SkillId, sent);
        return rest + (cast.Combat?.Ward ?? 0);
    }

    // ---- Hollow Shell ----

    private List<byte[]> HollowShell(SkillCastPoe2 cast, double now)
    {
        var sent = new List<byte[]>();
        int guard = (int)(SpendAllWard(cast, sent) * (long)SkillStat(cast, "skill_hollow_shell_spent_ward_%_to_grant_as_guard") / 100);
        double radius = AreaCells(SkillStat(cast, "active_skill_base_area_of_effect_radius")) * GemModifiers(cast.SkillId).RadiusMultiplier,
            seconds = SkillSeconds(cast), again = SkillStat(cast, "hollow_shell_per_target_cooldown_ms") / 1000.0;
        var at = Walk.Cell(now);
        foreach (var m in _minions.Where(m => m.Life > 0 && m.TotemRadius <= 0 && now >= m.ShellAgain && Distance(MinionCell(m, now), at) <= radius).ToList())
        {
            m.ShellAgain = now + again;
            sent.AddRange(GuardAlly(m, guard, seconds, cast.SkillId, now));
        }
        return sent;
    }

    // What a minion's Guard takes of a hit: whole points, as its life would.
    private static int MinionGuardTakes(Minion m, double damage, double now)
    {
        int taken = now < m.GuardUntil ? Math.Min(m.Guard, (int)Math.Round(damage, MidpointRounding.AwayFromZero)) : 0;
        m.Guard -= taken;
        return taken;
    }

    // ---- Refutation ----

    private (double Until, int Threshold, double Parried, uint SkillId)? _refutation;

    private bool Refuting(double now) => _refutation is { } r && now < r.Until;

    private List<byte[]> Refute(SkillCastPoe2 cast, double now)
    {
        var sent = new List<byte[]>();
        int spent = SpendAllWard(cast, sent);
        double seconds = SkillSeconds(cast);
        // Whole tens of ward (ours).
        int threshold = SkillStat(cast, "runic_fortress_stun_threshold_+%_final") + spent / 10 * SkillStat(cast, "runic_fortress_stun_threshold_+%_final_per_10_ward_spent");
        _refutation = (now + seconds, threshold, ParriedSeconds + SkillStat(cast, "parry_duration_ms_+") / 1000.0, cast.SkillId);
        _skillCooldowns.Hold(cast.SkillId, seconds, now);
        sent.AddRange(ApplyBuff(PlayerId, RefutationBuff, seconds, now, cast.SkillId, values: [threshold]));
        return sent;
    }

    // "Block all Blockable Hits and apply Parried to enemies from which you've Blocked a Hit". No blow back: it has no damage.
    private bool Refutes(int monster, double now) => Refuting(now) && monster >= 0 && !PlayerStunBlocks(now);

    // "This Buff is removed if you are Heavy Stunned": its cooldown goes on from then.
    private IEnumerable<byte[]> EndRefutation(double now)
    {
        if (_refutation is not { } r || now >= r.Until) return [];
        _refutation = null;
        _skillCooldowns.Hold(r.SkillId, now - r.Until, now);
        return RemoveBuff(PlayerId, RefutationBuff);
    }

    // ---- Wardbound Minions ----

    private List<byte[]> SummonWardbound(SkillCastPoe2 cast, double now)
    {
        var sent = new List<byte[]>();
        if (cast.Combat is not { } combat || SkillMinionType(WardboundCaster, combat) is not { } type) return sent;
        int spent = SpendAllWard(cast, sent), each = SkillStat(cast, "wardbound_minions_summon_minion_for_every_X_runic_ward_spent"),
            limit = Math.Max(1, combat.MinionLimit), casts = SkillStat(cast, "wardbound_minion_maximum_number_of_casts");
        int count = 1 + (each > 0 ? Math.Max(0, spent - (cast.Combat?.Ward ?? 0)) / each : 0);
        for (int k = 0; k < Math.Min(count, limit); k++)
            sent.AddRange(SpawnMinion(type, BesidePlayer(now), SkillSeconds(cast), cast.SkillId, limit, now, m => (m.Elements, m.CastsLeft) = (Poe2SkillKinds.Element.Cold, casts)));
        return sent;
    }

    // A minion with so many casts begins one: after the last it disperses, once that has struck.
    private static void CountCast(Minion m)
    {
        if (m.CastsLeft > 0 && --m.CastsLeft == 0) (m.Expires, m.LastCast) = (Math.Min(m.Expires, Math.Max(m.FreeAt, m.Hit ?? m.FreeAt)), true);
    }

    // ---- Skyfall ----

    private IEnumerable<byte[]> CometSpawn(SpellCast c, (int X, int Y) at, double now)
    {
        if (c.Def.EffectId != SkyfallEffect || c.Cast.Combat is not { } combat || SkillMinionType(VerisiumCometSpawn, combat) is not { } type) return [];
        const string number = "verisium_comet_number_of_minions_to_create";
        int count = SkillStat(c.Cast, number) + (c.With(InfusionPoe2.Verisium) && c.Cast.Effect?.Sets is [_, var infused, ..] ? infused.Stats.GetValueOrDefault(number) : 0);
        var sent = new List<byte[]>();
        for (int k = 0; k < count; k++)
        {
            // In a ring round the middle, where one can stand (ours).
            (int X, int Y) cell = (at.X + (int)Math.Round(3 * Math.Cos(2 * Math.PI * k / count)), at.Y + (int)Math.Round(3 * Math.Sin(2 * Math.PI * k / count)));
            sent.AddRange(SpawnMinion(type, _walkable?.Invoke(cell.X, cell.Y) == false ? at : cell, SkillSeconds(c.Cast), c.SkillId, Math.Max(1, combat.MinionLimit), now));
        }
        return sent;
    }

    // ---- Eternal March ----

    private List<byte[]> MarchOn(SkillCastPoe2 cast)
    {
        var sent = new List<byte[]>();
        double now = cast.Now, each = SkillStat(cast, "skill_eternal_march_life_per_ward_spent_%") / 100.0;
        int most = Math.Min(_playerWard, SkillStat(cast, "skill_eternal_march_maximum_ward_cost")), left = most;
        if (each <= 0) return sent;
        foreach (var dead in _reviving.OrderByDescending(d => d.Life).ToList())
        {
            int cost = (int)Math.Ceiling(dead.Life / each - 1e-9);
            if (cost > left) continue;
            left -= cost;
            _reviving.Remove(dead);
            _resummons.Add((dead.SkillId, now, true));
        }
        SpendWard(most - left, cast.SkillId, sent);
        return sent;
    }

    // ---- Animus Exchange ----

    private List<byte[]> ExchangeAnimus(SkillCastPoe2 cast, double now)
    {
        int life = Math.Min(SkillStat(cast, "animus_exchange_spend_up_to_X_life"), _playerLife - 1), before = _playerLife;
        if (life <= 0) return [];
        _playerLife -= life;
        LostLife(life);
        measure?.Emit("pool", now, PlayerId, PlayerId, new { pool = "life", cause = "sacrifice", before, after = _playerLife, maximum = _maximumLife, lost = life }, cast.SkillId);
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife),
            .. RecoverWard(life * SkillStat(cast, "animus_exchange_gain_%_maximum_life_spent_as_ward") / 100.0, now, overflows: true)];
    }
}
