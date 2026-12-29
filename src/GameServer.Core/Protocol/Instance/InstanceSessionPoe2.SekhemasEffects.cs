using GameServer.Core.World;
using Effect = GameServer.Core.World.Poe2Relics.Effect;

namespace GameServer.Core.Protocol.Instance;

internal sealed class SekhemasEffects
{
    public readonly HashSet<int> Rows = [];
    public int Scythe, Toll, Blade;
    public bool Gambled;
    public SekhemasEffects Copy(bool crossingFloor = true)
    {
        var clone = new SekhemasEffects { Scythe = Scythe, Toll = Toll, Blade = Blade, Gambled = Gambled };
        clone.Rows.UnionWith(Rows);
        if (crossingFloor) clone.Rows.Remove(55); // Sacred Water boost expires on crossing a floor.
        return clone;
    }
}

public sealed partial class InstanceSessionPoe2
{
    partial void CarrySekhemasMarket(SekhemasCarryPoe2.State carry, bool restore);
    partial void SekhemasAfflictionGranted();
    partial void StartSekhemasMarket();
    partial void SekhemasWaterHit(int damage);

    // Local 1.0.1 SanctumPersistentEffects and EffectCategories. Only initial effects;
    // the follow-up rows are represented by counters, not offered as separate rewards.
    private static readonly Dictionary<int, (int Category, string Name)> SekhemasEffectsByRow = new()
    {
        [0] = (1, "Honed Claws"),
        [1] = (2, "Fright Mask"),
        [2] = (3, "Deadly Snare"),
        [3] = (1, "Dark Pit"),
        [4] = (1, "Low Rivers"),
        [5] = (1, "Blunt Sword"),
        [6] = (1, "Rapid Quicksand"),
        [8] = (2, "Hare Foot"),
        [9] = (2, "Flooding Rivers"),
        [10] = (4, "Reparations"),
        [11] = (1, "Leaking Waterskin"),
        [12] = (1, "Gate Toll"),
        [13] = (3, "Death Toll (Water)"),
        [14] = (3, "Death Toll (Life)"),
        [22] = (1, "Exhausted Wells"),
        [23] = (1, "Spiked Shell"),
        [24] = (1, "Hungry Fangs"),
        [25] = (3, "Branded Balbalakh"),
        [26] = (1, "Suspected Sympathiser"),
        [27] = (2, "Honoured Challenger"),
        [28] = (1, "Black Smoke"),
        [29] = (2, "Scrying Crystal"),
        [30] = (1, "Trade Tariff"),
        [31] = (2, "Silver Tongue"),
        [32] = (4, "Imperial Seal"),
        [33] = (4, "Garukhan's Favour"),
        [34] = (1, "Winter Drought"),
        [35] = (4, "Earned Honour"),
        [36] = (4, "Ahkeli's Guard"),
        [37] = (2, "Glowing Orb"),
        [38] = (3, "Veiled Sight"),
        [39] = (1, "Red Smoke"),
        [40] = (1, "Golden Smoke"),
        [41] = (1, "Purple Smoke"),
        [42] = (3, "Ghastly Scythe"),
        [45] = (4, "Orbala's Leathers"),
        [47] = (4, "Sekhema's Cloak"),
        [48] = (4, "Dekhara's Necklace"),
        [49] = (3, "Unassuming Brick"),
        [50] = (2, "Moment's Peace"),
        [51] = (1, "Spiked Exit"),
        [53] = (3, "Unquenched Thirst"),
        [54] = (1, "Dishonoured Tattoo"),
        [55] = (2, "Diverted River"),
        [56] = (4, "Raincaller"),
        [57] = (1, "Deceptive Mirror"),
        [58] = (1, "Haemorrhage"),
        [59] = (4, "All-Seeing Eye"),
        [60] = (2, "Lustrous Pearl"),
        [61] = (2, "Viscous Ichor"),
        [63] = (2, "Sanguine Vial"),
        [64] = (2, "Ornate Dagger"),
        [65] = (2, "Assassin's Blade"),
        [75] = (2, "Enchanted Urn"),
        [76] = (2, "Adrenaline Vial"),
        [77] = (2, "Mirror of Fortune"),
        [78] = (2, "Orbala Statuette"),
        [79] = (4, "Holy Water"),
        [80] = (2, "Fountain of Youth"),
        [81] = (2, "Silver Chalice"),
        [82] = (2, "Black Pearl"),
        [83] = (2, "Balbala's Gift"),
        [84] = (2, "Chipped Dice"),
        [85] = (2, "Upward Path"),
        [86] = (4, "Sacred Mirror"),
        [87] = (4, "Crystal Shard"),
        [88] = (2, "Lustrous Lacquer"),
        [89] = (1, "Forgotten Traditions"),
        [91] = (1, "Season of Famine"),
        [92] = (1, "Myriad Aspersions"),
        [93] = (1, "Costly Aid"),
        [94] = (1, "Chains of Binding"),
        [96] = (1, "Untouchable"),
        [97] = (1, "Rusted Mallet"),
        [98] = (1, "Weakened Flesh"),
        [99] = (1, "Fiendish Wings"),
        [103] = (1, "Worn Sandals"),
        [104] = (3, "Orb of Negation"),
        [105] = (1, "Tradition's Demand"),
        [106] = (3, "Chiselled Stone"),
        [107] = (3, "Glass Shard"),
        [108] = (1, "Iron Manacles"),
        [109] = (1, "Sharpened Arrowhead"),
        [110] = (1, "Shattered Shield"),
        [111] = (3, "Corrosive Concoction"),
        [112] = (5, "Pledge to the Guileful"),
        [113] = (5, "Pledge to the Powerful"),
        [114] = (5, "Pledge to the Deserted"),
        [115] = (5, "Pledge to the Afflicted"),
    };

