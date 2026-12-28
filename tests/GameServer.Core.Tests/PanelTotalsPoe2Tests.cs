using System.Reflection;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The rows of the client's character panel that the server fills (InstanceSessionPoe2.SheetTotals.cs, .SheetDefences.cs), against
/// Data/poe2-panel-vectors.json: each row's stats and conditions, and what the 1.0 client's own calculators make of the same character
/// (scripts/re/poe2/panel_vectors.py), for a tester's Deadeye and for a level 1 character without anything.</summary>
[Collection(SharedState.Name)]
public sealed class PanelTotalsPoe2Tests
{
    static readonly string Vectors = Path.Combine(AppContext.BaseDirectory, "Data", "poe2-panel-vectors.json");

    internal static InstanceSessionPoe2 World(string who)
    {
        bool before = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2.PanelTotalsDefault = true;
        try
        {
            var s = who == "deadeye" ? PresetWorldPoe2.InWorld(1000) : PresetWorldPoe2.WithTree(CharacterClass.Ranger, [], level: 1);
            s.CombatRules = true;   // as the live server; without them no defences are sent
            return s;
        }
        finally { InstanceSessionPoe2.PanelTotalsDefault = before; }
    }

    static object? Call(InstanceSessionPoe2 s, string name, params object?[] a) =>
        typeof(InstanceSessionPoe2).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, a);

    // What the player's own stat list holds after an update: what the client has.
    internal static Dictionary<uint, int> Sent(InstanceSessionPoe2 s)
    {
        var totals = (List<(uint, int)>)Call(s, "SheetDefencesLocked", 1.0)!;
        typeof(InstanceSessionPoe2).GetField("_sheetDefences", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(s, totals);
        var sheet = (Poe2CharacterStats.Sheet)Call(s, "CurrentSheet")!;
        return ((IReadOnlyList<(uint Key, int Value)>)Call(s, "WithSheetDefences", sheet.Stats)!).ToDictionary(x => x.Key, x => x.Value);
    }

    static SortedDictionary<string, int> Bag(InstanceSessionPoe2 s)
    {
        var sheet = (Poe2CharacterStats.Sheet)Call(s, "CurrentSheet")!;
        var sent = Sent(s);
        return new(s.CombatStats(1).Where(x => x.Value != 0).ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal)
        {
            ["maximum_life"] = sheet.MaximumLife, ["maximum_mana"] = sheet.MaximumMana, ["maximum_energy_shield"] = sheet.MaximumEnergyShield,
            ["strength"] = sheet.Strength, ["dexterity"] = sheet.Dexterity, ["intelligence"] = sheet.Intelligence,
            ["armour"] = sent[Poe2CharacterStats.Armour], ["evasion_rating"] = sent[Poe2CharacterStats.EvasionRating],
            ["block_%"] = sent[InstanceSessionPoe2.BlockKey],
        };
    }

    [Theory]
    [InlineData("deadeye")]
    [InlineData("bare")]
    public void Every_row_shows_what_the_clients_own_formula_gives(string who)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World(who);
        // Game_POE2_PANEL_BAGS=<folder>: writes the characters for panel_vectors.py.
        if (Environment.GetEnvironmentVariable("Game_POE2_PANEL_BAGS") is { Length: > 0 } folder)
            File.WriteAllText(Path.Combine(folder, who + ".json"), JsonSerializer.Serialize(Bag(s)));
        using var file = JsonDocument.Parse(File.ReadAllText(Vectors));
        var made = file.RootElement.GetProperty("characters").GetProperty(who);
        var bag = made.GetProperty("bag").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        Assert.True(bag.OrderBy(x => x.Key, StringComparer.Ordinal).SequenceEqual(Bag(s)), "the character is another one: run scripts/re/poe2/panel_vectors.py again");
        var client = made.GetProperty("client").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        var sent = Sent(s);
        var wrong = new List<string>();
        int rows = 0;
        foreach (var row in file.RootElement.GetProperty("rows").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            foreach (var stat in row.GetProperty("shows").EnumerateArray())
            {
                string name = stat[0].GetString()!;
                uint key = Protocol.Poe2Build.Stat(stat[1].GetUInt32());   // the vectors are of client 1.0.0
                if (!client.TryGetValue(name, out int expected)) continue;
                rows++;
                if (!sent.TryGetValue(key, out int value) || value != expected) wrong.Add($"{id}: {name} {(sent.ContainsKey(key) ? value : "not sent")}, the client's formula {expected}");
            }
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.Equal(made.GetProperty("shown").GetInt32(), rows);
    }

    [Fact]
    public void What_the_server_does_not_work_out_or_the_client_foretells_with_is_not_sent()
    {
        if (!PresetWorldPoe2.Ready) return;
        using var file = JsonDocument.Parse(File.ReadAllText(Vectors));
        var sent = Sent(World("deadeye"));
        Assert.Contains(InstanceSessionPoe2.PanelKeys.ManaRecovery, sent.Keys);
        Assert.NotEqual(0, file.RootElement.GetProperty("notSent").GetArrayLength());
        foreach (var stat in file.RootElement.GetProperty("notSent").EnumerateArray())
            Assert.False(sent.ContainsKey(Protocol.Poe2Build.Stat(stat.GetProperty("key").GetUInt32())), stat.GetProperty("stat").GetString());
    }

    [Fact]
    public void Without_the_switch_the_totals_stay_away()
    {
        if (!PresetWorldPoe2.Ready) return;
        bool before = InstanceSessionPoe2.PanelTotalsDefault;
        InstanceSessionPoe2.PanelTotalsDefault = false;
        try
        {
            var s = PresetWorldPoe2.InWorld(1000);
            s.CombatRules = true;
            var sent = Sent(s);
            Assert.Contains(InstanceSessionPoe2.BlockKey, sent.Keys);
            Assert.DoesNotContain(InstanceSessionPoe2.PanelKeys.ManaRecovery, sent.Keys);
        }
        finally { InstanceSessionPoe2.PanelTotalsDefault = before; }
    }

    [Fact]
    public void The_totals_are_the_pools_own_rates()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = World("deadeye");
        s.Tick(1);
        s.SetPools(mana: 1);
        int before = s.PlayerMana;
        for (double t = 1.05; t < 11.01; t += 0.05) s.Tick(t);
        Assert.InRange(s.PlayerMana - before, Sent(s)[InstanceSessionPoe2.PanelKeys.ManaRecovery] / 6.0 - 2, Sent(s)[InstanceSessionPoe2.PanelKeys.ManaRecovery] / 6.0 + 2);
    }

    [Fact]
    public void Nothing_goes_out_while_no_total_changes()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldFight();
        var field = typeof(InstanceSessionPoe2).GetField("_sheetDefences", BindingFlags.Instance | BindingFlags.NonPublic)!;
        // The first look after a change does send them, once; and says what changed when it is more.
        field.SetValue(s, new List<(uint, int)>());
        List<(uint, int)>? sent = null;
        var updates = new List<string>();
        for (double t = 15; t < 25; t += 0.05)
        {
            if (!s.Tick(t).Any(Sheet)) continue;
            var now = (List<(uint, int)>)field.GetValue(s)!;
            updates.Add($"{t:0.00}: {(sent is null ? "all" : string.Join(", ", now.Except(sent).Select(x => $"0x{x.Item1:x} {x.Item2}")))}");
            sent = [.. now];
        }
        Assert.True(updates.Count == 1, string.Join("; ", updates));

        static InstanceSessionPoe2 PresetWorldFight()
        {
            var s = World("deadeye");
            // Until Wind Dancer has its stages: each changes the evasion rating, which has to go out.
            for (double t = 0.05; t < 15; t += 0.05) s.Tick(t);
            return s;
        }
        // The whole sheet's update holds the mana recovery.
        static bool Sheet(byte[] m) => SheetDefencesPoe2Tests.Sent([m], InstanceSessionPoe2.PanelKeys.ManaRecovery) is not null;
    }
}
