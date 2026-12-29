using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using System.Collections.Concurrent;
using System.Collections;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Xunit.Abstractions;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>The scenes and measures that the tests of the skills and supports share (SkillSurveyPoe2Tests and the classes beside it).</summary>
public abstract class SkillSurveyKitPoe2
{
    // ---- SkillSurveyPoe2Tests ----

    internal const double Frame = 1 / 30.0;
    internal const int Many = 10_000_000;
    internal static readonly MethodInfo Stun = Private("StunMonster"), Electrocute = Private("Electrocute"), AilmentOf = Private("SpellAilmentOf"), Fuel = Private("GainFuel");

    internal static MethodInfo Private(string name) => typeof(InstanceSessionPoe2).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(name);

    /// <summary>What a fight showed: the life the monsters lost, what else changed (names), and digests of the world, of the
    /// world without the player itself (its action, place and pools), and of what the client was sent.</summary>
    internal sealed record Fight(double Lost, HashSet<string> Seen, string World, string Around, string Sent, bool Answered, string? Error, double Taken = 0, IReadOnlyList<string>? Looks = null, IReadOnlyList<string>? Hits = null);

    internal enum Scene
    {
        /// <summary>A pack that lives: near, in a line and far.</summary>
        Pack,
        /// <summary>Corpses lie about, and the pack dies of a hit.</summary>
        Dying,
        /// <summary>Charges are full and the whole pack is frozen and chilled.</summary>
        Frozen,
        /// <summary>Charges are full and the whole pack is shocked.</summary>
        Shocked,
        /// <summary>Charges are full; the pack is heavily stunned and electrocuted, every second monster at a tenth of its life.</summary>
        Stunned,
        /// <summary>Monsters that attack the player.</summary>
        Attacked,
        /// <summary>Charges are full and the whole pack is Parried.</summary>
        Parried,
    }

