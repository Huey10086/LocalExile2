using System.Globalization;
using System.Reflection;
using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>Every melee skill used on one living target, near and far, at two attack speeds, and once more right after: when the server takes
/// the target's life, against the contacts of the clip the client plays for it (player-clips.json, at the action's own time). A target must
/// not die before the blow. Game_POE2_BLOW_TIMES names a file for the whole table. A time without a contact in the data is a gap: written, not judged.</summary>
public class BlowTimesPoe2Tests : SkillSurveyKitPoe2
{
    const double Step = 0.002, Early = 0.05;

    sealed record Row(string Skill, string Effect, string Weapon, int Cells, int Speed, int Use, double Seconds, double? Hit, double[] Contacts, string Gap, string Note);

    static readonly FieldInfo ActionTiming = typeof(InstanceSessionPoe2).GetField("_actionTiming", BindingFlags.Instance | BindingFlags.NonPublic)!;

    internal static object? Get(object o, string property) => o.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(o);

    // The first contacts the client may play: of each part of the skill's chain, and of its other clips (readied, empowered, a finisher).
    // Of a channel that is let go only its end's, whose own time that is: it strikes in the clip of the end.
    internal static double[] Contacts(InstanceSessionPoe2 s, string effect, double seconds, bool end = false)
    {
        var keys = (Dictionary<string, string>)typeof(Poe2PlayerClips).GetField("_effects", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s.PlayerClips)!;
        int? main = ((Poe2Items.ItemType?)Get(s, "MainHand"))?.Stance, off = ((Poe2Items.ItemType?)Get(s, "OffHand"))?.Stance;
        string type = (string)Get(Get(s, "ClassRow")!, "ObjectType")!;
        return [.. keys.Keys.Where(k => k == effect || k.StartsWith(effect + "|", StringComparison.Ordinal)).Prepend(effect).Distinct()
            .Where(k => !end || k.EndsWith("|end", StringComparison.Ordinal) || k.EndsWith("|perfect", StringComparison.Ordinal))
            .SelectMany(k => Enumerable.Range(0, 8).Select(part => s.PlayerClips.Contact(type, k, main, off, seconds, null, part).Timing))
            .Where(t => t is { Contacts.Length: > 0 }).Select(t => Math.Round(t!.Contacts[0], 4)).Distinct().Order()];
    }

    // Why the data does not give this attack one time, "" when it does.
    static string Gap(InstanceSessionPoe2 s, string effect, double seconds) =>
        s.PlayerClips.Contact((string)Get(Get(s, "ClassRow")!, "ObjectType")!, effect, ((Poe2Items.ItemType?)Get(s, "MainHand"))?.Stance, ((Poe2Items.ItemType?)Get(s, "OffHand"))?.Stance, seconds, null, 0).Gap ?? "";

    // With a zombie's body: without one a clip that carries her runs on through the target, as it never does in the client.
    static Poe2Monster Body(int x) => Still(x, 200, Many) is var m ? m with { Variety = new(m.VarietyId, m.Row, [.. MonsterObjectPoe2.BaseComponents], ObjectSize: 2, SecondarySize: 4) } : m;

    // A session with the skill in hand; how the weapon was put on.
    static (InstanceSessionPoe2 S, uint Skill, string Worn) World(Poe2Gems.Gem? gem, string weapon, int cells, int speed)
    {
        var @class = gem is null ? CharacterClass.Warrior : ClassOf(gem);
        IReadOnlyList<SavedGem> gems = gem is null ? [] : [new(gem.Hash, gem.Levels.Where(l => l.GemLevel <= 20).Max(l => l.GemLevel), 0), .. Socketed(gem)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, @class, gems, [Body(200 + cells)], new Middle(0.5));
        s.PlayerClips = PresetWorldPoe2.Clips;
        if (speed != 0) s.BonusPlayerStats["attack_speed_+%"] = speed;
        if (weapon.Contains("/Shields/") && BaseOf(5) is { } mace) weapon = mace + " + " + weapon;
        string worn = weapon.Length > 0 ? s.Arrange("wear", 0.01, weapon).Result.Text : "";
        s.Arrange("mana", 0.01, "on");
        return (s, gem is null ? weapon.Length > 0 ? Poe2StartingSkills.WeaponAttackId : Poe2StartingSkills.PunchId : InstanceGemsPoe2.GemSkillId(0), worn);
    }

