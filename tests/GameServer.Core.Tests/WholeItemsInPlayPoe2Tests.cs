using System.Collections.Concurrent;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Login;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The rares of <see cref="WholeItemsPoe2"/> in play: the character's own numbers against the formulas written out here, hits
/// dealt and taken, and the way of an item through the hands: put on, taken off, exchanged, in the other weapon set, saved, with
/// requirements that are not met.</summary>
[Collection(SharedState.Name)]
public partial class WholeItemsInPlayPoe2Tests(ITestOutputHelper output) : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;
    // The sheet's and the calculators' rounding in the client: half a point added in single precision (a product with a float factor is
    // exact in double, so the cast rounds it once, as mulss does).
    static int Nearest(double v) => (float)v is var f && f < 0 ? (int)(f - 0.5f) : (int)((float)v + 0.5f);
    static readonly string[] Pools = [Poe2ModTable.Regular, Poe2ModTable.Essence, Poe2ModTable.Desecrated, Poe2ModTable.CorruptedPool];

    void Report(ConcurrentBag<string> faults, int n)
    {
        output.WriteLine($"{n} measured");
        Assert.True(n > 0 && faults.IsEmpty, $"{faults.Count} of {n}:\n{string.Join("\n", faults.Order(StringComparer.Ordinal).Take(40))}");
    }

    // Of every base some of its covering rares, with what else the hands need.
    static IEnumerable<(Poe2Items.ItemType Type, SavedItem Item, SavedItem[] Beside)> Rares(Func<Poe2Items.ItemType, bool> of, int each) =>
        WholeItemsPoe2.Bases(t => ItemWorldPoe2.RowOf(t) != 0xff && of(t)).SelectMany(type =>
        {
            var random = new Random(type.Row * 7);
            SavedItem[] beside = type.ClassName == "Quiver" ? [Place(ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Bow")), Poe2Equipment.Weapon1Row)] : [];
            return WholeItemsPoe2.Rares(type).Items.Take(each)
                .Select(i => (type, WholeItemsPoe2.Saved(i, type, i.Components.Contains("Quality") ? random.Next(21) : 0), beside));
        });

    static SavedItem Place(SavedItem item, byte row) => item with { InventoryId = ItemWorldPoe2.Inventory(row), X = 0, Y = 0 };

    // Armour, evasion and the stun threshold have fractions in the server's fights: they may be half a point apart, no more.
    static double Slack(string name) => name is "armour" or "evasion" or "stun threshold" ? 0.501 : 1e-6;

    static IEnumerable<(string Name, double Value)> Character(InstanceSessionPoe2 s)
    {
        var sheet = s.Sheet;
        yield return ("life", sheet.MaximumLife); yield return ("mana", sheet.MaximumMana); yield return ("energy shield", sheet.MaximumEnergyShield);
        yield return ("strength", sheet.Strength); yield return ("dexterity", sheet.Dexterity); yield return ("intelligence", sheet.Intelligence);
        yield return ("spirit", sheet.Spirit); yield return ("movement", sheet.MovementPermyriad / 100);
        yield return ("armour", s.PlayerArmour(1)); yield return ("evasion", s.PlayerEvasion(1)); yield return ("block", s.PlayerBlockChance(1));
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos })
            yield return ($"{type} resistance".ToLowerInvariant(), s.PlayerResistance(type, 1));
        yield return ("stun threshold", s.PlayerStunThreshold(1));
        yield return ("critical chance", Math.Round(s.PlayerAttackCriticalChance(Poe2StartingSkills.WeaponAttackId, 1), 2));
    }

    // The character with the item, from the one without it and the item's own sums.
    static Dictionary<string, double> Expected(Dictionary<string, double> bare, IReadOnlyList<(Poe2Items.ItemType Type, SavedItem Item)> worn)
    {
        var sums = WholeItemsPoe2.Sum(worn.SelectMany(w => WholeItemsPoe2.Lines(w.Item, w.Type)));
        var pieces = worn.Select(w => (w.Type, Made: WholeItemsPoe2.Made(w.Item, w.Type, WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(w.Item, w.Type))))).ToList();
        var body = pieces.FirstOrDefault(p => p.Type.ClassName == "Body Armour").Made ?? new(0, 0, 0, 0, 0, 0, null);
        var piece = new WholeItemsPoe2.Piece(pieces.Sum(p => p.Made.Armour), pieces.Sum(p => p.Made.Evasion), pieces.Sum(p => p.Made.Shield), pieces.Sum(p => p.Made.Ward),
            pieces.Sum(p => p.Made.Block), pieces.Sum(p => p.Made.Spirit), pieces.Select(p => p.Made.Weapon).FirstOrDefault(w => w is not null));
        int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
        // The three with fractions, in full; the others as the client rounds them.
        double Exact(params string[] ids) => (100 + Of(ids)) / 100.0;
        float Percent(params string[] ids) => (100 + Of(ids)) / 100f;
        const string Defences = "global_armour_evasion_energy_shield_+%";
        int all = Of("additional_all_attributes", "base_all_attributes");
        var e = new Dictionary<string, double>(bare)
        {
            ["strength"] = Nearest((bare["strength"] + all + Of("additional_strength", "additional_strength_and_dexterity", "additional_strength_and_intelligence")) * Percent("strength_+%")),
            ["dexterity"] = Nearest((bare["dexterity"] + all + Of("additional_dexterity", "additional_strength_and_dexterity", "additional_dexterity_and_intelligence")) * Percent("dexterity_+%")),
            ["intelligence"] = Nearest((bare["intelligence"] + all + Of("additional_intelligence", "additional_strength_and_intelligence", "additional_dexterity_and_intelligence")) * Percent("intelligence_+%")),
            ["movement"] = Nearest((100 + Of("base_movement_velocity_+%")) * ((100 + Nearest((Of("ignore_armour_movement_penalties") != 0 ? 0 : worn.Sum(w => w.Type.Armour?.MovementPercent ?? 0)) / 100.0)) / 100f) - 100f),
        };
        e["life"] = Nearest((bare["life"] + 2 * (e["strength"] - bare["strength"]) + Of("base_maximum_life")) * Percent("maximum_life_+%"));
        e["mana"] = Nearest((bare["mana"] + 2 * (e["intelligence"] - bare["intelligence"]) + Of("base_maximum_mana")) * Percent("maximum_mana_+%"));
        e["energy shield"] = Nearest((piece.Shield + Of("base_maximum_energy_shield")) * Percent("maximum_energy_shield_+%", Defences) + body.Shield * Of("maximum_energy_shield_from_body_armour_+%") / 100.0);
        // The share of the mana without its part of a point: the server's, not seen in the client's code.
        e["armour"] = (piece.Armour + Of("base_physical_damage_reduction_rating") + (int)e["mana"] * Of("mana_%_to_gain_as_armour") / 100) * Exact("physical_damage_reduction_rating_+%", Defences) + body.Armour * Of("body_armour_+%") / 100.0;
        e["evasion"] = (bare["evasion"] + piece.Evasion + Of("base_evasion_rating")) * Exact("evasion_rating_+%", Defences) + body.Evasion * Of("body_armour_evasion_rating_+%") / 100.0;
        e["spirit"] = Nearest((bare["spirit"] + piece.Spirit + Of("base_spirit_from_equipment")) * Percent("spirit_+%"));
        e["block"] = Math.Min(75 + Of("additional_maximum_block_%"), bare["block"] + piece.Block + Of("additional_block_%"));
        foreach (string element in new[] { "fire", "cold", "lightning", "chaos" })
        {
            bool chaos = element == "chaos";
            int own = Of($"base_{element}_damage_resistance_%") + (chaos ? Of("fire_and_chaos_damage_resistance_%", "cold_and_chaos_damage_resistance_%", "lightning_and_chaos_damage_resistance_%")
                : Of("base_resist_all_elements_%", $"{element}_and_chaos_damage_resistance_%"));
            int most = 75 + Of($"base_maximum_{element}_damage_resistance_%", "additional_maximum_all_resistances_%") + (chaos ? 0 : Of("additional_maximum_all_elemental_resistances_%"));
            e[element + " resistance"] = Math.Min(Math.Min(90, most), bare[element + " resistance"] + own);
        }
        // Of the maximum life, whole (KeywordPopups StunThreshold).
        e["stun threshold"] = (bare["stun threshold"] - bare["life"] + e["life"] + Of("stun_threshold_+", "stun_and_ailment_threshold_+")) * Exact("stun_threshold_+%");
        if (piece.Weapon is { } w) e["critical chance"] = Math.Round(w.Critical / 100.0 * Percent("critical_strike_chance_+%", "attack_critical_strike_chance_+%"), 2);
        else e["critical chance"] = Math.Round(bare["critical chance"] * Percent("critical_strike_chance_+%", "attack_critical_strike_chance_+%"), 2);
        return e;
    }

    [Theory]
    [InParts(8)]
    [Trait("Speed", "Slow")]
    public void The_character_has_what_its_rare_gives(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var shown = new ConcurrentDictionary<string, string>();
        int n = 0;
        var without = Character(ItemWorldPoe2.World([])).ToDictionary(x => x.Name, x => x.Value);
        Parallel.ForEach(InPartsAttribute.Of(Rares(_ => true, 1000), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            Interlocked.Increment(ref n);
            var bare = c.Beside.Length == 0 ? without : Character(ItemWorldPoe2.World(c.Beside)).ToDictionary(x => x.Name, x => x.Value);
            var expected = Expected(bare, [(c.Type, c.Item)]);
            var worn = Character(ItemWorldPoe2.World([.. c.Beside, c.Item])).ToList();
            // One item of each class for the log, with what it changes.
            if (c.Item.Mods!.Count == 6 && c.Item.ItemLevel >= 60 && shown.TryAdd(c.Type.ClassName!, ""))
                shown[c.Type.ClassName!] = $"{c.Type.ClassName}: {WholeItemsPoe2.Text(c.Item, c.Type)}\n    {string.Join(", ", worn.Where(x => x.Value != bare[x.Name]).Select(x => $"{x.Name} {bare[x.Name]} to {x.Value}"))}";
            var wrong = worn.Where(x => Math.Abs(x.Value - expected[x.Name]) > Slack(x.Name)).Select(x => $"{x.Name} {x.Value} instead of {expected[x.Name]}").ToList();
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        foreach (string line in shown.Values.Order(StringComparer.Ordinal)) output.WriteLine(line);
        Report(faults, n);
    }

    // ---- On and off, exchanged, the other weapon set, saved, requirements ----------------------------------------------------------

    // Everything the character is by its items: every stat, the list the client is sent, the numbers of the fights.
    static string State(InstanceSessionPoe2 s) => string.Join("\n", s.PlayerStatBag().Where(x => x.Value != 0).Select(x => $"{x.Key}={x.Value}").Order(StringComparer.Ordinal)
        .Concat(s.Sheet.Stats.Where(x => x.Value != 0).Select(x => $"sent {x.Key}={x.Value}").Order(StringComparer.Ordinal)).Concat(Character(s).Select(x => $"{x.Name}={x.Value}")));

    static string Apart(string expected, string actual) => string.Join(", ", actual.Split('\n').Except(expected.Split('\n')).Take(5)) + " instead of " + string.Join(", ", expected.Split('\n').Except(actual.Split('\n')).Take(5));

    static uint Bagged(InstanceSessionPoe2 s, int x) => s.MainInventory.First(e => e.X == x).Id;
    static byte[] Swap(byte set) => new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(set).ToArray();

    [Fact]
    public void Nothing_of_a_rare_is_left_over_or_doubled()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        var pairs = Rares(_ => true, 4).GroupBy(r => r.Type).SelectMany(g => g.Chunk(2)).Where(c => c.Length == 2).ToList();
        Parallel.ForEach(pairs, new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            Interlocked.Increment(ref n);
            var (type, first, beside) = c[0];
            var second = c[1].Item;
            byte row = ItemWorldPoe2.RowOf(type);
            string bare = State(ItemWorldPoe2.World(beside)), one = State(ItemWorldPoe2.World([.. beside, first])), two = State(ItemWorldPoe2.World([.. beside, second]));
            // What the client holds of every stat that one of the characters has on its sheet: the sheet's, or nothing.
            var keys = new[] { beside, [.. beside, first], [.. beside, second] }.SelectMany(w => ItemWorldPoe2.World(w).Sheet.Stats).Select(x => x.Key).ToHashSet();
            void Same(string step, string expected, InstanceSessionPoe2 s, bool played = true)
            {
                var client = ((PlayerObjectPoe2)WornStats.Get(s, "_player")!).Stats!.ToLookup(x => x.Key, x => x.Value);
                var sheet = s.Sheet.Stats.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => g.Last().Value);
                if (played && keys.Where(k => client[k].LastOrDefault() != sheet.GetValueOrDefault(k)).ToList() is { Count: > 0 } stale)
                    faults.Add($"{type.ClassName} {step}: the client holds {string.Join(", ", stale.Take(4).Select(k => $"{k} {client[k].LastOrDefault()} instead of {sheet.GetValueOrDefault(k)}"))}\n    {WholeItemsPoe2.Text(first, type)}\n    {WholeItemsPoe2.Text(second, type)}");
                if (State(s) is var is_ && is_ != expected) faults.Add($"{type.ClassName} {step}: {Apart(expected, is_)}\n    {WholeItemsPoe2.Text(first, type)}\n    {WholeItemsPoe2.Text(second, type)}");
            }
            var s = ItemWorldPoe2.World([.. beside, first with { InventoryId = ItemWorldPoe2.Main }, second with { InventoryId = ItemWorldPoe2.Main, X = 6 }]);
            Same("in the bag", bare, s);
            s.Handle(ItemWorldPoe2.PickUp(ItemWorldPoe2.Main, Bagged(s, 0)), 1);
            s.Handle(ItemWorldPoe2.Place(ItemWorldPoe2.Inventory(row)), 1);
            Same("put on", one, s);
            Same("saved and loaded", one, ItemWorldPoe2.World([.. s.SavedItems]), played: false);
            if (Poe2Equipment.SetOf(row) is not null)
            {
                s.Handle(Swap(1), 2);
                Same("in the other weapon set", State(ItemWorldPoe2.World([])), s);
                s.Handle(Swap(0), 3);
                Same("back in its weapon set", one, s);
            }
            s.Handle(ItemWorldPoe2.PickUp(ItemWorldPoe2.Main, Bagged(s, 6)), 4);
            s.Handle(ItemWorldPoe2.Place(ItemWorldPoe2.Inventory(row)), 4);
            Same("exchanged", two, s);
            s.Handle(ItemWorldPoe2.Place(ItemWorldPoe2.Main), 4);
            Same("exchanged, the other put away", two, s);
            Same("exchanged, saved and loaded", two, ItemWorldPoe2.World([.. s.SavedItems]), played: false);
            ItemWorldPoe2.TakeOff(s, row, 5);
            Same("taken off", bare, s);
        });
        Report(faults, n);
    }

    // The item is worn, its requirement is not met: nothing of it counts.
    [Fact]
    public void A_rare_whose_requirements_are_not_met_gives_nothing()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        string None(IReadOnlyDictionary<string, int> bag) => string.Join("\n", bag.Where(x => x.Value != 0).Select(x => $"{x.Key}={x.Value}").Order(StringComparer.Ordinal));
        Parallel.ForEach(Rares(t => t.ClassName != "Quiver", 2), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            foreach (bool level in new[] { true, false })
            {
                // Of the level, or (at level 100, with the class's own attributes) of an attribute.
                if (!level && c.Type.Requirements is not { } r) continue;
                if (!level && c.Type.Requirements is { } a && new[] { a.Strength, a.Dexterity, a.Intelligence }.Max() < 60) continue;
                Interlocked.Increment(ref n);
                var item = c.Item with { RequiredLevel = level ? 50 : 1, Mods = [.. c.Item.Mods!.Where(m => level || WholeItemsPoe2.Of(m.Hash).Stats.All(s => !s.Contains("requirement") && !s.Contains("strength") && !s.Contains("dexterity") && !s.Contains("intelligence") && !s.Contains("attributes")))] };
                var with = ItemWorldPoe2.World([item], level: level ? 49 : 100, requirements: true);
                var without = ItemWorldPoe2.World([], level: level ? 49 : 100, requirements: true);
                if (None(with.PlayerStatBag()) != None(without.PlayerStatBag())) faults.Add($"{(level ? "level" : "attribute")}: {Apart(None(without.PlayerStatBag()), None(with.PlayerStatBag()))}\n    {WholeItemsPoe2.Text(item, c.Type)}");
                foreach (var ((name, value), (_, bare)) in Character(with).Zip(Character(without)))
                    if (value != bare) faults.Add($"{(level ? "level" : "attribute")}: {name} {value} instead of {bare}\n    {WholeItemsPoe2.Text(item, c.Type)}");
            }
        });
        Report(faults, n);
    }

    // ---- Ten rares at once ------------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Speed", "Slow")]
    public void Ten_rares_worn_together_give_the_sum_of_all()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        byte[] rows = [Poe2Equipment.Weapon1Row, Poe2Equipment.Offhand1Row, Poe2Equipment.BodyArmourRow, Poe2Equipment.HelmRow, Poe2Equipment.GlovesRow, Poe2Equipment.BootsRow,
            Poe2Equipment.BeltRow, Poe2Equipment.AmuletRow, Poe2Equipment.Ring1Row, Poe2Equipment.Ring2Row];
        var pool = Rares(t => t.ClassName is not ("Quiver" or "Focus") && Poe2Equipment.KindOf(t) != Poe2Equipment.Kind.TwoHandWeapon, 60).Where(r => r.Item.Mods!.Count == 6).ToLookup(r => ItemWorldPoe2.RowOf(r.Type));
        var bare = Character(ItemWorldPoe2.World([])).ToDictionary(x => x.Name, x => x.Value);
        const int Sets = 300;
        Parallel.For(0, Sets, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            var random = new Random(k);
            var worn = rows.Select(row => { var of = pool[row == Poe2Equipment.Ring2Row ? Poe2Equipment.Ring1Row : row].ToList(); var r = of[random.Next(of.Count)]; return (r.Type, Item: Place(r.Item, row)); }).ToList();
            var s = ItemWorldPoe2.World(worn.Select(w => w.Item));
            if (rows.Any(row => s.Worn[row].Count == 0)) { faults.Add($"set {k}: not all worn"); return; }
            var expected = new Dictionary<string, int>(ItemWorldPoe2.World([]).PlayerStatBag());
            foreach (var (type, item) in worn)
                foreach (var (id, value) in WholeItemsPoe2.Lines(item, type))
                    if (!id.StartsWith("local_", StringComparison.Ordinal)) expected[id] = expected.GetValueOrDefault(id) + value;
            var bag = s.PlayerStatBag();
            var wrong = expected.Keys.Union(bag.Keys).Where(id => expected.GetValueOrDefault(id) != bag.GetValueOrDefault(id)).Select(id => $"{id} {bag.GetValueOrDefault(id)} instead of {expected.GetValueOrDefault(id)}").ToList();
            var numbers = Expected(bare, worn);
            wrong.AddRange(Character(s).Where(x => Math.Abs(x.Value - numbers[x.Name]) > (x.Name is "armour" or "energy shield" ? 1 : Math.Max(0.0101, Slack(x.Name)))).Select(x => $"{x.Name} {x.Value} instead of {numbers[x.Name]}"));
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    set {k}: {string.Join(" / ", worn.Select(w => WholeItemsPoe2.Text(w.Item, w.Type)))}");
        });
        Report(faults, Sets);
    }

    // ---- Hits dealt ---------------------------------------------------------------------------------------------------------------------

    // Stats that raise or add damage in a way this formula does not have (conditions, extra damage of a type); their items are left out.
    static bool Left(string id) => id.StartsWith("non_skill_base_", StringComparison.Ordinal) || id is "local_chance_to_deal_double_damage_%" or "damage_with_shades_+%"
        || id.Contains("damage_+%_", StringComparison.Ordinal) && !id.Contains("spell") && !id.Contains("allies") && !id.Contains("minion") && id is not ("damage_+%_with_bow_skills" or "wand_mod_all_spell_damage_+%_final");

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_hit_deals_what_the_rare_says()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0, left = 0;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var bow = ItemWorldPoe2.Plain("Bow");
        var plainSeconds = new ConcurrentDictionary<uint, double>();   // the attack of the weapon without modifiers
        // The Trarthan Cannon's own attack is a grenade launcher's (65 % of the damage, more grenades take longer).
        bool Attacks(Poe2Items.ItemType t) => t.Name != "Trarthan Cannon" && t.ClassName is "One Hand Mace" or "Two Hand Mace" or "One Hand Sword" or "Two Hand Sword" or "Spear" or "Warstaff" or "Bow" or "Crossbow" or "Dagger";
        Parallel.ForEach(Rares(t => Attacks(t) || t.ClassName is "Quiver" or "Ring" or "Gloves" or "Amulet" or "Belt" or "Helmet", 12), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var held = Attacks(c.Type) ? c.Type : c.Type.ClassName == "Quiver" ? bow : mace;
            SavedItem[] worn = held == c.Type || held == bow && c.Beside.Length > 0 ? [.. c.Beside, c.Item] : [Place(ItemWorldPoe2.Item(mace), Poe2Equipment.Weapon1Row), c.Item];
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            if (sums.Keys.Any(Left)) { Interlocked.Increment(ref left); return; }
            int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
            var plain = ItemWorldPoe2.Item(held);
            var hands = held == c.Type ? WholeItemsPoe2.Made(c.Item, c.Type, sums).Weapon! : WholeItemsPoe2.Made(plain, held, new Dictionary<string, int>()).Weapon!;
            int Expect(bool most) => WholeItemsPoe2.Kinds.Select((kind, i) =>
            {
                int own = (most ? hands.Damage[i].Max : hands.Damage[i].Min) + Of($"attack_{(most ? "maximum" : "minimum")}_added_{kind}_damage");
                int more = Of($"{kind}_damage_+%", "damage_+%", "attack_damage_+%") + (kind is "physical" or "chaos" ? 0 : Of("elemental_damage_+%", "elemental_damage_with_attack_skills_+%"))
                    + (held.ClassName == "Bow" ? Of("damage_+%_with_bow_skills") : 0) + (held.ClassName is "Bow" or "Crossbow" ? Of("projectile_damage_+%") : 0);
                return Nearest(own * ((100 + more) / 100f) * PlainAttackPoe2.Share(held, 100));
            }).Sum();
            Interlocked.Increment(ref n);
            var wrong = new List<string>();
            foreach (bool most in new[] { false, true })
            {
                var s = ItemWorldPoe2.World(worn, monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: most ? 0.999999 : 0);
                if (!most) s.BonusPlayerStats["critical_strike_chance_+%"] = -1000;   // the lowest roll would also be a critical hit
                int before = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
                double seconds = s.LastPlayerAction?.Seconds ?? double.NaN;
                s.Handle(Convert.FromHexString("01AC00"), 1.02);
                for (double t = 1.02; t < 5 && s.MonsterLife(0) == before; t += 0.1) s.Tick(t);
                if (before - s.MonsterLife(0) is var dealt && dealt != Expect(most)) wrong.Add($"{(most ? "highest" : "lowest")} hit {dealt} instead of {Expect(most)}");
                if (!most) continue;
                double alone = plainSeconds.GetOrAdd(held.Hash, _ =>
                {
                    var one = ItemWorldPoe2.World([Place(plain, Poe2Equipment.Weapon1Row)], monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
                    one.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, one.MonsterId(0), 205, 200), 1);
                    return one.LastPlayerAction!.Value.Seconds;
                });
                double expected = alone * hands.AttackMs / WholeItemsPoe2.Made(plain, held, new Dictionary<string, int>()).Weapon!.AttackMs / (1 + Of("attack_speed_+%", "skill_speed_+%") / 100.0);
                if (Math.Abs(seconds - expected) > 0.002) wrong.Add($"attack {seconds:f4} s instead of {expected:f4}");
            }
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        output.WriteLine($"{left} left out");
        Report(faults, n);
    }

    // ---- Hits taken, life back ------------------------------------------------------------------------------------------------------------

    // Stats that take from a hit in another way than resistance and armour do.
    static bool Shields(string id) => id.Contains("_taken_", StringComparison.Ordinal) || id.Contains("applies_to", StringComparison.Ordinal) || id is "base_additional_physical_damage_reduction_%" or "base_damage_removed_from_mana_before_life_%"
        || id.Contains("deflect", StringComparison.Ordinal) || id.StartsWith("block_%", StringComparison.Ordinal);

    [Theory]
    [InlineData("Fire")]
    [InlineData("Cold")]
    [InlineData("Lightning")]
    [InlineData("Chaos")]
    [InlineData("Physical")]
    public void A_hit_takes_what_the_rare_leaves_of_it(string type)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        const int Damage = 400;
        var kind = Enum.Parse<Poe2DamageType>(type);
        var foe = new PlayerStatBenchPoe2.Foe(Damage, kind, SwingMs: 1000);
        var faults = new ConcurrentBag<string>();
        int n = 0;
        Parallel.ForEach(Rares(t => t.Block is null && (t.Armour is not null || t.ClassName is "Ring" or "Amulet" or "Belt"), 5), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            if (sums.Keys.Any(Shields)) return;
            Interlocked.Increment(ref n);
            var s = ItemWorldPoe2.World([c.Item], monsters: [PlayerStatBenchPoe2.HittingFoe(foe)]);
            s.HitTypes = PlayerStatBenchPoe2.HitsOf(foe);
            var e = Expected(Bare.Value, [(c.Type, c.Item)]);
            // KeywordPopups Armour: armour / (armour + 10 × damage), 90 % at the most.
            double expected = kind == Poe2DamageType.Physical ? Damage * (1 - Math.Min(0.9, e["armour"] / (e["armour"] + 10.0 * Damage))) : Damage * (100 - e[type.ToLowerInvariant() + " resistance"]) / 100;
            double Pools() => s.PlayerLife + s.PlayerEnergyShield / (kind == Poe2DamageType.Chaos ? 2.0 : 1);     // chaos takes twice as much of the energy shield
            double full = Pools();
            for (double t = 0.1; t < 60 && Pools() >= full; t += 1 / 30.0) s.Tick(t);
            if (Math.Abs(full - Pools() - expected) > 1.01) faults.Add($"{full - Pools()} instead of {expected:f1}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Report(faults, n);
    }

    static readonly Lazy<Dictionary<string, double>> Bare = new(() => Character(ItemWorldPoe2.World([])).ToDictionary(x => x.Name, x => x.Value));

    [Fact]
    [Trait("Speed", "Slow")]
    public void Life_comes_back_as_fast_as_the_rare_says()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        double Back(InstanceSessionPoe2 s)
        {
            s.Tick(0.1);
            WornStats.Set(s, "_playerLife", 100);
            for (double t = 0.2; t < 10.15; t += 0.1) s.Tick(t);
            return s.PlayerLife - 100;
        }
        double own = Back(ItemWorldPoe2.World([]));
        Parallel.ForEach(Rares(t => t.Weapon is null && t.ClassName != "Quiver", 40), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            int perMinute = sums.GetValueOrDefault("base_life_regeneration_rate_per_minute");
            // 1.0.1's Enriched Crimson Amulet gives a share of the maximum life.
            int share = sums.GetValueOrDefault("life_regeneration_rate_per_minute_%");
            if (perMinute == 0 && share == 0) return;
            Interlocked.Increment(ref n);
            double rate = (100 + sums.GetValueOrDefault("life_regeneration_rate_+%")) / 100.0;
            var world = ItemWorldPoe2.World([c.Item]);
            double back = Back(world), expected = own + (perMinute + share / 100.0 * world.Sheet.MaximumLife) / 6.0 * rate;
            if (Math.Abs(back - expected) > Math.Max(2, expected * 0.015)) faults.Add($"{back} life in 10 s instead of {expected:f1} (bare {own})\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Report(faults, n);
    }

    // ---- Jewels, flasks and charms --------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_rare_jewel_gives_all_of_its_modifiers()
    {
        if (Off || PresetWorldPoe2.PassiveTree.Jewels.Slots.Count == 0) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        const int Node = 36578;
        byte cell = (byte)PresetWorldPoe2.PassiveTree.Jewels.Slots.ToList().FindIndex(s => s.Node == Node);
        var faults = new ConcurrentBag<string>();
        int n = 0;
        // The Time-Lost ones' own modifiers name passives in their radius (TreeJewelsPoe2Tests).
        var bare = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Node]).PlayerStatBag();
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => t.Name is "Ruby" or "Emerald" or "Sapphire" or "Diamond" && Poe2Items.IsJewel(t)).DistinctBy(t => t.Hash))
        {
            var random = new Random(type.Row);
            // Beside its own pool, what a liquid emotion puts on a basic jewel.
            List<Poe2ModTable.Mod> wanted = [.. WholeItemsPoe2.Rungs(type, Pools),
                .. ItemWorldPoe2.Mods.Mods.Where(m => m.Source == "liquid" && m.Id.StartsWith("CraftedJewel", StringComparison.Ordinal) && !m.Id.StartsWith("CraftedJewelRadius", StringComparison.Ordinal))];
            var seen = new HashSet<ushort>();
            foreach (var item in WholeItemsPoe2.Covering(type, wanted, random))
            {
                n++;
                int more = item.Mods.Count(m => ItemWorldPoe2.Mods.ByHash(m.Hash)?.Id.StartsWith("CraftedJewelAdditional", StringComparison.Ordinal) == true);
                Assert.InRange(item.Mods.Count(m => m.Section == ModSection.Explicit), 1, 4 + more);
                seen.UnionWith(item.Mods.Select(m => m.Hash));
                var saved = WholeItemsPoe2.Saved(item, type, inventory: InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.TreeJewelRow)) with { X = cell };
                var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Node], items: [saved]);
                if (s.TreeJewels.Count != 1) { faults.Add("not in the tree: " + WholeItemsPoe2.Text(saved, type)); continue; }
                var expected = new Dictionary<string, int>(bare);
                foreach (var (id, value) in WholeItemsPoe2.Lines(saved, type)) if (!id.StartsWith("local_", StringComparison.Ordinal)) expected[id] = expected.GetValueOrDefault(id) + value;
                var bag = s.PlayerStatBag();
                var wrong = expected.Keys.Union(bag.Keys).Where(id => expected.GetValueOrDefault(id) != bag.GetValueOrDefault(id)).Select(id => $"{id} {bag.GetValueOrDefault(id)} instead of {expected.GetValueOrDefault(id)}").ToList();
                if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(saved, type)}");
            }
            output.WriteLine($"{type.Name}: {wanted.Select(WholeItemsPoe2.FamilyOf).Distinct().Count()} families, {wanted.Count} modifiers");
            if (wanted.Find(m => !seen.Contains(m.Hash)) is { } never) faults.Add($"{type.Name}: {never.Id} on no jewel");
        }
        Report(faults, n);
    }

    [Fact]
    public void A_magic_flask_heals_and_costs_what_it_says()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        foreach (string className in new[] { "LifeFlask", "ManaFlask", "UtilityFlask" })
        {
            var bases = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && t.Flask is not null && t.DropLevel > 0 && Item.CanSerialize(t.Components)).DistinctBy(t => t.Hash).ToList();
            Assert.NotEmpty(bases);
            // The strongest that a level 100 character without items can take in whole.
            var type = className == "UtilityFlask" ? bases[0] : bases.Where(t => t.Flask!.LifePerUse <= 400 && t.Flask.ManaPerUse <= 150).MaxBy(t => t.Flask!.LifePerUse + t.Flask.ManaPerUse)!;
            var random = new Random(type.Row);
            var wanted = WholeItemsPoe2.Rungs(type, Poe2ModTable.Regular);
            output.WriteLine($"{type.Name}: {wanted.Select(WholeItemsPoe2.FamilyOf).Distinct().Count()} families, {wanted.Count} modifiers");
            foreach (var rolled in WholeItemsPoe2.Covering(type, wanted, random, ItemRarity.Magic))
            {
                n++;
                int quality = random.Next(21);
                var item = rolled with { Quality = (byte)quality };
                var sums = WholeItemsPoe2.Sum(rolled.Mods.Where(m => m.Section == ModSection.Explicit).SelectMany(m => WholeItemsPoe2.Of(m.Hash).Stats.Zip(m.Values)));
                int Of(string id) => sums.GetValueOrDefault(id);
                var f = type.Flask!;
                string text = $"{type.Name} (quality {quality}): " + string.Join("; ", rolled.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => $"{WholeItemsPoe2.Of(m.Hash).Id} {string.Join(",", m.Values)}"));
                double amount = (100 + Of("local_flask_amount_to_recover_+%")) / 100.0, fine = (100 + quality) / 100.0;
                int life = Nearest(f.LifePerUse * fine * (amount + Of("local_flask_life_to_recover_+%") / 100.0)), mana = Nearest(f.ManaPerUse * fine * (amount + Of("local_flask_mana_to_recover_+%") / 100.0)),
                    most = f.MaxCharges * (100 + Of("local_max_charges_+%")) / 100, uses = Math.Max(1, f.PerCharge * (100 + Of("local_charges_used_+%")) / 100);
                var made = Poe2ItemProperties.Flask(item, type, ItemWorldPoe2.Mods, Poe2Uniques.Current)!;
                bool charm = className == "UtilityFlask";
                int tenths = charm ? Nearest(f.RecoveryTenths * (fine + Of("local_charm_duration_+%") / 100.0)) : Nearest(f.RecoveryTenths / ((100 + Of("local_flask_recovery_speed_+%")) / 100.0));
                if (Math.Abs(made.Life - life) > 1 || Math.Abs(made.Mana - mana) > 1 || made.MaxCharges != most || made.PerUse != uses || Math.Abs((charm ? made.CharmTenths : made.RecoveryTenths) - tenths) > 1)
                    faults.Add($"{made} instead of life {life}, mana {mana}, {most} charges, {uses} a use, {tenths} tenths\n    {text}");
                if (charm) continue;
                // Drunk at 1 life or mana: what comes back, and the charges it takes.
                bool drinksLife = className == "LifeFlask";
                (double Back, int Spent) Drink(bool drink)
                {
                    var s = ItemWorldPoe2.World([WholeItemsPoe2.Saved(item, type, quality, inventory: 12)]);
                    s.Tick(0.1);
                    WornStats.Set(s, drinksLife ? "_playerLife" : "_playerMana", 1);
                    int charges = s.Flasks[0].Item.Charges;
                    if (drink) s.Handle(Convert.FromHexString("008C0000000000"), 0.2);
                    int spent = charges - s.Flasks[0].Item.Charges;
                    for (double t = 0.25; t < 0.2 + tenths / 10.0 + 0.3; t += 0.05) s.Tick(t);
                    return ((drinksLife ? s.PlayerLife : s.PlayerMana) - 1, spent);
                }
                var (with, spentWith) = Drink(true);
                double got = with - Drink(false).Back, low = (100 + Of(drinksLife ? "local_flask_amount_to_recover_+%_when_on_low_life" : "local_flask_amount_to_recover_+%_when_on_low_mana")) / 100.0,
                    wants = (drinksLife ? life : mana) * low;
                if (Math.Abs(got - wants) > Math.Max(2, wants * 0.02)) faults.Add($"drunk: {got} instead of {wants:f0}\n    {text}");
                if (spentWith != uses) faults.Add($"{spentWith} charges instead of {uses}\n    {text}");
            }
        }
        Report(faults, n);
    }

    // ---- Spells, leech ----------------------------------------------------------------------------------------------------------------------

    // Of a spell: the raises of its level and its damage by its element, its critical hits left out.
    static readonly (string Gem, string Element)[] Casts = [("FireballPlayer", "fire"), ("IceNovaPlayer", "cold"), ("SparkPlayer", "lightning")];

    static (int Damage, double Seconds, int Level) Cast(IReadOnlyList<SavedItem> worn, string gem, int level)
    {
        var s = ItemWorldPoe2.World(worn, CharacterClass.Sorceress, monsters: ItemWorldPoe2.Dummies(null, (205, 200)), gems: [new SavedGem(PlayerStatBenchPoe2.GemOf(gem).Hash, (byte)level, 0)]);
        int before = s.MonsterLife(0), used = s.GemLevelInUse(0);
        WornStats.Set(s, "_playerMana", 100_000);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 1);
        double seconds = s.LastPlayerAction?.Seconds ?? double.NaN;
        s.Handle(Convert.FromHexString("01AC00"), 1.02);
        for (double t = 1.02; t < 5 && s.MonsterLife(0) == before; t += 1 / 60.0) s.Tick(t);
        return (before - s.MonsterLife(0), seconds, used);
    }

    [Theory]
    [InParts(8)]
    [Trait("Speed", "Slow")]
    public void A_spell_has_the_level_the_damage_and_the_speed_of_the_rare(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        var plain = new ConcurrentDictionary<(string, int), Lazy<(int Damage, double Seconds, int Level)>>();
        int n = 0, left = 0;
        Parallel.ForEach(InPartsAttribute.Of(Rares(t => t.ClassName is "Wand" or "Staff" or "Focus" or "Amulet" or "Ring" or "Gloves" or "Helmet" or "Sceptre", 14), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
            foreach (var (gem, element) in Casts)
            {
                if (sums.Keys.Any(id => id.StartsWith("non_skill_base_", StringComparison.Ordinal) || id.Contains("damage_+%_", StringComparison.Ordinal) && !id.EndsWith("_mod_all_spell_damage_+%_final", StringComparison.Ordinal) && !id.Contains("allies") && !id.Contains("minion")
                    || id.Contains("cast_speed_+%_", StringComparison.Ordinal) || id.Contains("additional_projectiles", StringComparison.Ordinal))) { Interlocked.Increment(ref left); continue; }
                Interlocked.Increment(ref n);
                const int Own = 10;
                int level = Own + Of("spell_skill_gem_level_+", $"{element}_spell_skill_gem_level_+", $"{element}_skill_gem_level_+", "skill_gem_level_+", "all_skill_gem_level_+") + (element != "cold" ? Of("projectile_skill_gem_level_+") : 0);
                var bare = plain.GetOrAdd((gem, level), k => new(() => Cast([], k.Item1, k.Item2))).Value;
                // Two increases of a weapon or focus, "increased Spell Damage" by their text, and the others add up.
                double inc = 100 + Of("spell_damage_+%", "damage_+%", $"{element}_damage_+%", "elemental_damage_+%"), final = new[] { "wand", "staff", "foci" }.Aggregate(1.0, (f, w) => f * (100 + Of($"{w}_mod_all_spell_damage_+%_final")) / 100);
                double expected = bare.Damage * inc / 100 * final, seconds = bare.Seconds / (1 + Of("base_cast_speed_+%", "skill_speed_+%") / 100.0);
                var got = Cast([c.Item], gem, Own);
                var wrong = new List<string>();
                if (got.Level != level) wrong.Add($"level {got.Level} instead of {level}");
                if (Math.Abs(got.Damage - expected) > Math.Max(1.6, 0.006 * expected)) wrong.Add($"hit {got.Damage} instead of {expected:f1}");
                if (Math.Abs(got.Seconds - seconds) > 0.003) wrong.Add($"cast {got.Seconds:f4} instead of {seconds:f4}");
                if (wrong.Count > 0) faults.Add($"{gem} {string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
            }
        });
        output.WriteLine($"{left} left out");
        Report(faults, n);
    }

    [Theory]
    [InParts(5)]
    [Trait("Speed", "Slow")]
    public void A_hit_leeches_and_gives_what_the_rare_says(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new ConcurrentBag<string>();
        int n = 0;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        bool Attacks(Poe2Items.ItemType t) => t.Name != "Trarthan Cannon" && t.ClassName is "One Hand Mace" or "Two Hand Mace" or "One Hand Sword" or "Spear" or "Warstaff" or "Bow" or "Dagger";
        Parallel.ForEach(InPartsAttribute.Of(Rares(t => Attacks(t) || t.ClassName is "Ring" or "Gloves" or "Amulet" or "Quiver", 30), part, parts), new ParallelOptions { MaxDegreeOfParallelism = 8 }, c =>
        {
            var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(c.Item, c.Type));
            int Of(params string[] ids) => ids.Sum(id => sums.GetValueOrDefault(id));
            int life = Of("local_life_leech_from_physical_damage_permyriad", "base_life_leech_from_physical_attack_damage_permyriad"), mana = Of("local_mana_leech_from_physical_damage_permyriad", "base_mana_leech_from_physical_attack_damage_permyriad"),
                gain = Of("local_life_gain_per_target", "base_life_gain_per_target"), killLife = Of("base_life_gained_on_enemy_death"), killMana = Of("base_mana_gained_on_enemy_death");
            if (life + mana + gain + killLife + killMana == 0 || sums.Keys.Any(id => id.StartsWith("non_skill_base_", StringComparison.Ordinal))) return;
            Interlocked.Increment(ref n);
            SavedItem[] worn = Attacks(c.Type) || c.Type.ClassName == "Quiver" ? [.. c.Beside, c.Item] : [Place(ItemWorldPoe2.Item(mace), Poe2Equipment.Weapon1Row), c.Item];
            // The leech is of the physical part alone, so what the hit does of the other types is taken off.
            var held = Attacks(c.Type) ? c.Type : c.Type.ClassName == "Quiver" ? ItemWorldPoe2.Plain("Bow") : mace;
            var hands = held == c.Type ? WholeItemsPoe2.Made(c.Item, c.Type, sums).Weapon! : WholeItemsPoe2.Made(ItemWorldPoe2.Item(held), held, new Dictionary<string, int>()).Weapon!;
            int physical = Nearest((hands.Damage[0].Max + Of("attack_maximum_added_physical_damage")) * ((100 + Of("physical_damage_+%", "damage_+%", "attack_damage_+%")) / 100f) * PlainAttackPoe2.Share(held, 100));
            if (sums.Keys.Any(Left) || held.ClassName == "Bow" && Of("projectile_damage_+%", "damage_+%_with_bow_skills") != 0) return;
            (InstanceSessionPoe2 S, double Life, double Mana, int LifeBefore, int ManaBefore) Strike(bool kills)
            {
                var s = ItemWorldPoe2.World(worn, monsters: ItemWorldPoe2.Dummies(null, (205, 200)));
                s.Tick(0.5);
                WornStats.Set(s, "_playerLife", 200);
                WornStats.Set(s, "_playerMana", 100);
                if (kills) WornStats.SetMonsterLife(s, 0, 1);
                int before = s.MonsterLife(0), lifeBefore = s.PlayerLife, manaBefore = s.PlayerMana;
                s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), 1);
                s.Handle(Convert.FromHexString("01AC00"), 1.02);
                for (double t = 1.02; t < 5; t += 1 / 60.0)
                {
                    (lifeBefore, manaBefore) = (s.PlayerLife, s.PlayerMana);
                    s.Tick(t);
                    if (s.MonsterLife(0) != before) break;
                }
                var left = s.LeechLeft;
                return (s, left.Life, left.Mana, lifeBefore, manaBefore);
            }
            var hit = Strike(false);
            var wrong = new List<string>();
            if (Math.Abs(hit.Life - physical * life / 10_000.0) > 0.01 * physical * life / 10_000.0 + 0.01) wrong.Add($"life leech {hit.Life} instead of {physical * life / 10_000.0}");
            if (Math.Abs(hit.Mana - physical * mana / 10_000.0) > 0.01 * physical * mana / 10_000.0 + 0.01) wrong.Add($"mana leech {hit.Mana} instead of {physical * mana / 10_000.0}");
            // One tick of regeneration and leech beside it.
            if (hit.S.PlayerLife - hit.LifeBefore is var got && Math.Abs(got - gain) > 2 + Of("base_life_regeneration_rate_per_minute") / 3600.0) wrong.Add($"{got} life by the hit instead of {gain}");
            var kill = Strike(true);
            if (kill.S.PlayerLife - kill.LifeBefore is var gave && Math.Abs(gave - gain - killLife - kill.S.Sheet.MaximumLife * Of("recover_%_maximum_life_on_kill") / 100.0) > 2 + Of("base_life_regeneration_rate_per_minute") / 3600.0) wrong.Add($"{gave} life by the kill instead of {gain + killLife}");
            if (kill.S.PlayerMana - kill.ManaBefore is var gaveMana && Math.Abs(gaveMana - killMana - kill.S.Sheet.MaximumMana * Of("maximum_mana_%_gained_on_kill") / 100.0) > 2) wrong.Add($"{gaveMana} mana by the kill instead of {killMana}");
            if (wrong.Count > 0) faults.Add($"{string.Join("; ", wrong)}\n    {WholeItemsPoe2.Text(c.Item, c.Type)}");
        });
        Report(faults, n);
    }

    // A roll at a tenth of the range: the lightning part of a critical hit stands there too, not where a hit of twice the damage would have it.
    [Fact]
    public void A_critical_hit_multiplies_each_type_as_it_was_rolled()
    {
        if (Off) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var besides = new Dictionary<string, int>
        {
            ["attack_minimum_added_physical_damage"] = 1000, ["attack_maximum_added_physical_damage"] = 1000,
            ["attack_minimum_added_lightning_damage"] = 1, ["attack_maximum_added_lightning_damage"] = 2000,
            ["critical_strike_chance_+%"] = 1_000_000,
        };
        double physical = 1000 + mace.Weapon!.MinimumDamage + Math.Floor(0.1 * (mace.Weapon.MaximumDamage - mace.Weapon.MinimumDamage + 1)), lightning = 201;
        int dealt = Blow([Place(ItemWorldPoe2.Item(mace), Poe2Equipment.Weapon1Row)], 0.1, besides, resist: 40).Dealt;
        double whole = 2 * (physical + 0.6 * lightning) * PlainAttackPoe2.Grown;     // the attack's share of both
        Assert.InRange(dealt, whole - 6, whole + 6);
    }
}
