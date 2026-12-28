using System.Buffers.Binary;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>
/// The client's list of what the player's skills have out (InstanceGemsPoe2.ActorDeployed): the client looks an entry's
/// MinionType row up without a check, so one its table does not have ends it (live 2026-12-25, Living Lightning).
/// </summary>
public class SummonEntriesPoe2Tests(ITestOutputHelper output)
{
    static bool Ready => PresetWorldPoe2.Ready;
    static bool OurList => Poe2Build.Is100 && !Poe2Build.Is101;     // 1.0.1 gets main's list (MinionCountPoe2Tests)
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static readonly Lazy<(IReadOnlyDictionary<string, Poe2Monsters.Variety> Varieties, IReadOnlyList<Poe2Monsters.LevelStats> Levels)> Monsters = new(() =>
    {
        string? at = AppContext.BaseDirectory;
        while (at is not null && !File.Exists(Path.Combine(at, "data", "poe2", "monster-varieties.json"))) at = Path.GetDirectoryName(at);
        string dir = Path.Combine(at!, "data", "poe2");
        return (Poe2Monsters.Load(Path.Combine(dir, "monster-varieties.json")), Poe2Monsters.LoadLevels(Path.Combine(dir, "default-monster-stats.json")));
    });

    static Poe2Monster? Minion(string variety, byte level) =>
        Poe2Monsters.InArea([new(variety, null, null, 0, 0, 0)], Monsters.Value.Varieties, level, Monsters.Value.Levels, []).FirstOrDefault();