    static void Ready(InstanceSessionPoe2 s, Poe2Gems.Gem? gem, uint skill, double t)
    {
        foreach (var charge in Enum.GetValues<ChargeTypePoe2>()) s.GainCharges(charge, 3, t);
        s.FillGlory(t);
        Fuel.Invoke(s, [1_000]);
        if (gem is not null) SkillsEastWorldPoe2.GiveCombo(s, skill, 20, t);
    }

    static IEnumerable<Row> Play(Poe2Gems.Gem? gem, string weapon, int cells, int speed)
    {
        // The twin does all the same but the use that is measured, so that what an earlier use still does (a bleeding, a disk on its way back)
        // is not taken for the blow.
        var (s, skill, worn) = World(gem, weapon, cells, speed);
        var twin = World(gem, weapon, cells, speed).S;
        double t = 0.01;
        for (; t < 0.5; t += Frame) { s.Tick(t); twin.Tick(t); }
        for (int use = 1; use <= (cells == 4 ? 2 : 1); use++)
        {
            Ready(s, gem, skill, t); Ready(twin, gem, skill, t);
            double begun = t;
            void Use(InstanceSessionPoe2 on) { var at = on.MonsterCell(0, t); on.Handle(PresetWorldPoe2.UseOn(skill, on.MonsterId(0), at.X, at.Y), t); }
            Use(s);
            double release = t + (gem?.Is("Channel") == true ? 1.2 : 0.05), until = t + 4;
            bool held = true;
            double? hit = null;
            (uint SkillId, double Start, double Seconds)? action = null, struck = null;      // struck: the action the blow is of
            for (; t < until; t += Step)
            {
                if (held && t >= release) { s.Handle(Release, t); held = false; }
                if (s.LastPlayerAction is { } a && a.SkillId == skill && a.Start >= begun - 1e-6) { action ??= a; if (hit is null && !(struck?.Start > a.Start)) struck = a; }
                // A channel let go goes on as the same action for the client; its end's own start and time are only noted.
                if (hit is null && ActionTiming.GetValue(s) is ValueTuple<uint, double, double> noted && noted.Item1 == skill && noted.Item2 >= begun - 1e-6
                    && !(struck?.Start > noted.Item2)) struck = noted;
                s.Tick(t); twin.Tick(t);
                if (hit is null && s.MonsterLife(0) < twin.MonsterLife(0)) hit = t;
                if (hit is not null && action is { } done && t > done.Start + done.Seconds + 0.02) break;
            }
            string effect = gem?.Effect.Id ?? (string?)Private("PlayerEffectId").Invoke(s, [skill]) ?? "";
            yield return new(gem?.Name ?? "the weapon's own attack", effect, weapon.Split('/')[^1], cells, speed, use, struck?.Seconds ?? 0, hit - struck?.Start,
                struck is { } own ? Contacts(s, effect, own.Seconds, own.Start > action!.Value.Start + 1e-6 && gem?.Is("Channel") == true) : [], action is { } its ? Gap(s, effect, its.Seconds) : "", action is null ? "no action " + worn : "");
            if (action is null) yield break;
            if (cells != 4) yield break;
            // The twin takes the same first use: a new pair, played up to where the first is now.
            (s, _, _) = World(gem, weapon, cells, speed);
            twin = World(gem, weapon, cells, speed).S;
            for (t = 0.01; t < 0.5; t += Frame) { s.Tick(t); twin.Tick(t); }
            double first = t;
            Ready(s, gem, skill, t); Ready(twin, gem, skill, t);
            Use(s); Use(twin);
            held = true;
            for (; t < action.Value.Start + action.Value.Seconds + 0.01; t += Step)
            {
                if (held && t >= first + (gem?.Is("Channel") == true ? 1.2 : 0.05)) { s.Handle(Release, t); twin.Handle(Release, t); held = false; }
                s.Tick(t); twin.Tick(t);
            }
            if (held) { s.Handle(Release, t); twin.Handle(Release, t); }
        }
    }

