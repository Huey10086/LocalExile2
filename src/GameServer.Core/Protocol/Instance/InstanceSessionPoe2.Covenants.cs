using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Infernalist's Covenants of Beidat, Ghorr and K'Tash (1.0): a circle that lasts, whose maker loses 5 % of a pool each second while
/// standing in it (300 a minute, the skill's own cost) and has its buff there. The numbers are gems.json's.
/// <list type="bullet">
/// <item>Beidat: mana; more spell damage and mana on kill. Its cast sacrifices the undead minions for the Tribute of Beidat
/// (KeywordPopups BeidatBuff): every spell takes one stack, and deals 2 % of its damage more as physical damage to pinned enemies for
/// each stack there was; while there is one, spells pin.</item>
/// <item>Ghorr: life; more damage over time and life on kill. Not here: its swarms of Bloatflies (how many come is not in the data).</item>
/// <item>K'Tash: energy shield, which does not recharge in it; more minion damage, energy shield on kill, and a soul for each minion in
/// it for each kill from inside (KeywordPopups SoulEaterMonster).</item>
/// </list>
/// Inferred: the circle is round the player; life lost leaves one point; a damage over time keeps the factor it began with.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string BeidatEffect = "CovenantOfBeidatPlayer", KtashEffect = "CovenantOfKtashPlayer", TributeBuff = "covenant_of_beidat_sacrifice_buff",
        CovenantDotDamage = "covenant_of_ghorr_damage_over_time_+%_final", CovenantMinionDamage = "covenant_of_ktash_minion_damage_+%_final";

    // By effect: the object, the buffs, the pool it drains and what the buff gives (a stat of the skill, the player's stat and its key).
    private sealed record CovenantKind(string Object, string Buff, string Loss, string Cost, (string Own, string Stat, uint Key)[] Gives);

    private static readonly Dictionary<string, CovenantKind> Covenants = new()
    {
        [BeidatEffect] = new("Metadata/Monsters/Anomalies/CovenantOfBeidat", "covenant_of_beidat_buff", "covenant_of_beidat_loss", "ManaPercent",
            [("skill_buff_grants_recover_%_maximum_mana_on_kill", "recover_%_maximum_mana_on_kill", Poe2Build.Stat(0x16fe)),
                ("skill_buff_grants_spell_damage_+%_final", "spell_damage_+%_final_from_covenant_of_beidat", Poe2Build.Stat(0x6d27))]),
        ["CovenantOfGhorrPlayer"] = new("Metadata/Monsters/Anomalies/CovenantOfGhorr", "covenant_of_ghorr_buff", "covenant_of_ghorr_loss", "LifePercent",
            [("skill_buff_grants_recover_%_maximum_life_on_kill", "recover_%_maximum_life_on_kill", Poe2Build.Stat(0xc5e)),
                ("skill_buff_grants_damage_over_time_+%_final", CovenantDotDamage, Poe2Build.Stat(0x6c38))]),
        [KtashEffect] = new("Metadata/Monsters/Anomalies/CovenantOfKtash", "covenant_of_ktash_buff", "covenant_of_ktash_loss", "ESPercent",
            [("skill_buff_grants_recover_energy_shield_%_on_kill", "recover_energy_shield_%_on_kill", Poe2Build.Stat(0x19df)),
                ("skill_buff_grants_minion_damage_+%_final", CovenantMinionDamage, Poe2Build.Stat(0x6c39))]),
    };

    private sealed class Covenant
    {
        public required CovenantKind Kind;
        public required uint Skill, Object;
        public required (int X, int Y) Cell;
        public required double Radius, Until;
        public double Owed;      // of the pool, not a whole point yet
        public bool Inside;
    }

    private readonly Dictionary<string, Covenant> _covenants = [];
    private double _covenantFrom = double.NaN, _shieldInterruptedAt = double.NegativeInfinity;
    private (int Stacks, int Each, double Until) _tribute;

    /// <summary>The stacks of the Tribute of Beidat.</summary>
    internal int TributeAt(double now) { lock (_lock) return now < _tribute.Until ? _tribute.Stacks : 0; }

    private IEnumerable<byte[]> FormCovenant(SkillCastPoe2 cast)
    {
        Schedule(cast.Start + cast.Seconds, now =>
        {
            if (_playerLife <= 0 || cast.Effect is not { } effect) return [];
            var (kind, stats, cell) = (Covenants[effect.Id], SkillStatBag(cast.SkillId), Walk.Cell(now));
            var sent = EndCovenant(effect.Id).ToList();
            var (id, create) = SpawnObject(kind.Object, new SkillObjectPoe2(kind.Object, cell.X, cell.Y).Blob(), now);
            sent.Add(create);
            _covenants[effect.Id] = new()
            {
                Kind = kind, Skill = cast.SkillId, Object = id, Cell = cell,
                Radius = AreaCells(stats.GetValueOrDefault("active_skill_base_area_of_effect_radius")) * GemModifiers(cast.SkillId).RadiusMultiplier,
                Until = now + stats.GetValueOrDefault("base_skill_effect_duration") / 1000.0 * cast.DurationMore,
            };
            if (effect.Id == BeidatEffect) sent.AddRange(SacrificeUndead(cast.SkillId, stats, cast.DurationMore, now));
            return sent;
        }, cancellable: true);
        return [];
    }

    private IEnumerable<byte[]> SacrificeUndead(uint skill, IReadOnlyDictionary<string, int> stats, double longer, double now)
    {
        var undead = _minions.Where(m => m.Life > 0 && m.TotemRadius <= 0 && GemOf(m.SkillId)?.Gem.Effect.Is("CreatesUndeadMinion") == true).ToList();
        if (undead.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var m in undead) sent.AddRange(Unsummon(_minions.IndexOf(m), now));
        double seconds = stats.GetValueOrDefault("base_secondary_skill_effect_duration") / 1000.0 * longer;
        _tribute = (undead.Count, stats.GetValueOrDefault("skill_buff_grants_non_skill_base_all_damage_%_to_gain_as_physical_against_pinned_enemies_per_undead_minion_sacrificed"), now + seconds);
        sent.AddRange(ApplyBuff(PlayerId, TributeBuff, seconds, now, skill, stacks: undead.Count, real: true));
        return sent;
    }

    // "Spells remove a stack when Cast to Gain 2% of Damage as Extra Physical Damage against Pinned Enemies per stack".
    private SkillCastPoe2 SpendTribute(SkillCastPoe2 cast, double now, List<byte[]> sent)
    {
        if (_tribute.Stacks <= 0 || now >= _tribute.Until || !cast.Is("Spell") || Covenants.ContainsKey(cast.Key)) return cast;
        cast = cast with { PinnedGain = _tribute.Stacks * _tribute.Each };
        _tribute.Stacks--;
        sent.AddRange(_tribute.Stacks > 0 ? ApplyBuff(PlayerId, TributeBuff, _tribute.Until - now, now, stacks: _tribute.Stacks, real: true) : RemoveBuff(PlayerId, TributeBuff));
        return cast;
    }

    private IEnumerable<byte[]> EndCovenant(string effect)
    {
        if (!_covenants.Remove(effect, out var gone)) return [];
        return [InstanceProtocolPoe2.RemoveObject(gone.Object), .. gone.Inside ? LeaveCovenant(effect, gone, observationTime) : []];
    }

    private IEnumerable<byte[]> LeaveCovenant(string effect, Covenant c, double now)
    {
        c.Inside = false;
        return [.. RemoveBuff(PlayerId, c.Kind.Buff), .. RemoveBuff(PlayerId, c.Kind.Loss), .. GiveSpiritStats(effect, now)];
    }

    private bool InCovenant(Covenant c, (int X, int Y) cell) => Distance(cell, c.Cell) <= c.Radius;

    private IEnumerable<byte[]> CovenantTick(double now)
    {
        double passed = double.IsNaN(_covenantFrom) ? 0 : Math.Max(0, now - _covenantFrom);
        _covenantFrom = now;
        if (_covenants.Count == 0) return [];
        var sent = new List<byte[]>();
        foreach (var (effect, c) in _covenants.ToList())
        {
            if (now >= c.Until || _playerLife <= 0) { sent.AddRange(EndCovenant(effect)); continue; }
            bool inside = InCovenant(c, Walk.Cell(now));
            if (!inside)
            {
                if (c.Inside) sent.AddRange(LeaveCovenant(effect, c, now));
                continue;
            }
            int share = GemCombat(c.Skill)?.PerMinute.GetValueOrDefault(c.Kind.Cost) ?? 0;
            if (!c.Inside)
            {
                c.Inside = true;
                var stats = SkillStatBag(c.Skill);
                sent.AddRange(ApplyBuff(PlayerId, c.Kind.Buff, c.Until - now, now, c.Skill, real: true));
                sent.AddRange(ApplyBuff(PlayerId, c.Kind.Loss, c.Until - now, now, c.Skill, real: true));
                sent.AddRange(GiveSpiritStats(effect, now, [.. c.Kind.Gives.Select(g => (g.Stat, g.Key, stats.GetValueOrDefault(g.Own)))]));
            }
            if (InScene(now)) continue;
            sent.AddRange(Drain(c, share, passed, now));
        }
        return sent;
    }

    private IEnumerable<byte[]> Drain(Covenant c, int perMinute, double passed, double now)
    {
        bool life = c.Kind.Cost.StartsWith("Life", StringComparison.Ordinal), mana = c.Kind.Cost.StartsWith("Mana", StringComparison.Ordinal);
        if (!life && !mana) _shieldInterruptedAt = now;     // "interrupts Energy Shield Recharge while it is active"
        if (life && LifeHeld) return [];
        int maximum = life ? _maximumLife : mana ? _maximumMana : _maximumEnergyShield;
        c.Owed += maximum * (perMinute / 100.0) / 60 * passed;
        int lost = Math.Min((int)(c.Owed + 1e-9), life ? _playerLife - 1 : mana ? _playerMana : _playerEnergyShield);
        c.Owed -= (int)(c.Owed + 1e-9);
        if (lost <= 0) return [];
        if (life)
        {
            _playerLife -= lost;
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerLife)];
        }
        if (mana)
        {
            _playerMana -= lost;
            return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerMana, InstanceCombatPoe2.ManaPool)];
        }
        _playerEnergyShield -= lost;
        return [InstanceCombatPoe2.LifeUpdate(PlayerId, _playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool)];
    }

    // ---- K'Tash: souls ----

    /// <summary>KeywordPopups SoulEaterMonster: 1 % increased skill speed and 2 % less damage taken for each soul, 50 at most; one is
    /// lost every half second once none was eaten for four, the first half a second after them, as the player's (inferred: InstanceSessionPoe2.SoulEater.cs).</summary>
    internal const int MostSouls = 50;
    private const double SoulsLast = 4, SoulLoss = 0.5;

    private static int SoulsOf(Minion m, double now) =>
        m.Souls == 0 ? 0 : Math.Max(0, m.Souls - (now < m.AteAt + SoulsLast ? 0 : (int)((now - m.AteAt - SoulsLast) / SoulLoss + 1e-9)));

    /// <summary>The souls a minion has eaten.</summary>
    internal int SoulsOfMinion(int k, double now) { lock (_lock) return SoulsOf(_minions[k], now); }

    // A monster died of the player or an ally: "All Allied Minions within the Covenant gain a Soul when any Ally within the Covenant Kills".
    private void SoulsOnDeath(double now)
    {
        if (!_covenants.TryGetValue(KtashEffect, out var c) || now >= c.Until || !InCovenant(c, _hitBy is { } by ? MinionCell(by, now) : Walk.Cell(now))) return;
        foreach (var m in _minions.Where(m => m.Life > 0 && m.TotemRadius <= 0 && InCovenant(c, MinionCell(m, now))))
            (m.Souls, m.AteAt) = (Math.Min(MostSouls, SoulsOf(m, now) + 1), now);
    }
}