    static Poe2Gems.Gem Gem(string effect) => PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == effect);

    // A character of level 90 with these gems and their first one's weapon, before a pack and six corpses.
    static InstanceSessionPoe2 World(params SavedGem[] gems)
    {
        var first = PresetWorldPoe2.Gems.Gems.First(g => g.Hash == gems[0].TypeHash);
        var row = Poe2Classes.Of(CharacterClass.Witch);
        var starts = Enumerable.Range(0, 100).Select(l => (uint)(l * 1000)).ToList();
        var sheet = Poe2CharacterStats.For(row, 90, []);
        var player = new PlayerObjectPoe2(200, 200, Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
            Stats: sheet.Stats, ClassRow: row.Index, Experience: starts[89],
            Skills: [.. Poe2StartingSkills.For(row, null), .. InstanceGemsPoe2.Skills(PresetWorldPoe2.Gems, Poe2SavedGems.ToRows(PresetWorldPoe2.Gems, gems, out _),
                InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, null)))]);
        List<Poe2Monster> monsters = [.. Enumerable.Range(0, 12).Select(i => new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(206 + 3 * (i % 4), 196 + 4 * (i / 4), 10_000_000, MonsterObjectPoe2.BaseComponents)))];
        var s = new InstanceSessionPoe2(player, objectType: row.ObjectType, monsters: monsters, random: new Random(1), levelStarts: starts,
            itemTypes: PresetWorldPoe2.Items, savedGems: gems, gemTable: PresetWorldPoe2.Gems, minionAt: level => Minion(Poe2Monsters.UnearthMinion, level))
        { MinionOf = Minion, AilmentRandom = new Random(1), BonusSpirit = 1000, ChargeRandom = new Random(1), StunRandom = new Random(1) };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        if ((first.Weapons ?? []).Select(w => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == w && Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components))
                .OrderBy(t => t.DropLevel).ThenBy(t => t.Row).FirstOrDefault()?.Id).FirstOrDefault(id => id is not null) is { } weapon)
            s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.01, "on");
        var damage = typeof(InstanceSessionPoe2).GetMethod("DamageMonster", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (int i = 6; i < 12; i++)
            _ = ((IEnumerable<byte[]>)damage.Invoke(s, [i, 20_000_000, 0.02, .. damage.GetParameters().Skip(3).Select(p => p.DefaultValue)])!).Count();
        return s;
    }

    // The entries' MinionType rows in these messages.
    static IEnumerable<int> Rows(uint player, IEnumerable<byte[]> sent)
    {
        // The object's header (13 bytes), a length of one byte, then the component's update as far as the entries' count.
        byte[] none = InstanceGemsPoe2.ActorDeployed(player, []);
        int count = none.Length - 2;
        foreach (var m in sent.Where(m => m.Length > none.Length && m.AsSpan(0, 13).SequenceEqual(none.AsSpan(0, 13)) && m.AsSpan(14, count - 14).SequenceEqual(none.AsSpan(14, count - 14))))
            for (int k = 0; k < BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan(count)); k++)
                yield return BinaryPrimitives.ReadInt32LittleEndian(m.AsSpan(count + 2 + 20 * k + 10));
    }

    // Plays the first `skills` gems in turn, twice, and says what came out and which rows its entries named.
    static (HashSet<string> Out, List<int> Rows, InstanceSessionPoe2 Session, double Now) Play(int skills, params SavedGem[] gems)
    {
        var s = World(gems);
        var sent = new List<byte[]>();
        var summoned = new HashSet<string>();
        double t = 0.3;
        for (int use = 0; use < 2 * skills; use++)
        {
            uint skill = InstanceGemsPoe2.GemSkillId((byte)(use % skills));
            if (!s.ActivePersistent.Contains(skill)) sent.AddRange(s.Handle(PresetWorldPoe2.UseAt(skill, 6, 0), t));
            sent.AddRange(s.Handle(Release, t + 0.1));
            for (double end = t + 2; t < end; t += 1 / 30.0)
            {
                sent.AddRange(s.Tick(t));
                foreach (uint id in s.MinionIds) if (s.MinionVariety(id) is { } variety) summoned.Add(variety);
            }
        }
        return (summoned, [.. Rows(s.PlayerId, sent)], s, t);
    }

    static bool Known(int row) => row is >= 0 and < Poe2Gems.NoMinionType;

    [Fact]
    [Trait("Speed", "Slow")]
    public void No_entry_names_a_row_the_client_does_not_have()
    {
        if (!Ready || !OurList) return;
        var wrong = new List<string>();
        var without = new SortedSet<string>();
        var summoned = new HashSet<string>();
        void Look(string name, (HashSet<string> Out, List<int> Rows, InstanceSessionPoe2, double) played)
        {
            lock (wrong) summoned.UnionWith(played.Out);
            if (played.Rows.Where(r => !Known(r)).Distinct().ToList() is [_, ..] rows) lock (wrong) wrong.Add($"{name}: {string.Join(",", rows)}");
            if (played.Out.Count > 0 && played.Rows.Count == 0) lock (wrong) without.Add($"{name}: {string.Join(", ", played.Out)}");
        }
        uint fire = Gem("FireballPlayer").Hash, arrow = Gem("ElectrocutingArrowPlayer").Hash;
        Parallel.ForEach(PresetWorldPoe2.Gems.Gems.Where(g => PresetWorldPoe2.Items.TryGetValue(g.Id, out var item) && Item.CanSerialize(item.Components)).ToList(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 }, g =>
        {
            if (g.Kind == Poe2Gems.SupportKind) Look(g.Name, Play(1, new SavedGem(arrow, 10, 0), new SavedGem(g.Hash, 1, 0, 0)));
            else Look(g.Name, Play(2, new SavedGem(g.Hash, 10, 0), new SavedGem(fire, 10, 1)));
        });
        foreach (string line in without) output.WriteLine($"out without an entry: {line}");
        Assert.Contains(InstanceSessionPoe2.LivingLightningVariety, summoned);
        Assert.Contains(Poe2SkillKinds.RagingSpirit, summoned);
        Assert.Contains(Poe2SkillKinds.Of("RaiseZombiePlayer")!.Variety!, summoned);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void An_entry_goes_with_the_row_it_came_with_when_its_gem_is_gone()
    {
        if (!Ready || !OurList) return;
        var (summoned, rows, s, now) = Play(1, new SavedGem(Gem("RaiseZombiePlayer").Hash, 10, 0));
        Assert.NotEmpty(summoned);
        Assert.Equal([7], rows.Distinct());
        // The gem is gone, and then the minions' time runs out.
        var gems = (System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_gems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        gems.Clear();
        var sent = new List<byte[]>();
        for (double t = now; t < now + 60 && s.MinionIds.Count > 0; t += 0.1) sent.AddRange(s.Tick(t));
        Assert.Empty(s.MinionIds);
        var removed = Rows(s.PlayerId, sent).ToList();
        Assert.NotEmpty(removed);
        Assert.All(removed, r => Assert.Equal(7, r));
    }
}
