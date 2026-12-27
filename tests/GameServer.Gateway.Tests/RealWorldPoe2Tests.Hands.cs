using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void Hand_combinations_use_stances_and_keep_weapon_grants_separate()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var clips = Poe2PlayerClips.Load(Path.Combine(stage, Poe2PlayerClips.DefaultPath));
        var bases = types.Values.Where(t => !t.Components.Contains("Transformed")).ToArray();
        var pairs = new Dictionary<string, int>();
        string[] melee = ["One Hand Mace", "One Hand Sword", "One Hand Axe", "Dagger"];
        foreach (string name in melee)
        {
            var both = bases.Where(t => t.ClassName == name).ToArray();
            Assert.NotEmpty(both);
            foreach (var left in both)
                foreach (var right in bases.Where(t => melee.Contains(t.ClassName)))
                {
                    if ((name == "Dagger") != (right.ClassName == "Dagger"))
                    {
                        Assert.False(Poe2Equipment.Together(left, right));
                        continue;
                    }
                    Assert.True(Poe2Equipment.Together(left, right));
                    string pair = name + "+" + right.ClassName;
                    pairs[pair] = pairs.GetValueOrDefault(pair) + 1;
                    Assert.True(Poe2Equipment.Fits(right, 3) && Poe2Equipment.Fits(right, 15));
                    Assert.Equal(name == "Dagger" ? "DaggerDagger" : "OneHandSwordOneHandSword",
                        clips.Stance(left.Stance, right.Stance));
                }
        }
        var rods = bases.Where(t => t.ClassName == "Sceptre").ToArray();
        foreach (string name in melee.Concat(["Wand", "Spear", "Flail"]))
        {
            var lefts = bases.Where(t => t.ClassName == name).ToArray();
            foreach (var left in lefts)
                foreach (var rod in rods)
                {
                    Assert.True(Poe2Equipment.Together(left, rod));
                    Assert.EndsWith("Sceptre", clips.Stance(left.Stance, rod.Stance));
                }
            pairs[name + "+Sceptre"] = lefts.Length * rods.Length;
        }
        output.WriteLine($"PAIRS {pairs.Values.Sum()} {string.Join(", ", pairs.Select(x => x.Key + "=" + x.Value))}");

        var row = Poe2Classes.Of(CharacterClass.Witch);
        var wand = bases.First(t => t.ClassName == "Wand" && t.Grants != null);
        var equipped = bases.Where(t => (t.ClassName is "Sceptre" or "Staff" or "Wand") && t.Grants != null).ToArray();
        var persistent = new List<string>();
        foreach (var type in equipped)
        {
            bool right = type.ClassName == "Sceptre";
            var grant = type.Grants!;
            var level = grant.Levels[0];
            var gem = gems.Gems.First(g => g.Effect.Id == grant.Id && g.At(1)?.EffectsPerLevelRow == level[1]);
            SavedItem[] worn = right
                ? [new(3, 0, 0, wand.Hash, 1), new(4, 0, 0, type.Hash, 1)]
                : [new(3, 0, 0, type.Hash, 1)];
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: row.Index,
                Skills: Poe2StartingSkills.For(row)), itemTypes: types, gemTable: gems, items: worn)
            { PlayerClips = clips, SendHandLooks = true };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            Assert.Equal(session.PlayerSkills.Count, session.PlayerSkills.Select(s => s.Id).Distinct().Count());
            var rec = Assert.Single(session.PlayerSkills, s => s.Id == (right ?
                Poe2StartingSkills.OffHandGrantedSkillId : Poe2StartingSkills.WeaponGrantedSkillId));
            Assert.Equal((uint)level[1], rec.EffectsPerLevelRow);
            Assert.Equal((uint)level[2], rec.StatSetsPerLevelRow);
            // Independently derive the record layout from the matching gem rows. A missing
            // minion count otherwise shifts every record following this one by a byte.
            var actual = new BlobWriter();
            ActorSkillsPoe2.WriteRecord(actual, rec);
            var sets = gem.At(1)!.StatSetRows;
            var expected = new BlobWriter().U32(rec.Id).U8(rec.Source).U8(0).U32((uint)level[1]);
            foreach (uint set in sets) expected.U8(0).U32(set);
            expected.Zeros(15);
            for (int i = 0; i < sets.Count; i++) expected.Stats(i == 0 ? rec.RecordStats : null);
            if (gem.Effect.Minion) expected.U8(0);
            expected.U8(0);
            Assert.Equal(expected.ToArray(), actual.ToArray());
            if (right) Assert.Contains(session.PlayerSkills, s => s.Id == Poe2StartingSkills.WeaponGrantedSkillId);
            if (gem.Is("Persistent") || gem.Effect.Is("Persistent"))
            {
                persistent.Add(grant.Id);
                Assert.True(rec.Spell is null, $"{grant.Id} became a projectile");
            }
        }
        output.WriteLine($"GRANTS {equipped.Length} persistent={persistent.Count}");
    }
}