    static List<Row> Table(int part, int parts, bool whole)
    {
        var melee = Player().Where(g => g.Is("Attack") && g.Is("Melee") && WeaponFor(g) is not null).ToList();
        var cases = InPartsAttribute.Of(melee.SelectMany(g => g.Is("RequiresBothHands") || g.Is("DualWieldOnly") ? [(Gem: (Poe2Gems.Gem?)g, Weapon: WeaponFor(g)!)]
                : (g.Weapons ?? []).Select(BaseOf).OfType<string>().Distinct().Select(w => (Gem: (Poe2Gems.Gem?)g, Weapon: w)))
            .Concat(new[] { "" }.Concat(melee.SelectMany(g => g.Weapons ?? []).Distinct().Select(BaseOf).OfType<string>().Where(w => !w.Contains("/Shields/"))).Select(w => (Gem: (Poe2Gems.Gem?)null, Weapon: w)))
            .SelectMany(c => new[] { 4, 30 }.SelectMany(cells => new[] { 0, 60 }.Select(speed => (c.Gem, c.Weapon, Cells: cells, Speed: speed)))), part, parts, whole);
        var rows = new List<Row>[cases.Count];
        Parallel.For(0, cases.Count, i =>
        {
            var c = cases[i];
            try { rows[i] = [.. Play(c.Gem, c.Weapon, c.Cells, c.Speed)]; }
            catch (Exception e) { rows[i] = [new(c.Gem?.Name ?? "own", c.Gem?.Effect.Id ?? "", c.Weapon.Split('/')[^1], c.Cells, c.Speed, 0, 0, null, [], "", e.GetType().Name + " " + e.Message)]; }
        });
        return [.. rows.SelectMany(r => r)];
    }

