using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The skills that lay hazards of their own and the hazard supports with them (InstanceSessionPoe2.HazardFields.cs).</summary>
public class HazardFieldsPoe2Tests : SkillSurveyKitPoe2
{
    // One use of the first skill at a cell this far before the player.
    static void UseAhead(InstanceSessionPoe2 s, double at, int ahead = 13)
    {
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), ahead, 0), at);
        s.Handle(Release, at + 0.02);
    }

    // When the monster loses life after one use at 0.5 s, and how much each time.
    static List<(double At, int Lost)> Wounds(InstanceSessionPoe2 s, double until, int ahead = 13)
    {
        UseAhead(s, 0.5, ahead);
        var all = new List<(double, int)>();
        for (double t = 0.53; t < until; t += Frame)
        {
            int before = s.MonsterLife(0);
            s.Tick(t);
            if (s.MonsterLife(0) < before) all.Add((t, before - s.MonsterLife(0)));
        }
        return all;
    }

    // Monsters all over the ground before the player.
    static Poe2Monster[] Crowd => [.. Enumerable.Range(0, 48).Select(k => Still(206 + k % 8 * 6, 185 + k / 8 * 6, Many))];

    [Theory]
    [InlineData(false, 40, 120)]
    [InlineData(false, 99, 120)]
    [InlineData(true, 69, 160)]
    public void Spears_stand_in_six_rings_before_the_player(bool bone, int radius, int degrees)
    {
        int each = (int)Math.Ceiling(radius * 10 / 20 / 7.0);
        Poe2TinyMt Roll() => new(77, 0, 1, 0, 0, 77, 0, 0);
        var places = InstanceSessionPoe2.SpearPlaces(Roll(), (200, 200), (30, 0), radius, 20, bone, _ => true);
        Assert.Equal(each * InstanceSessionPoe2.SpearRings, places.Count);
        Assert.Equal(places, InstanceSessionPoe2.SpearPlaces(Roll(), (200, 200), (30, 0), radius, 20, bone, _ => true));
        double step = radius / 6.0;
        foreach (var (at, ring) in places)
        {
            double dx = at.X - 205, dy = at.Y - 200, away = Math.Sqrt(dx * dx + dy * dy);
            Assert.InRange(away, ring * step - 1, (ring + 1) * step + 1);
            if (away > 8) Assert.InRange(Math.Abs(Math.Atan2(dy, dx)) * 180 / Math.PI, 0, degrees / 2.0 + 60 / away);
        }
        Assert.Empty(InstanceSessionPoe2.SpearPlaces(Roll(), (200, 200), (30, 0), radius, 20, bone, _ => false));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    public void Mushrooms_grow_round_the_aim(int count)
    {
        var turns = new HashSet<(int, int)>();
        for (ushort k = 1; k < 40; k++)
        {
            List<(int X, int Y)> Of(Func<(int X, int Y), bool> open) => InstanceSessionPoe2.MushroomPlaces(new(k, 0, 1, 0, 0, k, 0, 0), k, (300, 300), count, open, _ => true);
            var places = Of(_ => true);
            Assert.Equal(count, places.Count);
            Assert.Equal(count, places.Distinct().Count());
            Assert.All(places, p => Assert.InRange(Math.Sqrt(Math.Pow(p.X - 300, 2) + Math.Pow(p.Y - 300, 2)), 0, InstanceSessionPoe2.MushroomReachCells + 1));
            Assert.All(Of(c => c.X >= 300), p => Assert.True(p.X >= 300));
            turns.Add(places[0]);
        }
        Assert.True(turns.Count > 5);
    }

    [Theory]
    [InlineData("Spearfield", 1)]
    [InlineData("Spearfield", 20)]
    [InlineData("Bonespear Field", 1)]
    [InlineData("Bonespear Field", 20)]
    [InlineData(Fungal, 1)]
    [InlineData(Fungal, 20)]
    [InlineData(Grasp, 1)]
    [InlineData(Grasp, 20)]
    public void Hazards_lie_for_their_duration_and_go_off_under_enemies(string skill, int level)
    {
        if (!HitSupports) return;
        // Nobody near: they stay until their duration is over.
        var alone = Equipped($"{skill}:{level}", null, [], Still(330, 330, Many));
        UseAhead(alone, 0.5);
        To(alone, 0.53, 4);
        int laid = alone.Hazards.Count;
        Assert.True(laid > 0);
        if (skill == Grasp) Assert.Equal(1, laid);
        double lasts = skill is Grasp or Fungal ? 8 : 10;
        To(alone, 4, lasts);
        Assert.Equal(laid, alone.Hazards.Count);
        To(alone, lasts, lasts + 4);
        Assert.Empty(alone.Hazards);
        Assert.Equal(Many, alone.MonsterLife(0));

        // Among enemies they go off, and what they are to do they do.
        var s = Equipped($"{skill}:{level}", null, [], Crowd);
        var log = new List<string>();
        s.MonsterTrace = log.Add;
        UseAhead(s, 0.5);
        To(s, 0.53, 4);
        Assert.True(s.Hazards.Count < laid);
        // The lab's log names each that went off: armed after it was laid, set off after it was armed, by a monster that is near enough.
        var told = log.Where(l => l.StartsWith("lab-hazard ", StringComparison.Ordinal)).Select(l => l.Split(' ')).ToList();
        Assert.Equal(laid - s.Hazards.Count, told.Count);
        double Told(string[] l, int k) => double.Parse(l[k], System.Globalization.CultureInfo.InvariantCulture);
        Assert.All(told, l =>
        {
            Assert.Equal(("set", "bursts", "laid", "armed", "again", "under", "within", "of", "use"), (l[2], l[4], l[6], l[8], l[10], l[12], l[14], l[16], l[18]));
            Assert.True(Told(l, 3) == Told(l, 5) && Told(l, 7) >= 0.5 && Told(l, 7) < Told(l, 9) && Told(l, 9) <= Told(l, 3), string.Join(' ', l));
            Assert.True(l[13] != "0" && Told(l, 15) > 0, string.Join(' ', l));
        });
        var hurt = Enumerable.Range(0, Crowd.Length).Where(i => s.MonsterLife(i) < Many).ToList();
        Assert.NotEmpty(hurt);
        string? slowed = skill switch { Grasp => null, Fungal => "_hinderedUntil", _ => "_maimedUntil" };
        if (slowed is not null) Assert.Contains(hurt, ((Dictionary<int, double>)Hidden(s, slowed)!).ContainsKey);
        if (slowed == "_maimedUntil")
        {
            var slows = ((Dictionary<int, double>)Hidden(s, "_maimSlow")!).Values;
            Assert.All(slows, v => Assert.Equal(InstanceSessionPoe2.MaimMovePercent + (skill == "Spearfield" ? 10 : 0), v, 0.01));
        }
    }

    // The client counts, keeps and times its spears by the record alone, and a spear, a clone of the action with the second set, must not lay its own.
    [Theory]
    [InlineData("Spearfield", 1, null)]
    [InlineData("Spearfield", 20, null)]
    [InlineData("Spearfield", 20, "Magnified Area I")]
    [InlineData("Bonespear Field", 1, null)]
    [InlineData("Bonespear Field", 20, null)]
    [InlineData("Bonespear Field", 20, "Magnified Area I")]
    public void The_record_tells_the_client_of_the_spears(string skill, int level, string? support)
    {
        if (!HitSupports || !Protocol.Poe2Build.Is100) return;
        Poe2Gems.Gem Of(string name) => PresetWorldPoe2.Gems.Gems.First(g => g.Name == name);
        var record = InstanceGemsPoe2.Skill(Of(skill), level, 0, null, support is null ? null : [(Of(support), 1)])!;
        int Read(int set, uint key100)
        {
            uint key = Protocol.Poe2Build.Stat(key100);
            if (set > 0) foreach (var x in record.FurtherSetStats![set - 1]) if (x.Key == key) return x.Value;
            return record.RecordStats!.FirstOrDefault(x => x.Key == key).Value;
        }
        bool bone = skill != "Spearfield";
        int count = Read(0, 0x44ea);
        Assert.Equal(Read(0, 0x42b6) * 10 / (bone ? 19 : 20), count);
        Assert.Equal(0, Read(1, 0x44ea));
        Assert.Equal(bone ? 60 : 70, Read(0, bone ? 0x3389u : 0x3388u));
        for (int set = 0; set < 2; set++) Assert.Equal((10000, 6), (Read(set, 0x160), Read(set, 0x42b8)));
        double wider = support is null ? 1 : SupportsPoe2.Modifiers(Of(skill), [(Of(support), 1)]).RadiusMultiplier;
        Assert.Equal((SkillModifiers.Radius(6, wider), support is not null), (Read(0, 0x42b9), Read(0, 0x42b6) > Read(0, 0x42b5)));
        // As many as the server lays on open ground.
        var s = Equipped($"{skill}:{level}", support, [], Still(330, 330, Many));
        UseAhead(s, 0.5);
        To(s, 0.53, 4);
        Assert.Equal((int)Math.Ceiling(count / 7f) * InstanceSessionPoe2.SpearRings, s.Hazards.Count);
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void Chayulas_Grasp_keeps_the_newest_hands(int level, int most)
    {
        if (!HitSupports) return;
        var s = Equipped($"{Grasp}:{level}", null, [], Still(330, 330, Many));
        for (int k = 0; k < 7; k++)
        {
            UseAhead(s, 0.5 + k * 1.2, 10 + k);
            To(s, 0.53 + k * 1.2, 0.5 + (k + 1) * 1.2);
        }
        Assert.Equal(Enumerable.Range(7 - most, most).Select(k => 210 + k), s.Hazards.Select(h => h.X));
    }

    // "Gains 30% of Damage as Extra Chaos Damage per Curse affecting targets".
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Chayulas_Grasp_gains_chaos_for_a_curse(int level)
    {
        if (!HitSupports) return;
        int Lost(bool cursed)
        {
            var s = Equipped($"{Grasp}:{level}", null, ["Enfeeble"], Still(213, 200, Many));
            if (cursed)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 213, 200), 0.5);
                s.Handle(Release, 0.52);
            }
            To(s, 0.53, 4);
            Assert.Equal(Many, s.MonsterLife(0));
            UseAhead(s, 4);
            To(s, 4.03, 6);
            return Many - s.MonsterLife(0);
        }
        int plain = Lost(false);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.3, Lost(true), plain * 0.01 + 2);
    }

    // Three seconds later than without it; by then the first half second, in which it deals 80 % less, is over.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Controlled_Hazard_holds_the_hand_back(int level)
    {
        if (!HitSupports) return;
        List<(double At, int Lost)> Of(string? support) => Wounds(Equipped($"{Grasp}:{level}", support, [], Still(213, 200, Many)), 8);
        var plain = Assert.Single(Of(null));
        var held = Assert.Single(Of("Controlled Hazard"));
        Assert.Equal(plain.At + 3, held.At, 0.05);
        Assert.Equal(plain.Lost * 5.0, held.Lost, plain.Lost * 0.05 + 5);
    }

    // An enemy on it sets it off when it is armed; else it goes off at the end of its duration, over its whole area.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Delayed_Reaction_sets_the_hand_off_at_its_end(int level)
    {
        if (!HitSupports) return;
        List<(double At, int Lost)> Of(string? support, int monster) => Wounds(Equipped($"{Grasp}:{level}", support, [], Still(monster, 200, Many)), 12);
        var plain = Assert.Single(Of(null, 213));
        var now = Assert.Single(Of("Delayed Reaction", 213));
        Assert.Equal(plain.At, now.At, 0.05);
        if (level > 1) Assert.Equal(plain.Lost * 1.15, now.Lost, plain.Lost * 0.01 + 1);      // at the first level it is too little to tell
        Assert.Empty(Of(null, 233));          // in the area of its burst, not near enough to set it off
        var late = Assert.Single(Of("Delayed Reaction", 233));
        Assert.Equal(now.At + 8, late.At, 0.05);
        var full = Assert.Single(Of("Controlled Hazard", 213));      // past the weak half second, without the support's own
        Assert.Equal(full.Lost * 1.15, late.Lost, full.Lost * 0.01 + 1);
    }

    // The attacks' hazards have it too, though the set of the use itself is none.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Delayed_Reaction_makes_a_spear_deal_more(int level)
    {
        if (!HitSupports) return;
        int First(string? support)
        {
            var s = Equipped($"Spearfield:{level}", support, [], Crowd);
            UseAhead(s, 0.5);
            for (double t = 0.53; t < 4; t += Frame)
            {
                s.Tick(t);
                var hurt = Enumerable.Range(0, Crowd.Length).Select(i => Many - s.MonsterLife(i)).Where(l => l > 0).ToList();
                if (hurt.Count > 0) return hurt.Min();
            }
            throw new InvalidOperationException("no spear went off");
        }
        int plain = First(null);
        Assert.Equal(plain * 1.15, First("Delayed Reaction"), plain * 0.01 + 1);
    }

    // Over many uses a hand goes off a second time as often as the chance says, once more armed for as long as at first.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Rearm I", 0.25)]
    [InlineData("Rearm II", 0.35)]
    public void Rearm_lets_a_hand_go_off_again(string support, double chance)
    {
        if (!HitSupports) return;
        const int Uses = 300, Whole = int.MaxValue / 2;
        double PerUse(string? with)
        {
            var s = Equipped(Grasp, with, [], Still(213, 200, Whole));
            int bursts = 0;
            for (int k = 0; k < Uses; k++)
            {
                double at = 0.5 + k * 1.5, last = 0;
                UseAhead(s, at);
                for (double t = at + 0.03; t < at + 1.5; t += Frame)
                {
                    int before = s.MonsterLife(0);
                    s.Tick(t);
                    if (s.MonsterLife(0) >= before) continue;
                    if (last > 0) Assert.InRange(t - last, 0.15 - 0.001, 0.15 + 2 * Frame);
                    last = t;
                    bursts++;
                }
                Life(s, 0, Whole);
            }
            return bursts / (double)Uses;
        }
        Assert.Equal(1, PerUse(null));
        Assert.InRange(PerUse(support), 1 + chance - 0.08, 1 + chance + 0.08);
    }

    // Conductive Runes with this support before one enemy: a rune lies before it, the others far behind it.
    static InstanceSessionPoe2 RunesBefore(string? support, int level, int life = Many)
    {
        var s = Equipped($"Conductive Runes:{level}", support, [], Still(225, 200, life));
        WornStats.Set(s, "_random", new Middle());
        WornStats.Set(s, "_playerWard", 1000);
        return s;
    }

    // Conductive Runes are hazards as the others: held back for three seconds, and 15 % more damage.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_hazard_supports_act_on_Conductive_Runes(int level)
    {
        if (!HitSupports) return;
        List<(double At, int Lost)> Of(string? support) => Wounds(RunesBefore(support, level), 8, 30);
        var plain = Assert.Single(Of(null));
        var held = Assert.Single(Of("Controlled Hazard"));
        Assert.Equal(plain.At + 3, held.At, 0.05);
        Assert.Equal(plain.Lost, held.Lost);
        var delayed = Assert.Single(Of("Delayed Reaction"));
        Assert.Equal(plain.At, delayed.At, 0.05);          // an enemy on it as it is armed
        Assert.Equal(plain.Lost * 1.15, delayed.Lost, plain.Lost * 0.01 + 1);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Rearm I", 0.25)]
    [InlineData("Rearm II", 0.35)]
    public void Rearm_lets_a_rune_burst_again(string support, double chance)
    {
        if (!HitSupports) return;
        const int Uses = 200, Whole = int.MaxValue / 2;
        double PerUse(string? with)
        {
            var s = RunesBefore(with, 20, Whole);
            int bursts = 0;
            for (int k = 0; k < Uses; k++)
            {
                double at = 0.5 + k * 3;
                WornStats.Set(s, "_playerWard", 1000);
                UseAhead(s, at, 30);
                for (double t = at + 0.03; t < at + 3; t += Frame)
                {
                    int before = s.MonsterLife(0);
                    s.Tick(t);
                    if (s.MonsterLife(0) < before) bursts++;
                }
                Life(s, 0, Whole);
            }
            return bursts / (double)Uses;
        }
        Assert.Equal(1, PerUse(null));
        Assert.InRange(PerUse(support), 1 + chance - 0.1, 1 + chance + 0.1);
    }
}