    private static string SekhemasEffectName(int row) =>
        SekhemasEffectsByRow.TryGetValue(row, out var e) ? e.Name : "Unavailable";
    // Combat bonuses end at the first altar, but the shop and key chests remain
    // usable there. Keep their modifiers until the character actually leaves.
    internal bool HasSekhemasEffect(int row) => _sekhemas is { Relics: not null } run &&
        (!run.Rewarded || row is 30 or 31 or 83 or 84 or 85 or 91 or 105 or 112 or 114) && run.Active.Rows.Contains(row);
    private int RelicStat(Effect stat)
    {
        if (_sekhemas is not { Relics: { } relics } run || run.Active.Rows.Contains(104) ||
            run.Rewarded && stat is not (Effect.MerchantCost or Effect.MerchantOptions)) return 0;
        return relics[stat] * (100 + (run.Active.Rows.Contains(75) ? 30 : 0) - (run.Active.Rows.Contains(89) ? 50 : 0)) / 100;
    }

    private int[] SekhemasPool(bool boon, bool major = false)
    {
        if (_sekhemas is not { Relics: not null } || boon && HasSekhemasEffect(49) ||
            !boon && !major && HasSekhemasEffect(48)) return [];
        int category = (boon ? 2 : 1) + (major ? 2 : 0);
        return [.. SekhemasEffectsByRow.Where(p => p.Value.Category == category && !HasSekhemasEffect(p.Key))
            .Select(p => p.Key)];
    }

    private int RandomSekhemasEffect(bool boon, bool major = false)
    {
        var rows = SekhemasPool(boon, major);
        return rows.Length > 0 ? rows[_random.Next(rows.Length)] : -1;
    }

    internal bool GrantSekhemasEffect(int row) => GrantTrialEffect(row, triggered: false);

    private bool GrantTrialEffect(int row, bool triggered)
    {
        if (_sekhemas is not { Relics: not null, Honour: > 0 } run || run.Stage == SekhemasStage.Won ||
            !SekhemasEffectsByRow.TryGetValue(row, out var item) || run.Active.Rows.Contains(row)) return false;
        bool boon = item.Category is 2 or 4, curse = item.Category is 1 or 3;
        if (boon && HasSekhemasEffect(49) || item.Category == 1 && HasSekhemasEffect(48)) return false;
        if (curse && RelicStat(Effect.Avoid) is > 0 and var chance && _random.Next(100) < chance) return false;

        // One conversion per draw. A triggered grant never recursively converts or doubles itself.
        int conversion = triggered ? -1 : curse && HasSekhemasEffect(87) ? 87 :
            boon && HasSekhemasEffect(107) ? 107 : item.Category == 2 && HasSekhemasEffect(81) ? 81 : -1;
        if (conversion >= 0)
        {
            int replacement = RandomSekhemasEffect(conversion != 107, conversion == 81);
            if (replacement >= 0)
            {
                run.Active.Rows.Remove(conversion);
                return GrantTrialEffect(replacement, triggered: true);
            }
        }

        run.Active.Rows.Add(row);
        switch (row)
        {
            case 14: run.Active.Toll = 8; break;
            case 33: run.ProtectedHits++; break;
            case 42: run.Active.Scythe = 3; break;
            case 65: run.Active.Blade = 10; break;
        }
        RefreshTrialEffect(run, row);
        if (triggered) run.Changes.Add(InstanceShopPoe2.ChatLine("Additional effect: " + item.Name));
        if (curse)
        {
            if (HasSekhemasEffect(115)) SekhemasAfflictionGranted();
            if (!triggered && row != 92 && HasSekhemasEffect(92))
                GrantTrialEffect(RandomSekhemasEffect(false), triggered: true);
        }
        return true;
    }

    internal bool RemoveSekhemasEffect(int row)
    {
        if (_sekhemas is not { } run || !run.Active.Rows.Remove(row)) return false;
        if (row == 33) run.ProtectedHits = 0;
        RefreshTrialEffect(run, row);
        return true;
    }

