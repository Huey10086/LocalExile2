using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The character sheet against the 1.0 client's own calculators (Data/poe2-sheet-vectors-100.json,
/// scripts/re/poe2/sheet_vectors.py).</summary>
public class SheetVectorsPoe2Tests
{
    public static IEnumerable<object[]> Cases()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "poe2-sheet-vectors-100.json")));
        return [.. doc.RootElement.EnumerateArray().Select(e => new object[] { e.GetRawText() })];
    }

    [Fact]
    public void Every_sheet_is_the_clients()
    {
        var wrong = new List<string>();
        int count = 0;
        foreach (string text in Cases().Select(c => (string)c[0]))
        {
            using var doc = JsonDocument.Parse(text);
            int[] Ints(string name) => [.. doc.RootElement.GetProperty(name).EnumerateArray().Select(v => v.GetInt32())];
            var (own, want) = (Ints("attributes"), Ints("sheet"));
            var row = Poe2Classes.Of(CharacterClass.Warrior) with { Strength = own[0], Dexterity = own[1], Intelligence = own[2] };
            var sheet = Poe2CharacterStats.For(row, doc.RootElement.GetProperty("level").GetInt32(),
                [.. doc.RootElement.GetProperty("modifiers").EnumerateObject().Select(m => (m.Name, 0u, m.Value.GetInt32()))]);
            int[] got = [sheet.Strength, sheet.Dexterity, sheet.Intelligence, sheet.MaximumLife, sheet.MaximumMana, sheet.MaximumEnergyShield];
            if (!got.SequenceEqual(want)) wrong.Add($"{text}: {string.Join(",", got)}");
            count++;
        }
        Assert.True(count > 100);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count}:\n{string.Join("\n", wrong)}");
    }

    // Data/poe2-spirit-vectors-100.json: the same script's, the Spirit pool.
    [Fact]
    public void Every_spirit_pool_is_the_clients()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "poe2-spirit-vectors-100.json")));
        var wrong = new List<string>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            int[] own = [.. e.GetProperty("attributes").EnumerateArray().Select(v => v.GetInt32())];
            var row = Poe2Classes.Of(CharacterClass.Warrior) with { Strength = own[0], Dexterity = own[1], Intelligence = own[2] };
            int got = Poe2CharacterStats.For(row, e.GetProperty("level").GetInt32(),
                [.. e.GetProperty("modifiers").EnumerateObject().Select(m => (m.Name, 0u, m.Value.GetInt32()))]).Spirit;
            if (got != e.GetProperty("spirit").GetInt32()) wrong.Add($"{e.GetRawText()}: {got}");
        }
        Assert.True(doc.RootElement.GetArrayLength() > 100);
        Assert.True(wrong.Count == 0, $"{wrong.Count}:\n{string.Join("\n", wrong)}");
    }

    [Fact]
    public void A_stat_without_a_client_key_is_not_sent()
    {
        var sheet = Poe2CharacterStats.For(Poe2Classes.Of(CharacterClass.Warrior), 1,
            [("global_armour_evasion_energy_shield_+%", 0u, 5), ("damage_+%", 0x50u, 5)]);
        Assert.Equal([(0x50u, 5)], sheet.Extra);
    }
}
