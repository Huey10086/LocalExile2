using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The invisible monster a rare monster's modifier brings (Mods MonsterMetadata; PORTING-POE2.md, "The helper of a rare monster's
/// modifier"), with what it does. Its variety and skills are in monster-varieties*.json and monster-skills.json as any monster's.
/// </summary>
/// <param name="Mod">The modifier's Mods Id.</param>
/// <param name="Monster">The helper as a monster of the rare's level.</param>
/// <param name="Fires">What it does over and over with a GeometryTrigger skill, or null.</param>
/// <param name="Pulses">What it gives the rare's allies (MonsterImmuneAura1 / 2), or null.</param>
/// <param name="Clones">What comes when the rare is hit (MonsterLightningMirage1 / 2), or null.</param>
/// <param name="Ring">The ring round the rare that drains the player (MonsterManaSiphonAura1), or null.</param>
/// <param name="Orbs">What it does for the monster out of an essence (<see cref="OfEssences"/>), or null.</param>
/// <param name="Bursts">The skill it explodes corpses with (MonsterCorpseExploder1), or null.</param>
public sealed record Poe2ModHelper(string Mod, Poe2Monster Monster, Poe2ModHelper.FireSet? Fires, MonsterMove? Bursts = null, Poe2ModHelper.PulsePart? Pulses = null,
    Poe2ModHelper.ClonePart? Clones = null, Poe2ModHelper.RingPart? Ring = null, Poe2ModHelper.OrbPart? Orbs = null)
{
    /// <summary>From one use to the next.</summary>
    public double CooldownSeconds => Fires?.CooldownSeconds ?? Bursts?.CooldownSeconds ?? Pulses?.CooldownSeconds ?? Clones?.CooldownSeconds ?? (Orbs is null ? RingPart.StepSeconds : OrbPart.FirstSeconds);

    /// <summary>A GeometryTrigger skill and what comes at each of its points: a <paramref name="Strike"/>, or a <paramref name="Plant"/>.</summary>
    public sealed record FireSet(uint TriggerId, GeometryTriggerData Trigger, string TriggerKey, int CastMs, double CooldownSeconds,
        StrikePart? Strike, PlantPart? Plant);

    /// <summary>A GeometrySpell skill that strikes at once (Lightning Storms), or after a TriggerBeam skill has drawn a beam there (the
    /// beacons: <paramref name="BeamId"/>).</summary>
    public sealed record StrikePart(uint? BeamId, uint BlastId, string Blast, GeometrySkill Shape, (int Min, int Max) Damage);

    /// <summary>A Lightning Mirage: a hit on the rare brings a clone that casts <paramref name="Skill"/> once and is gone, at most one each
    /// <paramref name="CooldownSeconds"/>, for at most <paramref name="Seconds"/>.</summary>
    public sealed record ClonePart(string Skill, double CooldownSeconds, double Seconds)
    {
        /// <summary>How many of its clones there can be at once.</summary>
        public int Most => (int)Math.Ceiling(Seconds / CooldownSeconds);
    }

    /// <summary>A Mana Siphon's ring: who is between the two radii takes lightning damage over time, loses mana and recovers none.
    /// AddBuffToTargetVarieties 47 has 38 and 28: that they are a radius and the hole in it is read from the table's other rows (Ring1 of the
    /// Abyss siphon 32 / 22 and its Ring2 62 / 50; the storms with an eye; 0 for the buffs without an area). The client's code reads neither.</summary>
    public sealed record RingPart(double InnerCells, double OuterCells, double DamagePerSecond, double ManaPercentPerMinute)
    {
        /// <summary>How often the server looks where the player is, and moves the ring after the rare (ours).</summary>
        public const double StepSeconds = 0.1;
        public const string Buff = "monster_mod_mana_siphoner";
    }

    static RingPart? RingOf(Poe2MonsterSkills.Entry e, int level) =>
        e.Skills.FirstOrDefault(s => s.Id == "MonsterModManaSiphoner") is { } s && Poe2MonsterSkills.DotPerSecond(s, level) is { PerSecond: > 0 } dot
            ? new(28, 38, dot.PerSecond, 2400) : null;

    /// <summary>The clone of a class (Monsters/Clone/&lt;class&gt;LightningClone; two Ids end in underscores), or null.
    /// A table written before monster_varieties.py knew "weaponSets" has none: without it the object is too short, which ends the client.</summary>
    public static string? CloneVariety(string @class, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties) =>
        varieties.Values.FirstOrDefault(v => v.WeaponSets && v.Id.TrimEnd('_').Equals($"Metadata/Monsters/Clone/{@class}LightningClone", StringComparison.OrdinalIgnoreCase))?.Id;

    // Which of the clone's two skills belongs to which helper is inferred from the names; both helpers have the same skill.
    static ClonePart? ClonesOf(Poe2MonsterSkills.Entry e, string mod) =>
        e.Skills.FirstOrDefault(s => s.Active == "lightning_clone_retaliation") is { CooldownMs: > 0 } s
            ? new(mod.EndsWith('2') ? "GSMonsterModLightningMirageAOE2" : "GSMonsterModLightningMirageAOE", s.CooldownMs / 1000.0, s.Stat("base_skill_effect_duration") / 1000.0) : null;

    /// <summary>A SpawnObject skill's object, which becomes a monster when its clip ends (Volatile Plants).</summary>
    public sealed record PlantPart(SpawnObjectData Object, string Variety);

    /// <summary>An ExecuteGEAL skill for the rare's allies within <paramref name="RadiusCells"/>: <paramref name="DelaySeconds"/> after the
    /// clip's contact they take no damage for <paramref name="ImmuneSeconds"/>, and regain <paramref name="RegenPercentPerMinute"/> of
    /// their life a minute for <paramref name="RegenSeconds"/>.</summary>
    public sealed record PulsePart(uint SkillId, string Key, int CastMs, double CooldownSeconds, int RadiusCells, double DelaySeconds,
        double ImmuneSeconds, int RegenPercentPerMinute = 0, double RegenSeconds = 0)
    {
        /// <summary>The skills the clip's contact triggers (Healing Nova: the healing and the debuff), or none.</summary>
        public IReadOnlyList<uint> Triggers { get; init; } = [];
        /// <summary>Not 0: a wave that grows evenly to the whole radius in this time and takes each target once, when it is there.</summary>
        public double GrowSeconds { get; init; }
        /// <summary>What a unique ally regains instead.</summary>
        public (int PercentPerMinute, double Seconds)? UniqueRegen { get; init; }
        /// <summary>How long the player recovers less (<see cref="RecoveryDebuff"/>).</summary>
        public double PlayerDebuffSeconds { get; init; }
    }

    /// <summary>The wave's step (ExecuteGEAL +0xc9 of rows 123 and 124).</summary>
    public const double WaveStepSeconds = 0.033;

    /// <summary>The player's debuff of a Healing Nova and its life_and_energy_shield_recovery_rate_+%.</summary>
    public const string RecoveryDebuff = "monster_mod_rejuvenation_debuff";
    public const int RecoveryDebuffPercent = -60;

    /// <summary>The buffs of the ExecuteGEAL scripts (BuffDefinitions Ids).</summary>
    public const string ImmuneBuff = "damage_immune_while_owner_lives", RegenBuff = "monster_mod_rejuvenation";

    /// <summary>The stat of a rare that gives the immunity: the script leaves such a one out.</summary>
    public const string PulseOwnerStat = "monster_allies_cannot_take_damage_pulse_owner";

    // ExecuteGEAL rows 262 (Id 1140) and 277 (1156): the radius (+0x24), the time (+0x18) and what the ScriptCommand adds.
    // Healing Nova: rows 123 (Id 126, the allies) and 124 (127, the enemies), triggered by the charge-up.
    static PulsePart? PulsesOf(Poe2MonsterSkills.Entry e)
    {
        uint IdOf(Poe2MonsterSkills.Skill s) => ActorSkillsPoe2.FirstSkillId + (uint)Poe2MonsterSkills.IndexOf(e, s);
        if (e.Skills.FirstOrDefault(s => s.Id == "EASArchnemesisRejuvenatingChargeUp") is { } charge)
            return new(IdOf(charge), charge.Animation ?? InstanceSessionPoe2.DefaultSpellKey, charge.CastMs, charge.CooldownMs / 1000.0, 50, 0, 0, 330, 4)
            {
                Triggers = [.. e.Skills.Where(s => s.Id is "EGArchnemesisRejuvenation" or "EGArchnemesisRejuvenationDebuff").Select(IdOf)],
                GrowSeconds = 0.55, UniqueRegen = (300, 2), PlayerDebuffSeconds = 4,
            };
        foreach (var s in e.Skills)
        {
            if (s.Id is not ("EGMonsterModPeriodImmune" or "EGMonsterModPeriodImmune2")) continue;
            bool heals = s.Id == "EGMonsterModPeriodImmune2";
            return new(IdOf(s), s.Animation ?? InstanceSessionPoe2.DefaultSpellKey, s.CastMs,
                s.CooldownMs / 1000.0, 50, 0.25, 4.9, heals ? 2000 : 0, heals ? 4 : 0);
        }
        return null;
    }

    /// <summary>How many of a <see cref="PlantPart"/>'s monsters are kept for one rare (ours: two uses' worth).</summary>
    public const int PlantUsesKept = 2;

    /// <summary>Whether they act (env <c>Game_POE2_MONSTER_HELPERS</c>, on unless 0): those seen right in the real client on 2026-12-27.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HELPERS") != "0";

    /// <summary>Whether the <see cref="Unseen"/> ones act too (env <c>Game_POE2_MONSTER_HELPERS=1</c> or <c>all</c>).</summary>
    public static bool All { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_HELPERS") is "1" or "all";

    /// <summary>Built, but not seen right in the client yet: the Mana Siphon's ring, the Lightning Mirage, the corpse explosion; and of the
    /// kinds seen the ones no film had: the fire beacons, the second Volatile Plants, the first Periodic Immunity.</summary>
    public static readonly IReadOnlySet<string> Unseen = new HashSet<string> { "MonsterCorpseExploder1", "MonsterLightningMirage1", "MonsterLightningMirage2", "MonsterManaSiphonAura1",
        "MonsterFlameBeacons1", "MonsterVolatilePlants2", "MonsterImmuneAura1" };

    /// <summary>Whether a modifier's helper acts, and so the modifier may roll.</summary>
    public static bool Acts(string mod) => Enabled && Built.Contains(mod) && (All || !Unseen.Contains(mod));

    /// <summary>The modifiers whose helper is built.</summary>
    public static readonly IReadOnlySet<string> Built = new HashSet<string> { "MonsterFlameBeacons1", "MonsterFrostBeacons1", "MonsterLightningBeacons1", "MonsterLightningStorms1",
        "MonsterVolatilePlants1", "MonsterVolatilePlants2", "MonsterCorpseExploder1",
        "MonsterImmuneAura1", "MonsterImmuneAura2", "MonsterHealingNova1", "MonsterLightningMirage1", "MonsterLightningMirage2", "MonsterManaSiphonAura1" };

    /// <summary>The basic actions of the monsters they plant (MonsterMods/VolatilePlants/TreeVolatile.ot).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> BasicActions = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Monsters/MonsterMods/VolatilePlantsVolatile"] = ["Emerge"],
        ["Metadata/Monsters/MonsterMods/VolatilePlantsVolatile2"] = ["Emerge"],
    };

    /// <summary>
    /// The cold essence's helper (MonsterEssenceModCold1). Recorded once on the official server (28 Dec 2026, 1.0.1; a Lesser Essence of Ice): it comes with the
    /// crystal's breaking on the rare's cell and is set there anew in every frame; after <see cref="FirstSeconds"/> its trigger (0x1f9, at its own cell), a frame later and half a
    /// second after that an orb each (GeometryTrigger row 609: two waves in a second, 40 to 45 cells round it, any way; recorded 44 and 41), and from the first orb
    /// <see cref="NovaAfter"/> after it came thirty shots (GeometryProjectiles 1057: 29 more, 12 degrees apart), told with the rare's cell as their aim. The rare died before the second's. Each orb
    /// went on after that: its clips and state at the times below, and gone at <see cref="Stays"/>.
    /// <para>Ours: that it does this again after as long a wait (the recording ended 1.3 s after the first), and that the ring hits once.</para>
    /// </summary>
    public sealed record OrbPart(uint NovaId, string Nova, uint SpawnId, SpawnedObjectType Orb, uint TriggerId, GeometryTriggerData Trigger, (int Min, int Max) Damage)
    {
        public const double FirstSeconds = 3.405, NovaAfter = 0.861, Shown = 0.13, Again = 1.12, Explodes = 2.01, Stays = 3.035;
        public const int Shots = 30;
        /// <summary>Projectiles row 1887: 460 units a second (250 are 23 cells), its CollisionRadius.</summary>
        public const double CellsPerSecond = 460 * 23 / 250.0, ShotRadius = 2;
    }

    /// <summary>Whether an essence's modifier brings its helper (env <c>Game_POE2_ESSENCE_DAEMONS</c>, on unless "0"). Only the cold one's was recorded.</summary>
    public static bool Essences { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ESSENCE_DAEMONS") != "0";

    // Mods MonsterMetadata of the two essence modifiers that name the recorded monster.
    private const string ColdEssenceHelper = "Metadata/Monsters/EssenceModDaemons/MonsterEssenceModCold1";
    private static readonly string[] ColdEssences = ["MonsterLesserEssenceModCold1", "MonsterEssenceModCold1"];

    /// <summary>The helpers the essences' modifiers bring to the monster out of the crystal.</summary>
    public static IReadOnlyList<Poe2ModHelper> OfEssences(IReadOnlyList<string> mods, byte level, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, Poe2MonsterSkills skills)
    {
        if (!Essences || !mods.Any(ColdEssences.Contains) || !varieties.TryGetValue(ColdEssenceHelper, out var variety) || !MonsterObjectPoe2.CanSerialize(variety.Components)
            || skills.Find(ColdEssenceHelper) is not { } e || e.Skills.FirstOrDefault(s => s.Trigger is { Supported: true }) is not { Trigger: { } trigger } fires
            || e.Skills.FirstOrDefault(s => s.Effect == trigger.Effect) is not { Spawn.Objects: [{ Components: { } parts } orb] } spawns || !ServerObjectPoe2.CanSerialize(parts)
            || e.Skills.FirstOrDefault(s => s.Id == "GPSColdEssenceProjectileNova") is not { Spell: { } spell } nova
            || skills.Equip(new(ColdEssenceHelper, variety.Row, level, new MonsterObjectPoe2(0, 0, 1, variety.Components, SharedStates: variety.SharedStates), variety)) is not { } monster) return [];
        uint Id(Poe2MonsterSkills.Skill s) => ActorSkillsPoe2.FirstSkillId + (uint)Poe2MonsterSkills.IndexOf(e, s);
        return [new(mods.First(ColdEssences.Contains), monster, null, Orbs: new(Id(nova), nova.Id, Id(spawns), orb, Id(fires), trigger, Poe2MonsterSkills.SpellHit(spell, nova.Multiplier, level)))];
    }

    /// <summary>The helpers of a rare monster's modifiers; none for a modifier whose helper is not built.</summary>
    public static IReadOnlyList<Poe2ModHelper> Of(Poe2MonsterRarity.Rolled? rolled, byte level,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, Poe2MonsterSkills skills)
    {
        if (rolled is null) return [];
        List<Poe2ModHelper>? helpers = null;
        foreach (var mod in rolled.Affixes)
            if (Acts(mod.Id) && mod.Monster is { } id && varieties.TryGetValue(id, out var variety) && skills.Find(id) is { } entry
                && MonsterObjectPoe2.CanSerialize(variety.Components)
                && skills.Equip(new(id, variety.Row, level, new MonsterObjectPoe2(0, 0, 1, variety.Components, SharedStates: variety.SharedStates), variety)) is { } monster)
            {
                var fires = FiresOf(entry, level);
                var bursts = fires is null ? monster.Kit?.Moves.FirstOrDefault(m => m.Corpses is not null) : null;
                var pulses = fires is null && bursts is null ? PulsesOf(entry) : null;
                var clones = fires is null && bursts is null && pulses is null ? ClonesOf(entry, mod.Id) : null;
                var ring = fires is null && bursts is null && pulses is null && clones is null ? RingOf(entry, level) : null;
                if (fires is not null || bursts is not null || pulses is not null || clones is not null || ring is not null)
                    (helpers ??= []).Add(new(mod.Id, monster, fires, bursts, pulses, clones, ring));
            }
        return helpers ?? (IReadOnlyList<Poe2ModHelper>)[];
    }

    /// <summary>The monsters that announce a rare monster's nova and its grounds on death, by the modifier's Id: those whose .ot shows a
    /// build-up on their owner (the shared state <c>epk</c>).</summary>
    public static IReadOnlyDictionary<string, Poe2Monster> WarnersOf(Poe2MonsterRarity.Rolled? rolled, byte level, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties,
        Poe2MonsterSkills? skills = null)
    {
        var warners = new Dictionary<string, Poe2Monster>();
        foreach (var mod in rolled?.Affixes ?? [])
            if ((mod.Id == Poe2MonsterModEffects.HealingNova || Poe2MonsterModEffects.Grounds.GetValueOrDefault(mod.Id) is { OnDeath: true }) && mod.Monster is { } id
                && varieties.TryGetValue(id, out var v) && v.SharedStates?.Contains("epk") == true && MonsterObjectPoe2.CanSerialize(v.Components))
            {
                var warner = new Poe2Monster(id, v.Row, level, new MonsterObjectPoe2(0, 0, 1, v.Components, SharedStates: v.SharedStates), v);
                warners[mod.Id] = mod.Id != Poe2MonsterModEffects.HealingNova && skills?.Find(id) is { } entry && skills.Equip(warner) is { } armed
                    && BlowOf(entry, level) is { } blow ? armed with { Blow = blow } : warner;
            }
        return warners;
    }

    // The part its one action triggers (GSMonsterModBurningGroundNova and its two like).
    static StrikePart? BlowOf(Poe2MonsterSkills.Entry e, int level) =>
        e.Skills.FirstOrDefault(s => s.GeometryShape is not null && s.Spell is not null) is { GeometryShape: { } shape, Spell: { } spell } s
            ? new(null, ActorSkillsPoe2.FirstSkillId + (uint)Poe2MonsterSkills.IndexOf(e, s), s.Id, shape, Poe2MonsterSkills.SpellHit(spell, s.Multiplier, level)) : null;

    static FireSet? FiresOf(Poe2MonsterSkills.Entry e, int level)
    {
        // The trigger's row names what comes at its points: the object, the blast, or a beam whose generic_skill_trigger_skills_with_id
        // names the blast.
        if (e.Skills.FirstOrDefault(s => s.Trigger is { Supported: true }) is not { Trigger: { } trigger } fires
            || e.Skills.FirstOrDefault(s => s.Effect == trigger.Effect) is not { } part) return null;
        uint Id(Poe2MonsterSkills.Skill s) => ActorSkillsPoe2.FirstSkillId + (uint)Poe2MonsterSkills.IndexOf(e, s);
        FireSet Fires(StrikePart? strike, PlantPart? plant) =>
            new(Id(fires), trigger, fires.Animation ?? InstanceSessionPoe2.DefaultSpellKey, fires.CastMs, fires.CooldownMs / 1000.0, strike, plant);
        if (part.Spawn is { ServerSpawns: true, Objects: [{ Becomes: { } variety }] } spawn) return Fires(null, new(spawn, variety));
        var beam = part.Beam is null ? null : part;
        var strikes = beam is null ? part
            : beam.Stat("generic_skill_trigger_skills_with_id") is > 0 and var with ? e.Skills.FirstOrDefault(s => s.Stat("generic_skill_trigger_id") == with) : null;
        if (strikes is not { GeometryShape: { } shape, Spell: { } spell } blast) return null;
        return Fires(new(beam is null ? null : Id(beam), Id(blast), blast.Id, shape, Poe2MonsterSkills.SpellHit(spell, blast.Multiplier, level)), null);
    }

}