    internal static Poe2Monster Still(int x, int y, int life, MonsterRarity rarity = MonsterRarity.Normal) =>
        new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, HighLevel, new MonsterObjectPoe2(x, y, (uint)life, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });

    // The monsters of the fights with the gem at its first level are of a low area: a low curse takes no others.
    internal const int HighLevel = 60, LowLevel = 10;

    internal static readonly Lazy<Poe2Monster?> Attacker = new(() => PresetWorldPoe2.Minion("Metadata/Monsters/Zombies/Lumberjack/LumberingDrownedDryUnarmed", 20));

    internal static IReadOnlyList<Poe2Monster> Monsters(Scene scene) => scene switch
    {
        Scene.Dying => [.. Enumerable.Range(0, 6).Select(k => Still(206 + 3 * k, 196 + 2 * k, 50)), .. Enumerable.Range(0, 5).Select(k => Still(205 + 3 * k, 201 + k % 2 * 3, 60)),
            Still(212, 206, 60, MonsterRarity.Rare), Still(216, 200, Many)],
        Scene.Attacked when Attacker.Value is { } z => [.. new[] { (206, 200), (208, 204), (207, 196) }.Select(c => z with { Object = z.Object with { GridX = c.Item1, GridY = c.Item2, Life = Many } })],
        _ => [Still(205, 200, Many), Still(208, 203, Many), Still(207, 196, Many), Still(212, 200, Many, MonsterRarity.Rare), Still(214, 206, Many), Still(220, 200, Many),
            Still(222, 192, Many), Still(232, 202, Many, MonsterRarity.Unique), Still(246, 198, Many)],
    };

    // Bind Spectre is refused without the corpse of a monster that can be a spectre, which a dummy cannot: one lies among the dead.
    internal static bool NeedsSpectre(Poe2Gems.Gem g) => g.Effect.Id == "BindSpectrePlayer";

    internal static readonly Lazy<Poe2Monster?> SpectreCorpse = new(() => PresetWorldPoe2.Minion("Metadata/Monsters/RabidFeralDogMonster/RabidDog", 20));

    internal static CharacterClass ClassOf(Poe2Gems.Gem g) => (g.Weapons ?? []).FirstOrDefault() switch
    {
        6 => CharacterClass.Ranger, 18 => CharacterClass.Mercenary, 16 => CharacterClass.Monk, 17 => CharacterClass.Huntress, 26 => CharacterClass.Druid,
        5 or 10 => CharacterClass.Warrior, _ => g.Intelligence > 0 ? CharacterClass.Sorceress : g.Dexterity > g.Strength ? CharacterClass.Ranger : CharacterClass.Warrior,
    };

    // The first weapon of a kind the gem takes, as the lowest base of its kind; a skill of no weapon is used with none.
    internal static readonly Lazy<Dictionary<int, string?>> Bases = new(() => PresetWorldPoe2.Items.Values.Select(i => i.Wieldable).OfType<int>().Distinct().ToDictionary(w => w, LowestBase));

    internal static string? BaseOf(int wield) => Bases.Value.GetValueOrDefault(wield);
    internal static string? WeaponFor(Poe2Gems.Gem g) => g.Is("RequiresBothHands") || g.Is("DualWieldOnly") ? string.Join(" + ", SkillsWestWorldPoe2.Hands(g).Select(BaseOf))
        : (g.Weapons ?? []).Select(w => BaseOf(w)).FirstOrDefault(b => b is not null);   // one that asks for both hands gets what fills them (AttacksPoe2.HandsAllow)

    internal static string? LowestBase(int wield) => PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable == wield && t.DropLevel > 0 && !t.Id.Contains("Dev") && !t.Id.Contains("Unique") && !t.Id.Contains("Test") && Item.CanSerialize(t.Components))
        .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).FirstOrDefault()?.Id;

    internal static byte[] UseAt(uint skill, int x, int y) => PresetWorldPoe2.UseAt(skill, x, y);
    internal static readonly byte[] Release = Convert.FromHexString("01AC00");
    internal const string AtMonster = "answered on a monster", AtGround = "answered at the ground";

    internal static Fight Play(Poe2Gems table, Poe2Gems.Gem gem, int level, Scene scene, bool use, IReadOnlyList<SavedGem>? socketed = null, int monsterLevel = HighLevel, bool strike = true, bool told = true)
    {
        var seen = new HashSet<string>();
        using var world = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var around = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sentAll = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var monsters = Monsters(scene).Select(m => m with { Level = (byte)monsterLevel }).ToList();
        if (scene == Scene.Dying && NeedsSpectre(gem) && SpectreCorpse.Value is { } corpse)
            monsters[0] = corpse with { Object = corpse.Object with { GridX = monsters[0].Object.GridX, GridY = monsters[0].Object.GridY, Life = monsters[0].Object.Life } };
        double lost = 0, taken = 0;
        List<string> looks = [], hits = [];
        var lives = monsters.Select(m => (double)m.Object.Life).ToArray();
        bool answered = false;
        try
        {
            var s = PresetWorldPoe2.Bare(table, ClassOf(gem), [.. use ? [new SavedGem(gem.Hash, level, 0)] : Array.Empty<SavedGem>(), .. (socketed ?? []).Where(g => use || g.Slot != 0)], monsters);
            double t = 0.01;
            if (WeaponFor(gem) is { } weapon)
            {
                // A shield skill's weapon is the shield; the hand beside it holds a mace.
                if (weapon.Contains("/Shields/") && BaseOf(5) is { } mace) s.Arrange("wear", t, mace);
                s.Arrange("wear", t, weapon);
            }
            s.Arrange("mana", t, "on");
            uint first = InstanceGemsPoe2.GemSkillId(0);
            double life = s.PlayerLife;
            if (scene == Scene.Dying)
                for (int i = 0; i < 6; i++) KillNow(s, i, t);
            void Note(IEnumerable<byte[]> sent, bool answer)
            {
                foreach (var m in sent)
                {
                    if (told) sentAll.AppendData(m);
                    if (m.Length < 2) continue;
                    if (answer && m[0] == 0x01 && m[1] == 0xc8) answered = true;
                }
            }
            var before = new HashSet<uint>(s.MinionIds);
            (int X, int Y) at = s.Walk.Cell(t);
            double next = 0;
            // When the skill is used, where, and how long the button stays down.
            (double At, int X, int Y, double Hold)[] uses = [(0.5, 5, 0, 0.1), (2.0, 12, 0, 1.6), (5.5, 20, 0, 0.1), (7.5, 5, 0, 0.1)];
            // The player's own attacks between them: what empowers or follows an attack shows itself in these.
            double[] strikes = [4.2, 9.2, 10.4];
            int done = 0, struck = 0;
            double release = double.NaN;
            for (; t < 12; t += Frame)
            {
                if (scene is Scene.Frozen or Scene.Shocked or Scene.Stunned or Scene.Parried && (t - Frame < 0.4 && t >= 0.4 || t - Frame < 5.4 && t >= 5.4)) Prepare(s, scene, monsters.Count, t);
                if (done < uses.Length && t >= uses[done].At)
                {
                    var u = uses[done++];
                    s.FillGlory(t);
                    if (gem.Effect.Id == "BloodRagePlayer") s.GainRageNow(20, t);   // it consumes Rage: SkillsEastBloodPoe2Tests
                    Fuel.Invoke(s, [1_000]);   // Incinerate burns what mana spent on other skills gave it
                    SkillsEastWorldPoe2.GiveCombo(s, first, 20, t);   // the Combo that strikes with other skills would have built
                    if (use && !s.ActivePersistent.Contains(first))
                    {
                        // The gem's further skills too (a banner's own).
                        foreach (uint id in s.PlayerSkills.Select(p => p.Id).Where(id => id == first || InstanceGemsPoe2.IsFurtherSkill(id)).ToList())
                        {
                            // Every second use is on a monster under the cursor, as a mark needs it.
                            int target = scene == Scene.Dying ? 12 : Math.Min(done - 1, monsters.Count - 1);
                            var c = s.MonsterCell(target, t);
                            // On a target the message has its cell, at the ground the way from the player.
                            var sent = s.Handle(done % 2 == 0 ? PresetWorldPoe2.UseOn(id, s.MonsterId(target), c.X, c.Y) : UseAt(id, u.X, u.Y), t);
                            Note(sent, true);
                            if (s.LastPlayerAction is { } a && a.SkillId == id) answered = true;
                            if (sent.Any(m => m.Length > 1 && m[0] == 0x01 && m[1] == 0xc8)) seen.Add(done % 2 == 0 ? AtMonster : AtGround);
                        }
                        if (s.ActivePersistent.Contains(first)) answered = true;
                        release = t + u.Hold;
                    }
                }
                if (strike && struck < strikes.Length && t >= strikes[struck])
                {
                    struck++;
                    Note(s.Handle(UseAt(Poe2StartingSkills.WeaponAttackId, 5, 0), t), false);
                    release = t + 0.1;
                }
                if (t >= release) { Note(s.Handle(Release, t), false); release = double.NaN; }
                Note(s.Tick(t), false);
                if (t < next) continue;
                next = t + 0.2;
                var state = new StringBuilder();
                for (int i = 0; i < monsters.Count; i++)
                {
                    var c = s.MonsterCell(i, t);
                    if (s.MonsterLife(i) < lives[i]) hits.Add($"{t:0.0} s #{i} -{lives[i] - s.MonsterLife(i):0}");
                    lives[i] = s.MonsterLife(i);
                    state.Append(s.MonsterLife(i)).Append(',').Append(c.X).Append(',').Append(c.Y).Append(',').Append(Math.Round(s.MonsterActionSpeed(i, t), 3)).Append(',')
                        .Append(Math.Round(s.MonsterChillSlow(i, t), 3)).Append(',').Append(Math.Round(s.MonsterShockFactor(i, t), 3)).Append(',')
                        .Append(s.IsMonsterFrozen(i, t)).Append(s.MonsterHeavyStunned(i, t)).Append(s.MonsterElectrocuted(i, t)).Append(Math.Round(s.MonsterStunShare(i), 3)).Append(';');
                    foreach (string d in s.MonsterDebuffs(i, t)) seen.Add("on monsters: " + d);
                    if (s.IsMonsterFrozen(i, t)) seen.Add("freeze");
                    if (s.MonsterChillSlow(i, t) > 0) seen.Add("chill");
                    if (s.MonsterShockFactor(i, t) > 1) seen.Add("shock");
                    if (s.MonsterElectrocuted(i, t)) seen.Add("electrocute");
                    if (s.MonsterHeavyStunned(i, t)) seen.Add("heavy stun");
                }
                var effects = s.Arrange("effects", t).Result.Data;
                string json = told ? JsonSerializer.Serialize(effects) : "[]";
                state.Append(json);
                foreach (var e in JsonSerializer.Deserialize<List<JsonElement>>(json)!) seen.Add((e.GetProperty("on").GetUInt32() == s.PlayerId ? "on the player: " : "") + e.GetProperty("kind").GetString());
                foreach (uint m in s.MinionIds)
                {
                    if (!before.Contains(m)) seen.Add("minion");
                    state.Append(s.MinionVariety(m)).Append(s.MinionLife(m)).Append(s.MinionLevel(m));
                }
                foreach (var charge in Enum.GetValues<ChargeTypePoe2>())
                {
                    int n = s.Charges(charge, t);
                    state.Append(n);
                    seen.Add($"{n} {charge} charges");
                }
                var cell = s.Walk.Cell(t);
                if (cell != at) seen.Add("the player moves");
                if (s.SpellGroundEffects > 0) seen.Add("ground effect");
                if (s.EmpoweredAttacks > 0) seen.Add("empowered attacks");
                if (s.ActivePersistent.Contains(first)) answered = true;
                if (s.SpiritReserved > 0) seen.Add($"reserves {s.SpiritReserved} Spirit");
                state.Append(s.EmpoweredAttacks).Append(s.SpellGroundEffects);
                if (told)
                {
                    around.AppendData(Encoding.UTF8.GetBytes(state.ToString()));
                    looks.Add(state.ToString());
                }
                taken = Math.Max(taken, life - s.PlayerLife);
                state.Append(cell).Append(s.PlayerLife).Append(',').Append(s.PlayerEnergyShield).Append(',').Append(s.SpiritReserved).Append(s.CooldownEnds(first)).Append(s.LastPlayerAction?.Seconds).Append(s.Walk.Speed);
                if (told) world.AppendData(Encoding.UTF8.GetBytes(state.ToString()));
            }
            for (int i = 0; i < monsters.Count; i++) lost += Math.Max(0, (double)monsters[i].Object.Life - s.MonsterLife(i));
            if (scene == Scene.Dying) lost -= 6 * 50;
        }
        catch (Exception e) { return new(lost, seen, "", "", "", answered, $"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("GameServer.Core.Protocol") || l.Contains("GameServer.Core.World"))?.Trim()}"); }
        return new(lost, seen, Convert.ToHexString(world.GetHashAndReset()), Convert.ToHexString(around.GetHashAndReset()), Convert.ToHexString(sentAll.GetHashAndReset()), answered, null, taken, looks, hits);
    }

    internal static void KillNow(InstanceSessionPoe2 s, int i, double t) => Damage(s, i, 1_000, t);

    internal static void Damage(InstanceSessionPoe2 s, int i, int amount, double t) =>
        ((IEnumerable<byte[]>)Private("DamageMonster").Invoke(s, [i, amount, t, .. Private("DamageMonster").GetParameters().Skip(3).Select(p => p.DefaultValue is DBNull ? null : p.DefaultValue)])!).Count();

    internal static void Prepare(InstanceSessionPoe2 s, Scene scene, int monsters, double t)
    {
        foreach (var charge in Enum.GetValues<ChargeTypePoe2>()) s.GainCharges(charge, 3, t);
        void Ail(int i, params (string Field, double Value)[] set)
        {
            object a = AilmentOf.Invoke(s, [i])!;
            foreach (var (field, value) in set) a.GetType().GetField(field)!.SetValue(a, value);
        }
        for (int i = 0; i < monsters; i++)
            switch (scene)
            {
                case Scene.Frozen: Ail(i, ("FrozenUntil", t + 4), ("ChillUntil", t + 4), ("Slow", 0.3)); break;
                case Scene.Shocked: Ail(i, ("ShockUntil", t + 4), ("Shock", 0.2)); break;
                case Scene.Parried: _ = s.ParryMonster(i, t).Count(); break;
                case Scene.Stunned:
                    if (i % 2 == 0 && t < 1) Damage(s, i, Many / 10 * 9, t);
                    _ = ((IEnumerable<byte[]>)Electrocute.Invoke(s, [i, t, 0u])!).Count();
                    _ = ((IEnumerable<byte[]>)Stun.Invoke(s, [i, Many, 100, t, 1.0, false])!).Count();
                    break;
            }
    }

    internal static Poe2Gems.Combat Without(Poe2Gems.Combat c, string stat) => c with
    {
        Sets = c.Sets?.Select(l => l with { Stats = l.Stats.Where(p => p.Key != stat).ToDictionary(p => p.Key, p => p.Value) }).ToList(),
        // What gems.py works out of the stat.
        AddedAttackMs = stat == "total_attack_time_+_ms" ? 0 : c.AddedAttackMs,
        AddedReach = stat == "attack_maximum_action_distance_+" ? 0 : c.AddedReach,
        DurationMs = stat == "base_skill_effect_duration" ? 0 : c.DurationMs,
        MinionLimit = stat.StartsWith("base_number_of_") && stat.EndsWith("_allowed") ? 0 : c.MinionLimit,
        Hits = [.. c.Hits.Select(h => stat switch
        {
            "base_number_of_projectiles" => h with { Projectiles = Math.Min(h.Projectiles, 1) },
            "projectile_base_number_of_targets_to_pierce" or "always_pierce" => h with { Pierce = 0 },
            "number_of_chains" => h with { Chains = 0 },
            "active_skill_hit_damage_stun_multiplier_+%_final" => h with { Stun = 0 },
            "active_skill_base_area_of_effect_radius" => h with { Radius = 0 },
            "is_area_damage" => h with { Flags = h.Flags & ~(Poe2Gems.HitFlags)2 },
            _ => h,
        })],
        Shot = c.Shot is { } shot ? shot with { Combat = Without(shot.Combat, stat) } : null,
    };

    internal static Poe2Gems.Gem Without(Poe2Gems.Gem g, string stat) => g with
    {
        Effect = g.Effect with { Sets = g.Effect.Sets?.Select(s => s with { Flags = [.. s.Flags.Where(f => f != stat)], Stats = s.Stats.Where(p => p.Key != stat).ToDictionary(p => p.Key, p => p.Value) }).ToList() },
        Levels = [.. g.Levels.Select(l => l with { Combat = l.Combat is { } c ? Without(c, stat) : null })],
    };

    // Stats of how the client plays or describes the skill, by their names: not effects of the server's.
    internal static readonly string[] Shown = ["can_perform_skill_while_moving", "movement_speed_+%_final_while_performing_action", "movement_speed_acceleration_+%_per_second_while",
        "movement_speed_while_performing_action_locked", "quality_display", "projectile_uses_contact", "precise_cursor_targeting", "has_modular_projectiles", "should_use_additive",
        "active_skill_show_", "base_skill_show_", "skill_can_fire_", "base_is_projectile"];

    internal static IEnumerable<string> Stats(Poe2Gems.Gem g, int level)
    {
        var combat = g.At(level)?.Combat;
        return (g.Effect.Sets ?? []).SelectMany(s => s.Flags.Concat(s.Stats.Keys))
            .Concat(combat?.Sets?.SelectMany(l => l.Stats.Keys) ?? []).Concat(combat?.Shot?.Combat.Sets?.SelectMany(l => l.Stats.Keys) ?? []).Distinct().Where(s => !Shown.Any(s.StartsWith)).Order(StringComparer.Ordinal);
    }

    // What a skill needs beside it: a meta gem a spell in it (Blasphemy a curse), an offering a skeleton.
    internal static IReadOnlyList<SavedGem> Socketed(Poe2Gems.Gem g)
    {
        static SavedGem Gem(string effect, int slot, int? socket) => new(PresetWorldPoe2.Gems.Gems.First(x => x.Effect.Id == effect).Hash, 1, slot, socket);
        bool Is(string type) => g.Effect.Types?.Contains(type) == true;
        return g.Effect.Id == "WeaverTrapThrowPlayer" ? [Gem("FireTrapThrowPlayer", 0, 0)] : Is("IsBlasphemy") ? [Gem("EnfeeblePlayer", 0, 0)] : Is("Meta") || Is("GeneratesEnergy") ? [Gem("SparkPlayer", 0, 0)]
            : Is("Offering") || Is("CommandsMinions") ? [Gem("SummonSkeletalSnipersPlayer", 1, null)] : [];
    }

    internal static List<Poe2Gems.Gem> Player() => [.. PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind && g.CraftingLevel > 0 && !g.Name.Contains("DNT") && g.Name != "Coming Soon")
        .OrderBy(g => g.CraftingLevel).ThenBy(g => g.Row)];

    // The skills whose use the server does not answer: this list may only become shorter (Agents/docs/poe2-skill-survey.md).
    // Detonate: rightly, no trap is armed here.
    internal static readonly string[] Refused = ["Detonate"];

    // ---- EchoingCryPoe2Tests ----

    // A warcry with monsters so many cells to the right, after the way the support asks for.
    internal static (InstanceSessionPoe2 S, double At) Crier(string cry, string? support, MonsterRarity rarity, params int[] away)
    {
        var gem = GemNamed(cry);
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [.. away.Select(x => Still(200 + x, 200, Many, rarity))], new Middle(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (HeldFor(gem) is { } weapon) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        double at = WalkBy(s, -50, 0.5);
        return (s, WalkBy(s, 50, at));
    }

    internal static bool Cries(InstanceSessionPoe2 s, double t) { s.Tick(t); return s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), t).Count > 0; }

    // ---- FlaskSupportsPoe2Tests ----

    internal static int Charges(InstanceSessionPoe2 s, Poe2FlaskRules.Kind kind) =>
        s.Flasks.Where(f => f.X == (kind == Poe2FlaskRules.Kind.Life ? 0 : 1)).Sum(f => f.Item.Charges);

    internal sealed class Fixed(int percent) : SteadyRandom(0) { public override int Next(int max) => Math.Min(max - 1, percent); }

    // ---- FortressPoe2Tests ----

    // What a monster `beside` the aim of a Frost Wall loses when the crystal nearest to it breaks. With a support its crystals stand
    // round the aim, on a circle whose length is the wall's, doubled.
    internal static int Burst(string? support, int beside)
    {
        var gem = GemNamed("Frost Wall");
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [Still(240, 200 + beside, Many)], new Middle(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 3.5; t += Frame) s.Tick(t);
        var wall = s.FrostWallCrystals.Select(o => o.Cell).ToList();
        Assert.True(wall.Count > 4);
        if (support is null) Assert.All(wall, o => Assert.Equal(240, o.X));
        else Assert.All(wall, o => Assert.Equal(WallLength("Frost Wall") / Math.PI, Math.Sqrt((o.X - 240) * (o.X - 240) + (o.Y - 200) * (o.Y - 200)), 1.0));
        var ice = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_iceWall", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!).Cast<object>().MinBy(o =>
        {
            var (x, y) = ((int, int))o.GetType().GetProperty("Cell")!.GetValue(o)!;
            return Math.Abs(x - 240) + Math.Abs(y - 200 - beside);
        })!;
        Assert.Equal(Many, s.MonsterLife(0));       // it rises without a hit
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "StrikeIce", ice, 1e9, 3.5)!).Count();
        for (double t = 3.5; t < 4; t += Frame) s.Tick(t);
        return Many - s.MonsterLife(0);
    }

    internal static int WallLength(string wall) => GemNamed(wall).At(20)!.Combat!.Sets!.Max(l => l.Stats.GetValueOrDefault("wall_maximum_length"));

    // ---- HazardFieldsPoe2Tests ----

    internal const string Grasp = "Chayula's Grasp", Fungal = "Fungal Terrain";

    // ---- LineageBuffsPoe2Tests ----

    // A skill in the first slot, another with the support in the second, more without one.
    internal static InstanceSessionPoe2 Second(string first, string second, string? support, string[] others, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(GemNamed(first).Hash, 20, 0), new(GemNamed(second).Hash, 20, 1)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 1, 0));
        gems.AddRange(others.Select((o, k) => new SavedGem(GemNamed(o).Hash, 20, k + 2)));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(first)), gems, monsters, new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (BestFor(GemNamed(first)) is { } weapon) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        s.Tick(0.1);
        return s;
    }

    internal static int Broken(InstanceSessionPoe2 s) => ((Dictionary<int, int>)Hidden(s, "_armourBroken")!).GetValueOrDefault(0);
    internal static int Run(object? messages) => ((IEnumerable<byte[]>)messages!).Count();
    internal static Poe2Monsters.Attack BlowOf(int damage) => new(damage, damage, 2000, 7, 21391, 26777);

    // A monster's hit on the player, as its own swing makes it.
    internal static void Struck(InstanceSessionPoe2 s, int damage, double at) => WornStats.Call(s, "DamagePlayer", BlowOf(damage), at, 0, false);

    internal static Dictionary<uint, int> Bolts(InstanceSessionPoe2 s) => (Dictionary<uint, int>)Hidden(s, "_bolts")!;

    // ---- LineageSupportsPoe2Tests ----

    // The first skill gem the support supports, of those that meet the test.
    internal static string SkillFor(string support, Func<Poe2Gems.Gem, bool>? of = null) =>
        Player().First(g => !Refused.Contains(g.Name) && SupportsPoe2.Compatible(g, [(GemNamed(support), 1)]).Count == 1 && of?.Invoke(g) != false).Name;

    // One use's damage on the monster beside the player.
    internal static double Dealt(InstanceSessionPoe2 s, double at = 0.5) => Lost(WithMana(s), at);

    // Armour broken by the first skill.
    internal static void BreakBy(InstanceSessionPoe2 s, int by, double at) => _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2)
        .GetMethod("BreakArmour", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(uint), typeof(int), typeof(int), typeof(double), typeof(bool)])!.Invoke(s, [First, 0, by, at, false])!).Count();

    internal static void Rage(InstanceSessionPoe2 s, int rage) => WornStats.Set(s, "_rage", rage);

    // A roll after another, the last one again and again.
    internal sealed class InTurn(params double[] rolls) : SteadyRandom(1)
    {
        int next;
        public override double NextDouble() => rolls[Math.Min(next++, rolls.Length - 1)];
        protected override double Sample() => NextDouble();
        public override int Next(int max) => (int)(NextDouble() * max);
        public override int Next(int min, int max) => min + (int)(NextDouble() * (max - min));
    }

    // A hit of the one type, with the support or without: what it inflicts on a monster of little life.
    internal static (bool Frozen, double Shock, double Ignite) Inflicted(string skill, string? support, Poe2DamageType type)
    {
        var s = WithMana(Leveled(skill, support, 1, Still(205, 200, 4_000)));
        WornStats.Set(s, "_random", new Middle(0));
        var m = support is null ? new SkillModifiers() : SupportsPoe2.Modifiers(GemNamed(skill), [(GemNamed(support), 1)]);
        for (int k = 0; k < 8; k++)
            SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), m, 0, new List<(Poe2DamageType, int)> { (type, 1_000) }, 1 + k * 0.1, false);
        object a = AilmentOf.Invoke(s, [0])!;
        double ignite = ((System.Collections.IEnumerable)Hidden(s, "_spellDots")!).Cast<object>().Where(d => (string)Read(d, "Key") == "ignite").Select(d => (double)Read(d, "PerSecond")).DefaultIfEmpty(0).Max();
        return (s.IsMonsterFrozen(0, 1.71), (double)Read(a, "Shock"), ignite);
    }

    internal static object Read(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) ?? o.GetType().GetField(name)!.GetValue(o)!;

    // ---- MovedDistancePoe2Tests ----

    // The player walks so many cells along x and stands; the time after it.
    internal static double WalkBy(InstanceSessionPoe2 s, int cells, double at)
    {
        s.Handle(HeldSkillsPoe2Tests.Move(Math.Sign(cells), 0), at);
        double from = s.Walk.PeekPosition(at).Position.X, t = at;
        // She walks on for a beat after the key is let go (DirectionWalk.StopOnTheBeat), and that way counts: so it is let go a beat before the last cell.
        double after = InstanceSessionPoe2.StopWalksOn ? s.Walk.Speed * InstanceSessionPoe2.FrameMs / 1000.0 : 0;
        while (Math.Abs(s.Walk.PeekPosition(t).Position.X - from) + after < Math.Abs(cells)) { t += 0.01; s.Tick(t); }
        s.Handle(HeldSkillsPoe2Tests.Move(0, 0), t);
        return t + 0.05;
    }

    // ---- RemnantSupportsPoe2Tests ----

    internal static int Maximum(InstanceSessionPoe2 s, string pool) =>
        (int)typeof(InstanceSessionPoe2).GetField(pool, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;

    internal static void PutPlayer(InstanceSessionPoe2 s, int x, int y, double now)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var walk = s.GetType().GetField("Walk", all)?.GetValue(s) ?? s.GetType().GetProperty("Walk", all)!.GetValue(s)!;
        walk.GetType().GetMethods(all).First(m => m.Name == "Place" && m.GetParameters().Length == 3).Invoke(walk, [x, y, now]);
    }

    // Life Remnants on, the player at half life; a remnant left `cells` away at 1.
    internal static InstanceSessionPoe2 Remnant(string? support, int cells, string left = "LeaveLifeRemnant", double roll = 0.99)
    {
        var s = Equipped(left == "LeaveLifeRemnant" ? "Life Remnants" : "Mana Remnants", support, [], Still(200 + cells, 200, Many));
        foreach (string regenerates in new[] { "mana_regeneration_rate_+%", "life_regeneration_rate_+%" }) s.BonusPlayerStats[regenerates] = -1000;
        s.Tick(0.6);
        s.SetPools(life: Maximum(s, "_maximumLife") / 2, mana: Maximum(s, "_maximumMana") / 4);
        s.ChargeRandom = new Fixed((int)(roll * 100));
        WornStats.Call(s, left, 0, 1.0);
        return s;
    }

    internal static double Gained(InstanceSessionPoe2 s, double until, bool mana)
    {
        int Now() => mana ? s.PlayerMana : s.PlayerLife;
        int before = Now(), most = 0;
        for (double t = 1; t < until; t += Frame) { int was = Now(); s.Tick(t); most = Math.Max(most, Now() - was); }
        return most;
    }

    // ---- RequirementSupportsPoe2Tests ----

    internal static double AttackFreeAt(InstanceSessionPoe2 s) => (double)typeof(InstanceSessionPoe2)
        .GetField("_attackFreeAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;

    internal static bool HasSteps => PresetWorldPoe2.Ready && PresetWorldPoe2.Clips.HasSteps;

    // ---- RunicSupportsPoe2Tests ----

    internal static readonly Lazy<Poe2MonsterRarity.Table> RareMods = new(() => Poe2MonsterRarity.Load(PresetWorldPoe2.Table("monster-mods.json")));

    internal static Poe2Monster Rare(int x, int life, params string[] mods)
    {
        var affixes = mods.Select(id => RareMods.Value.Affixes.Single(a => a.Id == id)).ToList();
        return Still(x, 200, life, MonsterRarity.Rare) with { Rolled = new(MonsterRarity.Rare, [], [], new Dictionary<string, int>()) { Affixes = affixes, ModIds = mods } };
    }

    // ---- SpellCopiesPoe2Tests ----

    internal static double Reach(IEnumerable<KeyValuePair<(int X, int Y), List<(double After, double Lost)>>> hit, (int X, int Y) middle) =>
        hit.Max(h => Math.Sqrt(Math.Pow(h.Key.X - middle.X, 2) + Math.Pow(h.Key.Y - middle.Y, 2)));

    // ---- SupportArmedUsesPoe2Tests ----

    // The first gem's skill generates a charge.
    internal static void Generate(InstanceSessionPoe2 s, ChargeTypePoe2 type, double now) =>
        WornStats.Call(s, "GainChargesWithStats", type, 1, now, null, WornStats.Call(s, "SkillStatBag", First));

    internal static void Tell(InstanceSessionPoe2 s, params (string Stat, int Value)[] stats)
    {
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        WornStats.Call(s, "ForgetCombatStats");
    }

    internal static readonly (string, int)[] Thorns = [("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000)];

    // ---- SupportChargesPoe2Tests ----

    internal static InstanceSessionPoe2 Charged(string skill, string? support, ChargeTypePoe2 type, int charges)
    {
        var s = Equipped(skill, support, []);
        if (charges > 0) s.GainCharges(type, charges, 0.45);
        return s;
    }

    // ---- SupportConsumePoe2Tests ----

    internal static Poe2Monster Armoured(int armour, MonsterRarity rarity = MonsterRarity.Normal) =>
        Still(205, 200, Many, rarity) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, armour) };

    // The life the first monster loses to one use of the first skill.
    internal static int Lost(InstanceSessionPoe2 s, double at, double seconds = 2)
    {
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
        s.Handle(Release, at + 0.02);
        To(s, at + 0.03, at + seconds);
        return life - s.MonsterLife(0);
    }

    // The state itself, as a full break leaves it.
    internal static void BreakFully(InstanceSessionPoe2 s, int i, double now) =>
        ((Dictionary<int, double>)Hidden(s, "_armourFullyBrokenUntil")!)[i] = now + InstanceSessionPoe2.FullyBrokenSeconds;

    internal static int After(InstanceSessionPoe2 s, Func<InstanceSessionPoe2, int> read)
    {
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 5.1);
        s.Handle(Release, 5.12);
        To(s, 5.13, 7.5);
        Assert.True(s.MonsterLife(0) < life);
        return read(s);
    }

    // A meta gem in slot 0 with Ice Nova in it and perhaps a support, switched on.
    internal static InstanceSessionPoe2 Meta(string effect, string? support)
    {
        var gem = PresetWorldPoe2.Gems.Gems.Single(g => g.Effect.Id == effect);
        List<SavedGem> gems = [new(gem.Hash, 1, 0), new(GemNamed("Ice Nova").Hash, 1, 0, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Ice Nova")), gems, [Still(205, 200, Many)], new Middle());
        s.Arrange("mana", 0.01, "on");
        To(s, 0.1, 1);
        return s;
    }

    internal static void Energy(InstanceSessionPoe2 s, string from, double units, double at) => WornStats.Call(s, "GainEnergy",
        typeof(InstanceSessionPoe2).GetField(from, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!, units, 0u, 0, at, null);

    internal static void Put(InstanceSessionPoe2 s, string name, object value)
    {
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        if (typeof(InstanceSessionPoe2).GetField(name, Own) is { } field) field.SetValue(s, value);
        else typeof(InstanceSessionPoe2).GetProperty(name, Own)!.SetValue(s, value);
    }

    // ---- SupportFieldsPoe2Tests ----

    internal static void Struck(InstanceSessionPoe2 s, double at) =>
        WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), at, 0, false);

    // A totem with the font beside the player, or the player 5 metres off.
    internal static (InstanceSessionPoe2 S, double At) Font(string? with, int level = 20, int playerX = 200)
    {
        var s = Equipped($"Shockwave Totem:{level}", with, ["Mace Strike"], Still(212, 200, Many));
        s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 1);
        s.Handle(Release, 1.02);
        To(s, 1.03, 2);
        Assert.NotEmpty(s.MinionIds);
        s.Arrange("tp", 2, playerX.ToString(), "200");
        return (s, 2);
    }

    // ---- SupportFightsPoe2Tests ----

    // Every roll at the same share of its range.
    internal sealed class At(double share) : SteadyRandom
    {
        protected override double Sample() => share;
        public override double NextDouble() => share;
        public override int Next(int max) => (int)(share * max);
        public override int Next(int min, int max) => min + (int)(share * (max - min));
    }

    // One use at the first monster: what each has lost at the end, and when it first lost life.
    internal static (int[] Lost, double[] When) Shoot(string skill, string? support, params Poe2Monster[] monsters)
    {
        var s = Equipped(skill, support, [], monsters);
        var at = monsters[0].Object;
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), (int)at.GridX, (int)at.GridY), 0.5);
        s.Handle(Release, 0.52);
        var lost = new int[monsters.Length];
        var when = new double[monsters.Length];
        for (double t = 0.53; t < 5; t += Frame / 4)
        {
            s.Tick(t);
            for (int i = 0; i < monsters.Length; i++)
                if (lost[i] == 0 && s.MonsterLife(i) < Many) (lost[i], when[i]) = (Many - s.MonsterLife(i), t);
        }
        return (lost, when);
    }

    // ---- SupportHitsPoe2Tests ----

    internal static bool HitSupports => PresetWorldPoe2.Ready;
    internal static Poe2Gems.Gem GemNamed(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);

    // The player with the skill, its weapon and the support, a monster beside it.
    internal static InstanceSessionPoe2 Armed(string skill, string? support, int life = Many, MonsterRarity rarity = MonsterRarity.Normal, int armour = 0, int evasion = 0,
        double share = 0.5, int? gemLevel = null, int supportLevel = 1, string? second = null, (int X, int Y)[]? others = null)
    {
        var gem = GemNamed(skill);
        List<SavedGem> gems = [new(gem.Hash, gemLevel ?? gem.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, supportLevel, 0, 0));
        if (second is not null) gems.Add(new(GemNamed(second).Hash, GemNamed(second).Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), 1));
        var monster = Still(205, 200, life, rarity) with { LevelStats = new(HighLevel, life, 0, 0, 0, evasion, armour) };
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [monster, .. (others ?? []).Select(o => Still(o.X, o.Y, life, rarity) with { LevelStats = monster.LevelStats })], new Middle(share));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);   // no critical hits
        if (HeldFor(gem) is { } weapon)
        {
            if (weapon.Contains("/Shields/") && Best(5) is { } mace) s.Arrange("wear", 0.01, mace);
            s.Arrange("wear", 0.01, weapon);
        }
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        return s;
    }

    // One use at `at`, its key let go at once, and the time to `until`; when the monster first lost life (NaN: it did not).
    internal static double Strike(InstanceSessionPoe2 s, double at, double until, Func<double, bool>? stop = null)
    {
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
        s.Handle(Release, at + 0.02);
        double hit = double.NaN;
        for (double t = at + 0.03; t < until; t += Frame)
        {
            s.Tick(t);
            if (double.IsNaN(hit) && s.MonsterLife(0) < life) hit = t;
            if (stop?.Invoke(t) == true) break;
        }
        return hit;
    }

    // The i-th monster's stun bar as good as full: the next hit stuns it heavily.
    internal static void NearlyStunned(InstanceSessionPoe2 s, int i = 0)
    {
        var poise = (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", i)!;
        poise.Buildup = (double)WornStats.Call(s, "MonsterStunThreshold", i)! * 0.99999;
        poise.LastHit = 1000;   // no decay
    }

    internal static void VanguardGuards(string support, int level, int light, int heavy)
    {
        // A weak monster, stunned by every hit; one whose bar is nearly full, stunned heavily.
        foreach (bool heavily in new[] { false, true })
        {
            var s = Armed("Resonating Shield", support, heavily ? 2_000 : Many, share: heavily ? 0.9999 : 0, supportLevel: level);   // 0.9999: no light stun
            double stunned = double.NaN;
            for (double t = 0.5; t < 30 && double.IsNaN(stunned); t += 1.5)
            {
                if (heavily) s.LeaveMonsterLife(0, 2_000);
                Strike(s, t, t + 1.5, at => { if (s.PlayerGuard(at) > 0) stunned = at; return s.PlayerGuard(at) > 0; });
                if (!heavily && double.IsNaN(stunned))   // a stun as light as the hit's chance gives
                {
                    WornStats.Call(s, "NoteHitSkill", 0, InstanceGemsPoe2.GemSkillId(0));
                    WornStats.Call(s, "DamageMonster", 0, (int)(Many * 0.4), t + 1.5, 0, false, true, false);
                    stunned = t + 1.5;
                }
            }
            Assert.False(double.IsNaN(stunned), $"never stunned, heavily: {heavily}");
            Assert.Equal(heavily, s.MonsterHeavyStunned(0, stunned));
            Assert.Equal(heavily ? light + heavy : light, s.PlayerGuard(stunned));
            Assert.True(s.PlayerGuard(stunned + 3.9) > 0);
            Assert.Equal(0, s.PlayerGuard(stunned + 4.05));
        }
        SupportProof.At(support, level, "gain_X_guard_on_stun", "gain_X_guard_on_heavy_stun", "guard_on_stun_guard_duration_ms");
    }

    // ---- SupportLedgerPoe2Tests ----

    // `share`: what a chance is held against (the server draws amounts as whole numbers); 0 lets every chance come off.
    internal sealed class Middle(double share = 0.5) : SteadyRandom
    {
        protected override double Sample() => share;
        public override double NextDouble() => share;
        public override int Next() => int.MaxValue / 2;
        public override int Next(int max) => max / 2;
        public override int Next(int min, int max) => min + (max - min) / 2;
        public override float NextSingle() => 0.5f;
        public override void NextBytes(byte[] buffer) => Array.Fill(buffer, (byte)0x80);
        public override void NextBytes(Span<byte> buffer) => buffer.Fill(0x80);
    }

    // A chance is held against `share` also where the server draws a whole percent.
    internal sealed class Percent(double share) : SteadyRandom(1)
    {
        protected override double Sample() => share;
        public override double NextDouble() => share;
        public override int Next(int max) => (int)(max * share + 1e-9);
        public override int Next(int min, int max) => min + (int)((max - min) * share + 1e-9);
    }

    // The best base of the skill's weapon: with a first level's a hit is of a few points, and an amount is lost in the rounding.
    internal static readonly Lazy<Dictionary<int, string?>> BestBases = new(() => PresetWorldPoe2.Items.Values.Select(i => i.Wieldable).OfType<int>().Distinct().ToDictionary(w => w, w => PresetWorldPoe2.Items.Values
        .Where(t => t.Wieldable == w && Poe2Items.IsGearBase(t)).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).FirstOrDefault()?.Id));

    internal static string? Best(int wield) => BestBases.Value.GetValueOrDefault(wield);
    internal static string? BestFor(Poe2Gems.Gem g) => (g.Weapons ?? []).Select(Best).FirstOrDefault(b => b is not null);

    // What "wear" is told for the skill: that one, or what fills both hands of a skill that asks for them (AttacksPoe2.HandsAllow).
    internal static string? HeldFor(Poe2Gems.Gem g) => g.Is("RequiresBothHands") || g.Is("DualWieldOnly")
        ? string.Join(" + ", SkillsWestWorldPoe2.Hands(g).Select(Best)) : BestFor(g);

    /// <summary>One use: the life its first damage took from the monster beside the player, the seconds of its action, its mana,
    /// and how far from the place it was used at a monster was damaged. <c>Lasts</c>:
    /// the longest time of a buff the use gave that is no ailment; <c>Ailments</c>: the time of each ailment on the monster;
    /// <c>OverTime</c>: what it lost in the second after the first hit's.</summary>
    internal sealed record Use(double Damage, double Seconds, int Mana, double Reach, double Lasts, IReadOnlyDictionary<string, double> Ailments, double OverTime, int Hits = 1);

    internal static object? Hidden(InstanceSessionPoe2 s, string field) => typeof(InstanceSessionPoe2).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) is { } own
        ? own.GetValue(s) : typeof(InstanceSessionPoe2).GetProperty(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s);   // the energy shield is a property

    // The share below which a chance comes off, to a thousandth: the chance itself.
    internal static double Chance(Func<double, bool> comes)
    {
        if (!comes(0)) return 0;
        double low = 0, high = 1;
        while (high - low > 0.0005) if (comes((low + high) / 2)) low = (low + high) / 2; else high = (low + high) / 2;
        return low;
    }

    // ---- SupportLineageFieldsPoe2Tests ----

    internal const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    internal static object Of(object o, string field) => o.GetType().GetField(field, AnyMember)?.GetValue(o) ?? o.GetType().GetProperty(field, AnyMember)!.GetValue(o)!;
    internal static void Set(object o, string field, object value) => o.GetType().GetField(field, AnyMember)!.SetValue(o, value);

    // ---- SupportLineageTriggersPoe2Tests ----

    internal static object Member(object of, string name)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        return of.GetType().GetField(name, all)?.GetValue(of) ?? of.GetType().GetProperty(name, all)!.GetValue(of)!;
    }

    internal static bool Supports(string skill, string support) => SupportsPoe2.Taken(GemNamed(skill), [(GemNamed(support), 1)]).Count > 0;

    // ---- SupportRulesPoe2Tests ----

    internal static int LevelWith(string skill, params string[] supports)
    {
        var s = EquippedWith(skill, supports, 1, Still(205, 200, Many));
        return s.GemLevelInUse(0);
    }

    // ---- SupportSealsPoe2Tests ----

    internal static uint First => InstanceGemsPoe2.GemSkillId(0);

    // How many areas a Freezing Salvo at the ground makes when it is used at a time.
    internal static int Salvo(string? support, double when, out int left)
    {
        var s = Equipped("Freezing Salvo", support, [], Still(300, 300, Many));
        s.PlayerClips = PresetWorldPoe2.Clips;
        To(s, 0.5, when);
        s.Handle(PresetWorldPoe2.UseAt(First, 30, 0), when);
        left = s.Seals(First);
        s.Handle(Release, when + 0.02);
        return ((System.Collections.ICollection)Hidden(s, "_skillHits")!).Count;
    }

    // ---- SupportStatePoe2Tests ----

    // The skill in slot 0 with the support, the others in the slots after it, and these monsters.
    // A gem is at level 20, or at the level after a colon in its name.
    internal static InstanceSessionPoe2 Equipped(string skill, string? support, string[] others, params Poe2Monster[] monsters) => Equipped(skill, support, others, 1, monsters);

    internal static InstanceSessionPoe2 Equipped(string skill, string? support, string[] others, int supportLevel, params Poe2Monster[] monsters)
    {
        SavedGem At(string named, int slot)
        {
            var (name, most) = named.Split(':') is [var n, var level] ? (n, int.Parse(level)) : (named, 20);
            return new(GemNamed(name).Hash, GemNamed(name).Levels.Where(l => l.GemLevel <= most).Max(l => l.GemLevel), slot);
        }
        List<SavedGem> gems = [At(skill, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, supportLevel, 0, 0));
        gems.AddRange(others.Select((o, k) => At(o, k + 1)));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(skill.Split(':')[0])), gems, monsters.Length > 0 ? monsters : [Still(205, 200, Many)], new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (HeldFor(GemNamed(skill.Split(':')[0])) is { } weapon) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        return s;
    }

    // What the first hit of a use of the slot's skill takes from the monster beside the player.
    internal static double Hit(InstanceSessionPoe2 s, double at, byte slot = 0, double held = 0.02)
    {
        int life = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(slot)), s.MonsterId(0), 205, 200), at);
        bool released = false;
        for (double t = at + 0.01; t < at + held + 3; t += Frame)
        {
            if (!released && t >= at + held) { s.Handle(Release, t); released = true; }
            s.Tick(t);
            if (s.MonsterLife(0) < life) return life - s.MonsterLife(0);
        }
        return 0;
    }

    // How long the first skill's ammunition reloads: loaded for the first time (a switch, 0.3 s), one bolt fired, and reloaded by hand.
    internal static double Reloads(InstanceSessionPoe2 s, double at = 0.5)
    {
        void Press(uint skill, double t)
        {
            s.Handle(PresetWorldPoe2.UseAt(skill, 30, 0), t);
            s.Handle(Release, t + 0.01);
            To(s, t + 0.02, t + 1.5);
        }
        Press(First, at);
        int full = s.LoadedBolts(First);
        Press(s.NextAmmoUse(First), at + 1.5);
        Assert.True(s.LoadedBolts(First) < full);
        Assert.True((double)Hidden(s, "_attackFreeAt")! <= at + 3);
        s.Handle(PresetWorldPoe2.UseAt(First, 30, 0), at + 3);
        s.Handle(Release, at + 3.01);
        double seconds = (double)Hidden(s, "_attackFreeAt")! - (at + 3);
        To(s, at + 3.02, at + 3 + seconds + 0.05);
        Assert.Equal(full, s.LoadedBolts(First));
        return seconds;
    }

    internal static void To(InstanceSessionPoe2 s, double from, double until) { for (double t = from; t < until; t += Frame) s.Tick(t); }

    // ---- SupportSurveyPoe2Tests ----

    internal const int SkillsPerSupport = 6;

    // The skills a support is tried with: ones it can support, each the one with the most types none before it has.
    internal static List<Poe2Gems.Gem> SkillsFor(Poe2Gems.Gem support, IReadOnlyList<Poe2Gems.Gem> skills, int most = SkillsPerSupport)
    {
        var fit = skills.Where(s => SupportsPoe2.Compatible(s, [(support, 1)]).Count == 1).ToList();
        var chosen = new List<Poe2Gems.Gem>();
        var types = new HashSet<string>();
        while (chosen.Count < most && fit.Count > 0)
        {
            var next = fit.MaxBy(s => (s.Effect.Types ?? []).Count(t => !types.Contains(t)))!;
            fit.Remove(next);
            types.UnionWith(next.Effect.Types ?? []);
            chosen.Add(next);
        }
        return chosen;
    }

    // ---- SupportTextsPoe2Tests ----

    internal static InstanceSessionPoe2 Leveled(string skill, string? support, int level, params Poe2Monster[] monsters) =>
        EquippedWith(skill, support is null ? [] : [support], level, monsters);

    // A level 20 skill with several supports, all of one level.
    internal static InstanceSessionPoe2 EquippedWith(string skill, string[] supports, int level, params Poe2Monster[] monsters)
    {
        var gem = GemNamed(skill);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), [new(gem.Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(GemNamed(n).Hash, level, 0, k))], monsters, new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (HeldFor(gem) is { } weapon) s.Arrange("wear", 0.01, weapon);
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        return s;
    }

    // How far a use at the monster `cells` away pushes it.
    internal static double PushedBy(string skill, string? support, int cells)
    {
        var s = Equipped(skill, support, [], Still(200 + cells, 200, Many));
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 200 + cells, 200), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 3; t += Frame) s.Tick(t);
        Assert.True(s.MonsterLife(0) < Many, $"{skill} hits at {cells}");
        var at = s.MonsterCell(0, 3);
        return Math.Sqrt(Math.Pow(at.X - 200 - cells, 2) + Math.Pow(at.Y - 200, 2));
    }

    internal static InstanceSessionPoe2 WithMana(InstanceSessionPoe2 s) { s.Arrange("mana", 0.49, "on"); return s; }

    // ---- SupportTriggers2Poe2Tests ----

    internal static void Break(InstanceSessionPoe2 s, object crystal, int by, double at) => WornStats.Call(s, "StrikeStanding", crystal, by, by, at);

    // ---- SupportTriggersPoe2Tests ----

    internal static Poe2Gems.Gem Effect(string id) => PresetWorldPoe2.Gems.Triggered(id) ?? throw new InvalidOperationException($"{id} is not in gems.json");

    // The share of the weapon's damage a gem's first hit deals at a level.
    internal static double Share(Poe2Gems.Gem gem, int level) => 1 + gem.At(level)!.Combat!.Hits[0].Multiplier / 10000.0;

    // One use of the first skill on the first monster, from beside it.
    internal static void UseFirst(InstanceSessionPoe2 s, double at, double until)
    {
        s.Arrange("tp", at - 0.01, "200", "200");
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
        s.Handle(Release, at + 0.02);
        To(s, at + 0.03, until);
    }

    internal static void Life(InstanceSessionPoe2 s, int i, int life) => ((int[])Hidden(s, "_monsterLife")!)[i] = life;

    internal static void Afflict(InstanceSessionPoe2 s, int i, string dot, double perSecond, double until) =>
        WornStats.Call(s, "SpellAddDot", i, dot, perSecond, until, 0.45, dot == "ignite" ? "ignited" : dot, null, null);

    // What each monster has lost.
    internal static int[] Losses(InstanceSessionPoe2 s, int monsters) => [.. Enumerable.Range(0, monsters).Select(i => Many - s.MonsterLife(i))];

    // ---- SupportUsesPoe2Tests ----

    internal static uint Slot(byte k) => InstanceGemsPoe2.GemSkillId(k);

    internal static void GiveCombo(InstanceSessionPoe2 s, uint skill, int count, double now) =>
        ((Dictionary<uint, (int, double)>)Hidden(s, "_combo")!)[skill] = (count, now + 6);

    // The Combo the first skill has after so many hits of the second one, a Mace Strike.
    internal static (InstanceSessionPoe2 World, double At) Struck(string skill, string? support, int strikes, string? onStrike = null, double roll = 0.5, Action<InstanceSessionPoe2>? prepare = null)
    {
        List<Accounts.SavedGem> gems = [new(GemNamed(skill).Hash, 20, 0), new(GemNamed("Mace Strike").Hash, 20, 1)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        if (onStrike is not null) gems.Add(new(GemNamed(onStrike).Hash, 1, 1, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(skill)), gems, [Still(205, 200, Many)], new Middle(roll));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        s.ChargeRandom = new Percent(roll);
        if (HeldFor(GemNamed(skill)) is { } weapon) s.Arrange("wear", 0.01, weapon);
        To(s, 0.02, 0.5);
        WithMana(s);
        prepare?.Invoke(s);
        double at = 0.5;
        for (int k = 0; k < strikes; k++, at += 1.6)
        {
            s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), at);
            s.Handle(Release, at + 0.02);
            To(s, at + 0.03, at + 1.6);
        }
        return (s, at);
    }

    // ---- TimingSupportsPoe2Tests ----

    // How much longer than its weapon's attack Snipe's clip lasts, by the gem's data: its multiplier over its own attack speed.
    internal static double SnipeStretch => GemNamed("Snipe").Effect.Sets![0].Stats["skill_animation_duration_multiplier_override"] / ((100 + GemNamed("Snipe").Levels[0].Combat!.AttackSpeed) / 100.0);

    // Snipe held from `at` and let go within its window, or before it: what the monster lost, and how long the window was.
    internal static (double Lost, double Window) Snipe(InstanceSessionPoe2 s, double at, bool perfect)
    {
        s.PlayerClips = PresetWorldPoe2.Clips;
        double before = s.MonsterLife(0);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), at);
        var (from, to) = s.PerfectWindow!.Value;
        double release = perfect ? from + 0.02 : from - 0.1;
        bool held = true;
        for (double t = at + 0.01; t < release + 1.5; t += 0.01)
        {
            if (held && t >= release) { s.Handle(Release, t); held = false; }
            s.Tick(t);
        }
        return (before - s.MonsterLife(0), to - from);
    }
}