    [Theory]
    [InParts(9)]
    [Trait("Speed", "Slow")]
    public void No_melee_skill_takes_life_before_the_contact_of_its_clip(int part, int parts)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        string? file = Environment.GetEnvironmentVariable("Game_POE2_BLOW_TIMES") is { Length: > 0 } named ? named : null;
        if (file is not null && part > 0) return;        // the first part writes the whole
        var rows = Table(part, parts, whole: file is not null);
        if (file is not null)
        {
            var text = new StringBuilder("skill\teffect\tweapon\tcells\tspeed\tuse\taction_ms\thit_ms\tcontacts_ms\tgap\tnote\n");
            foreach (var r in rows)
                text.Append(CultureInfo.InvariantCulture, $"{r.Skill}\t{r.Effect}\t{r.Weapon}\t{r.Cells}\t{r.Speed}\t{r.Use}\t{r.Seconds * 1000:0}\t{r.Hit * 1000:0}\t{string.Join(' ', r.Contacts.Select(c => (c * 1000).ToString("0", CultureInfo.InvariantCulture)))}\t{r.Gap}\t{r.Note}\n");
            File.WriteAllText(file, text.ToString());
        }
        double measured = rows.Count(r => r.Hit is not null && r.Contacts.Length > 0);
        if ((file is not null ? [measured] : InPartsAttribute.Together(nameof(No_melee_skill_takes_life_before_the_contact_of_its_clip), part, parts, measured)) is { } all)
            Assert.True(all[0] > 300, "too few blows were measured");
        // Rending Dash cuts whom it passes, from its clip's dash_start on, before the contact (0x141c8b270). Stampede hits with its footsteps, the
        // first within its start clip (0x141e80f50; WarriorStampedePoe2Tests), before the slam's contact. Flicker Strike's action holds all its strikes,
        // each a clip of its own: its first blow is measured in SkillsMonkStrikesPoe2Tests.
        var early = rows.Where(r => r.Effect is not ("RendingDashPlayer" or "StampedePlayer" or "FlickerStrikePlayer") && r.Hit is { } hit && r.Contacts.Length > 0 && r.Contacts[0] - hit > Early)
            .Select(r => $"{r.Skill} with {r.Weapon} at {r.Cells} cells, +{r.Speed} %, use {r.Use}: {r.Hit * 1000:0} ms, contact {r.Contacts[0] * 1000:0} ms").ToList();
        Assert.True(early.Count == 0, $"{early.Count} blows before the contact: {string.Join("; ", early)}");
    }

    /// <summary>Every melee weapon's own strike and the fists at an enemy 30 cells away: clicked once, with the button held, and out of a walk with its
    /// key held. He walks into reach, strikes from there, and held goes on striking.</summary>
    [Theory]
    [InlineData("clicked")]
    [InlineData("held")]
    [InlineData("walking")]
    public void Every_weapons_own_strike_from_afar_walks_up_and_hits(string how)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var weapons = Player().Where(g => g.Is("Attack") && g.Is("Melee")).SelectMany(g => g.Weapons ?? []).Distinct().Select(BaseOf).OfType<string>()
            .Where(w => !w.Contains("/Shields/")).Prepend("").ToList();
        Assert.True(weapons.Count >= 9, string.Join(' ', weapons));
        var wrong = new List<string>();
        var without = new List<string>();
        static string CharacterClassPoe2(InstanceSessionPoe2 s) => (string)Get(Get(s, "ClassRow")!, "ObjectType")!;
        foreach (string weapon in weapons)
        {
            var (s, skill, _) = World(null, weapon, how == "walking" ? 37 : 30, 0);     // she walks 7 of the 37 cells before the use
            if (weapon.Contains("Talisman")) skill = Poe2StartingSkills.PunchId;     // it has no strike of its own
            double t = 0.01;
            for (; t < 0.5; t += Frame) s.Tick(t);
            if (how == "walking")
            {
                var w = new GameServer.Core.Protocol.Login.LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
                foreach (int part in (int[])[180, 0, 0, 0]) InstanceProtocol.CompactInt(w, part);
                s.Handle(w.U8(0).ToArray(), t);
                for (double until = t + 0.2; t < until; t += Frame) s.Tick(t);
            }
            var at = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), at.X, at.Y), t);
            double release = how == "held" ? double.PositiveInfinity : t + 0.07, until2 = t + 5, begun = t;
            var hits = new List<(double At, double Far)>();
            int life = s.MonsterLife(0);
            for (; t < until2; t += 0.01)
            {
                if (t >= release) { s.Handle(Release, t); release = double.PositiveInfinity; }
                s.Tick(t);
                if (s.MonsterLife(0) >= life) continue;
                life = s.MonsterLife(0);
                var (me, foe) = (s.PlayerCellAt(t), s.MonsterCell(0, t));
                hits.Add((t - begun, Math.Sqrt(Math.Pow(me.X - foe.X, 2) + Math.Pow(me.Y - foe.Y, 2))));
            }
            // The real client's, 30 cells away: from 26.3 cells with a dagger, 18.4 a spear and a quarterstaff, and 15.0 to 19.3 a mace and a sword,
            // whose clip out of a walk glides on (player-clips.json written before that has none).
            bool glides = weapon.Contains("Mace") || weapon.Contains("Sword");
            if (glides && !s.PlayerClips.Has(CharacterClassPoe2(s), (string)Private("PlayerEffectId").Invoke(s, [skill])! + Poe2PlayerClips.MovingSuffix, ((Poe2Items.ItemType?)Get(s, "MainHand"))?.Stance, null))
            { without.Add(weapon); glides = false; if (hits.Count > 0) continue; }
            double farthest = glides ? 20.5 : weapon.Contains("EtherealBlade") ? 27.5 : 19.5;
            if (hits.Count < (how == "held" ? 3 : 1) || hits[0].At > 2.5 || hits.Any(h => h.Far > farthest))
                wrong.Add($"{weapon.Split('/')[^1]} ({string.Join(' ', hits.Select(h => $"{h.At:0.00} s from {h.Far:0.0}"))})");
        }
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        if (Environment.GetEnvironmentVariable("Game_POE2_STEP_CLIPS_NEEDED") == "1") Assert.Empty(without);
    }

    /// <summary>A clip with two parts (Lunar Assault's a and b, a mace's two swings) hits at the contact of the part the client plays: the first,
    /// right after it the second, after a pause the first again.</summary>
    [Theory]
    [InlineData("LunarAssaultPlayer")]
    [InlineData("EarthrendPlayer")]
    [InlineData("")]
    public void An_attack_hits_at_the_contact_of_the_part_of_its_clip(string effect)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var gem = effect.Length > 0 ? Player().Single(g => g.Effect.Id == effect) : null;
        string weapon = gem is null ? BaseOf(5)! : (gem.Weapons ?? []).Select(BaseOf).OfType<string>().Last();
        var (s, skill, _) = World(gem, weapon, 4, 0);
        double t = 0.01;
        for (; t < 0.5; t += Frame) s.Tick(t);
        var hits = new List<double>();
        double length = 0;
        foreach (double pause in new[] { 0.01, 0.01, 3 })
        {
            int life = s.MonsterLife(0);
            double begun = t;
            Ready(s, gem, skill, t);
            var at = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), at.X, at.Y), t);
            for (; s.MonsterLife(0) == life && t < begun + 3; t += Step / 2) s.Tick(t);
            var action = s.LastPlayerAction!.Value;
            hits.Add(t - Step / 2 - action.Start);
            length = action.Seconds;
            s.Handle(Release, t);
            for (; t < action.Start + action.Seconds + pause; t += Step) s.Tick(t);
            if (hits.Count == 2) for (double until = t + 3; t < until; t += Frame) s.Tick(t);
        }
        string id = effect.Length > 0 ? effect : (string)Private("PlayerEffectId").Invoke(s, [skill])!, type = (string)Get(Get(s, "ClassRow")!, "ObjectType")!;
        double Part(int part) => s.PlayerClips.Contact(type, id, ((Poe2Items.ItemType?)Get(s, "MainHand"))?.Stance, null, length, null, part).Timing!.Contacts[0];
        Assert.NotEqual(Part(0), Part(1), 3);
        Assert.Equal([0, 1, 0], hits.Select(h => Math.Abs(h - Part(0)) < 0.003 ? 0 : Math.Abs(h - Part(1)) < 0.003 ? 1 : -1));
    }

    /// <summary>Blade Plunge's first clip has no contact but the event "plunge", 619 of 750 ms in: the sword hits there, not when the first attack time is over.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public void Blade_Plunge_hits_when_the_sword_goes_into_the_ground(int speed)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var gem = Player().Single(g => g.Effect.Id == BladePlungePoe2.Effect);
        var row = Play(gem, gem.Weapons!.Select(BaseOf).OfType<string>().First(), 4, speed).First();
        Assert.InRange(row.Hit!.Value, row.Seconds * BladePlungePoe2.PlungeShare - 0.003, row.Seconds * BladePlungePoe2.PlungeShare + 0.006);
    }

    /// <summary>Rolling Slam's quick clip has three contacts for its two slams: the second falls at the last of them, as in its slower clips.
    /// Bloodied Blade "performs two slashing Strikes", one at each contact.</summary>
    [Theory]
    [InlineData("RollingSlamPlayer", 5, 0, 2)]
    [InlineData("RollingSlamPlayer", 5, 60, 3)]
    [InlineData("ChannelledBloodiedBladePlayer", 3, 0, 2)]
    [InlineData("ChannelledBloodiedBladePlayer", 3, 60, 2)]
    public void Both_blows_of_two_fall_at_their_contacts(string effect, int wield, int speed, int count)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var gem = Player().Single(g => g.Effect.Id == effect);
        var (s, skill, _) = World(gem, BaseOf(wield)!, 10, speed);
        double t = 0.01;
        for (; t < 0.5; t += Frame) s.Tick(t);
        Ready(s, gem, skill, t);
        var at = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), at.X, at.Y), t);
        var hits = new List<double>();
        int life = s.MonsterLife(0);
        var (_, start, seconds) = s.LastPlayerAction!.Value;
        bool held = true;
        for (double release = t + 0.05, until = t + 3; t < until; t += Step)
        {
            if (held && t >= release) { s.Handle(Release, t); held = false; }
            s.Tick(t);
            if (s.MonsterLife(0) < life) hits.Add(t);
            life = s.MonsterLife(0);
        }
        var contacts = s.PlayerClips.Contact((string)Get(Get(s, "ClassRow")!, "ObjectType")!, effect, ((Poe2Items.ItemType?)Get(s, "MainHand"))?.Stance, null, seconds, null, 0).Timing!.Contacts;
        Assert.Equal(count, contacts.Length);
        Assert.Equal(2, hits.Count(h => contacts.Any(c => Math.Abs(h - start - c) < 0.006)));
        Assert.Contains(hits, h => Math.Abs(h - start - contacts[0]) < 0.006);
        Assert.Contains(hits, h => Math.Abs(h - start - contacts[^1]) < 0.006);
    }
}