    private void RefreshTrialEffect(SekhemasRun run, int row)
    {
        if (row is 23 or 63) UpdateTrialMonsterLife(run);
        if (row is 75 or 89 or 104 or 88 or 110 or 111)
        {
            // A temporary combat bonus changes the cap but not the trial’s saved honour.
            // Apply the same basis on both sides so crossing the boundary between effect changes is lossless.
            long pools = (long)_maximumLife + TrialHonourShield(run);
            run.Changes.AddRange(ApplyRelicLife(run));
            // Keep the original ward and Mind Over Matter contributions. A disabled
            // life or defence relic must not leave a second bonus in maximum honour.
            run.BaseHonour = (int)Math.Clamp(run.BaseHonour - pools + _maximumLife + TrialHonourShield(run), 1, int.MaxValue);
        }
        if (row is 75 or 89 or 104 or 78 or 98 or 88 or 110 or 111)
        {
            int old = run.Maximum;
            decimal value = run.BaseHonour * (100m + RelicStat(Effect.Maximum)) / 100;
            if (HasSekhemasEffect(78)) value *= 1.25m;
            if (HasSekhemasEffect(98)) value *= 0.75m;
            if (run.Active.Rows.Contains(46)) value *= 0.5m;
            if (UniqueTrialEffect(Flame)) value = 1;
            run.Maximum = (int)Math.Clamp(value, 1, int.MaxValue);
            run.Honour = (int)Math.Min(run.Maximum, (long)run.Honour + Math.Max(0, run.Maximum - old));
        }
        if (row is 8 or 75 or 89 or 104 or 103) RefreshTrialMovement(run, observationTime);
    }

    private static IReadOnlyList<byte[]> TrialEffectMessages(SekhemasRun run)
    {
        if (run.Changes.Count == 0) return [];
        var sent = run.Changes.ToArray();
        run.Changes.Clear();
        return sent;
    }

    private IReadOnlyList<byte[]> TrialPact(SekhemasRun run)
    {
        if (!SekhemasApproaching || run.Active.Gambled)
            return [HonourLine(run, "Only one major pact before the boss.")];
        var good = RandomSekhemasEffect(true, major: true);
        var bad = RandomSekhemasEffect(false, major: true);
        if (good < 0 || bad < 0) return [HonourLine(run, "No pact is available.")];
        run.Active.Gambled = true;
        bool given = GrantSekhemasEffect(good);
        bool cursed = GrantSekhemasEffect(bad);
        return [.. TrialEffectMessages(run), HonourLine(run,
            $"Local pact: {(given ? SekhemasEffectName(good) : "no boon")} / {(cursed ? SekhemasEffectName(bad) : "no affliction")}. /sekhemas effects")];
    }

    private static IReadOnlyList<byte[]> ListTrialEffects(SekhemasRun run)
    {
        var lines = run.Active.Rows.Where(SekhemasEffectsByRow.ContainsKey).Order().Select(SekhemasEffectName).Chunk(5)
            .Select(chunk => InstanceShopPoe2.ChatLine(string.Join(", ", chunk)));
        return [HonourLine(run, "Active effects:"), .. lines];
    }

    private bool SekhemasImmune(double now) => _sekhemas is { Relics: not null } run &&
        (HasSekhemasEffect(50) || now < run.ImmuneUntil);

    private double SekhemasDefence(bool armour, double value)
    {
        if (_sekhemas?.Relics is null) return value;
        if (UniqueTrialEffect(Draught) || HasSekhemasEffect(111) || HasSekhemasEffect(armour ? 109 : 108)) return 0;
        return value * (100 + RelicStat(Effect.Defences)) / 100d * (HasSekhemasEffect(88) ? 1.5 : 1);
    }

    private double SekhemasShieldScale() => UniqueTrialEffect(Draught) || HasSekhemasEffect(111) ? 0 :
        (100 + RelicStat(Effect.Defences)) / 100d * (HasSekhemasEffect(88) ? 1.5 : 1) * (HasSekhemasEffect(110) ? 0.5 : 1);

    private int SekhemasMaximumShield(int value) =>
        (int)Math.Min(int.MaxValue, Math.Floor(value * SekhemasShieldScale() + 1e-8));

    private IReadOnlyList<byte[]> CompleteSekhemasBoss(int i)
    {
        if (_sekhemas is not { Relics: not null } run || !SekhemasBossIndex(i) || _monsterLife[i] != 0) return [];
        var sent = new List<byte[]>();
        RemoveSekhemasEffect(58);
        if (_higherGuardians is not { Count: > 1 })
        {
            // The final guardian counts as a room. Resolve exit hazards before committing
            // the victory or consuming a key, including the eighth room's Death Toll.
            var stage = run.Stage;
            run.Stage = SekhemasStage.Guardian;
            sent.AddRange(CompleteSekhemasRoom());
            if (_sekhemas != run || _playerLife <= 0) return sent;
            run.Stage = stage;
        }
        if (RestoreHonour(run, RelicStat(Effect.BossHonourRestore)) > 0)
            sent.Add(HonourLine(run, "Boss relic restored honour."));
        return sent;
    }
}
