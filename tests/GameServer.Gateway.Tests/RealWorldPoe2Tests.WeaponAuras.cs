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
    public void WeaponAura_defences_and_speed_follow_only_the_active_set()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var row = Poe2Classes.Of(CharacterClass.Witch);
        var wand = types.Values.First(t => t.Grants?.Id == "WeaponGrantedChaosboltPlayer");
        var player = new PlayerObjectPoe2(200, 200, 100, ClassRow: row.Index, Skills: Poe2StartingSkills.For(row));
        string[] grants = ["DisciplinePlayer", "PurityOfFirePlayer", "PurityOfIcePlayer",
            "PurityOfLightningPlayer", "ImpurityPlayer", "TransiencePlayer"];
        foreach (string grant in grants)
        foreach (bool right in new[] { false, true })
        {
            var rod = types.Values.Single(t => t.Grants?.Id == grant);
            SavedItem[] worn = right
                ? [new(3, 0, 0, wand.Hash, 1), new(4, 0, 0, rod.Hash, 1), new(15, 0, 0, wand.Hash, 1)]
                : [new(3, 0, 0, rod.Hash, 1), new(15, 0, 0, wand.Hash, 1)];
            var s = new InstanceSessionPoe2(player, itemTypes: types, gemTable: gems, items: worn) { CombatRules = true };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            void Check(bool active, double time)
            {
                var sheet = s.Sheet;
                int es = active && grant == "DisciplinePlayer" ? 18 : 0;
                Assert.Equal(es, sheet.MaximumEnergyShield);
                Assert.Equal(es, s.PlayerEnergyShield);
                foreach (var (element, aura) in new[] { (Poe2DamageType.Fire, "PurityOfFirePlayer"),
                    (Poe2DamageType.Cold, "PurityOfIcePlayer"), (Poe2DamageType.Lightning, "PurityOfLightningPlayer"),
                    (Poe2DamageType.Chaos, "ImpurityPlayer") })
                {
                    int value = active && grant == aura ? element == Poe2DamageType.Chaos ? 10 : 22 : 0;
                    Assert.Equal(value, s.PlayerResistance(element, time));
                    uint key = Poe2Build.Stat(element switch
                    {
                        Poe2DamageType.Fire => 0x12cu, Poe2DamageType.Cold => 0x12bu,
                        Poe2DamageType.Lightning => 0x12du, _ => 0x12eu,
                    });
                    Assert.Equal(value, sheet.Stats.Where(s => s.Key == key).Sum(s => s.Value));
                }
                bool fast = active && grant == "TransiencePlayer";
                Assert.Equal(fast ? 8 : 0, sheet.Extra?.Where(k => k.Key == SkillCooldownPoe2.BaseCooldownSpeedStat).Sum(k => k.Value) ?? 0);
                if (right)
                {
                    var spell = Assert.Single(s.PlayerSkills, r => r.Id == Poe2StartingSkills.WeaponGrantedSkillId).Spell!;
                    int cast = wand.Grants!.CastMs;
                    Assert.Equal(fast ? (int)Math.Round(cast / 1.03) : cast, spell.AttackMs);
                }
            }
            Check(true, 0);
            for (int n = 1; n <= 4; n++)
            {
                s.Handle([0, 0xfe, 0, (byte)(n % 2)], n);
                Check(n % 2 == 0, n);
            }
        }
    }

    [LocalWorldFact]
    public void WeaponAura_presence_slows_or_applies_weakness_only_nearby_and_stops_on_swap()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var buffs = Poe2Buffs.Load(Path.Combine(stage, Poe2Buffs.DefaultPath));
        var wand = types.Values.First(t => t.Grants?.Id == "WeaponGrantedChaosboltPlayer");
        var row = Poe2Classes.Of(CharacterClass.Witch);
        Poe2Monster Target(int x) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(x, 200, 500, MonsterObjectPoe2.BaseComponents));
        var sources = types.Values.Where(t => t.Grants?.Id is "HeartOfIcePlayer" or "MalicePlayer").ToList();
        Assert.Equal(3, sources.Count);
        foreach (var source in sources)
        {
            SavedItem[] gear = source.ClassName == "Sceptre"
                ? [new(3, 0, 0, wand.Hash, 1), new(4, 0, 0, source.Hash, 1)]
                : [new(3, 0, 0, source.Hash, 1)];
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: row.Index,
                Skills: Poe2StartingSkills.For(row)), monsters: [Target(201), Target(400)],
                itemTypes: types, gemTable: gems, items: gear) { Buffs = buffs, CombatRules = true };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            s.Tick(0);
            bool Weak(int k) => s.BuffsOn(s.MonsterId(k)).Contains("critical_weakness");
            Assert.False(Weak(0));
            s.Tick(.69);
            Assert.False(Weak(0));
            s.Tick(.71);
            bool ice = source.Grants!.Id == "HeartOfIcePlayer";
            Assert.Equal(!ice, Weak(0));
            Assert.False(Weak(1));
            Assert.Equal(ice ? .187 : 0, s.MonsterChillSlow(0, .71), 5);
            Assert.Equal(0, s.MonsterChillSlow(1, .71));
            Assert.Equal(500, s.MonsterLife(0));
            s.Handle([0, 0xfe, 0, 1], 1);
            Assert.Equal(0, s.MonsterChillSlow(0, 1));
            s.Tick(2);
            Assert.Equal(!ice, Weak(0));
            s.Tick(4.8);
            Assert.False(Weak(0));
        }
    }

    [LocalWorldFact]
    public void WeaponGrant_utility_skills_consume_once_recover_over_time_and_cancel_before_release()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var row = Poe2Classes.Of(CharacterClass.Witch);
        const uint grant = Poe2StartingSkills.WeaponGrantedSkillId;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        Poe2Monster Target(int x, uint life, bool unique = false) =>
            new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents)
                { Rarity = unique ? MonsterRarity.Unique : MonsterRarity.Normal });
        InstanceSessionPoe2 Load(string effect, params Poe2Monster[] enemies)
        {
            var item = types.Values.Single(t => t.Grants?.Id == effect);
            var player = new PlayerObjectPoe2(200, 200, 100, ClassRow: row.Index, Skills: Poe2StartingSkills.For(row));
            var s = new InstanceSessionPoe2(player, itemTypes: types, gemTable: gems, items: [new(3, 0, 0, item.Hash, 1)],
                monsters: enemies) { CombatRules = true };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            s.Tick(0);
            // Leave room in both pools on this throwaway character.
            typeof(InstanceSessionPoe2).GetField("_playerLife", flags)!.SetValue(s, 2);
            typeof(InstanceSessionPoe2).GetField("_playerMana", flags)!.SetValue(s, 2);
            Assert.Null(s.WeaponSpell);
            return s;
        }
        byte[] use = Convert.FromHexString($"01A500{grant:X8}0400FF000000000100000000");
        byte[] Aim(InstanceSessionPoe2 s) => Convert.FromHexString($"01A500{grant:X8}0400FF08{s.MonsterId(0):X8}000000C9000000C8");
        var feast = Load("FeastOfFleshPlayer", Target(201, 0), Target(202, 0, true), Target(400, 0));
        var baseline = Load("FeastOfFleshPlayer", Target(201, 0));
        foreach (var s in new[] { feast, baseline })
        {
            Assert.NotEmpty(s.Handle(use, 0));
            if (s == baseline) s.Handle([0, 0xfe, 0, 1], .2);
            s.Tick(1.31);
            Assert.Equal(2, s.PlayerLife);
            s.Tick(2.81);
            Assert.Equal(s == feast ? 12 : 2, s.PlayerLife);
            s.Tick(4.31);
        }
        Assert.Equal(23, feast.PlayerLife);
        Assert.Equal(21, feast.PlayerMana - baseline.PlayerMana);
        feast.Handle(use, 5);
        feast.Tick(6.4);
        feast.Tick(10);
        Assert.Equal(23, feast.PlayerLife);
        var drain = Load("ManaDrainPlayer", Target(201, 500));
        Assert.NotEmpty(drain.Handle(Aim(drain), 0));
        drain.Handle(Convert.FromHexString("01AC00"), .1);
        drain.Tick(.86);
        Assert.InRange(drain.LeechLeft.Mana, 29.9, 30.0);
        drain.Tick(1.86);
        Assert.InRange(drain.LeechLeft.Mana, 29.0, 29.99);
        Assert.Equal(500, drain.MonsterLife(0));
        var wither = Load("WitherPlayer", Target(201, 500), Target(400, 500));
        int Stacks(int i, double now) => (int)typeof(InstanceSessionPoe2).GetMethod("WitheredStacks", flags)!
            .Invoke(wither, [i, now])!;
        Assert.NotEmpty(wither.Handle(Aim(wither), 0));
        for (int t = 1; t <= 66; t++) wither.Tick(t / 60.0);
        Assert.Equal(4, Stacks(0, 1.1));
        Assert.Equal(0, Stacks(1, 1.1));
        wither.Handle([0, 0xfe, 0, 1], 1.1);
        wither.Tick(1.5);
        Assert.Equal(4, Stacks(0, 1.5));
        Assert.Equal(0, Stacks(0, 3.2));
        Assert.Equal(500, wither.MonsterLife(0));
    }

    [LocalWorldFact]
    public void WeaponGrant_siphon_observes_rarity_and_firebolt_does_not_skip_a_close_target()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var gems = Poe2Gems.Load(Path.Combine(stage, "data/poe2/gems.json"));
        var clips = Poe2PlayerClips.Load(Path.Combine(stage, Poe2PlayerClips.DefaultPath));
        var row = Poe2Classes.Of(CharacterClass.Witch);
        const uint grant = Poe2StartingSkills.WeaponGrantedSkillId;
        InstanceSessionPoe2 Load(string effect, int x, MonsterRarity rarity)
        {
            var item = types.Values.First(t => t.Grants?.Id == effect);
            var enemy = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
                new MonsterObjectPoe2(x, 200, 500, MonsterObjectPoe2.BaseComponents) { Rarity = rarity });
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100, ClassRow: row.Index,
                Skills: Poe2StartingSkills.For(row)), monsters: [enemy], itemTypes: types, gemTable: gems,
                items: [new(3, 0, 0, item.Hash, 1)]) { CombatRules = true, PlayerClips = clips };
            s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
            return s;
        }
        byte[] Aim(InstanceSessionPoe2 s, int x) =>
            Convert.FromHexString($"01A500{grant:X8}0400FF08{s.MonsterId(0):X8}{x:X8}000000C8");
        foreach (var (rarity, cap) in new[] { (MonsterRarity.Normal, 150), (MonsterRarity.Magic, 100),
            (MonsterRarity.Rare, 50), (MonsterRarity.Unique, 25) })
        {
            var s = Load("PowerSiphonPlayer", 206, rarity);
            var life = (int[])typeof(InstanceSessionPoe2).GetField("_monsterLife",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
            life[0] = cap + 1;
            s.Handle(Aim(s, 206), 0);
            s.Tick(1);
            Assert.Equal(cap + 1, s.MonsterLife(0));
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 1));
            life[0] = cap;
            Assert.NotEmpty(s.Handle(Aim(s, 206), 2));
            s.Handle(Convert.FromHexString("01AC00"), 2.1);
            s.Tick(3);
            Assert.Equal(0, s.MonsterLife(0));
            Assert.Equal(1, s.Charges(ChargeTypePoe2.Power, 3));
        }
        foreach (int x in new[] { 203, 206, 212, 224 })
        {
            var s = Load("FireboltPlayer", x, MonsterRarity.Normal);
            Assert.NotEmpty(s.Handle(Aim(s, x), 0));
            s.Handle(Convert.FromHexString("01AC00"), .1);
            for (int t = 1; t <= 20; t++) s.Tick(.1 + t / 10d);
            Assert.True(s.MonsterLife(0) < 500, $"Firebolt missed at x={x}");
        }
    }

    [LocalWorldFact]
    public void Transformed_weapons_cannot_replace_real_gear_or_appear_in_preview()
    {
        using var manifest = OpenStage(out string stage);
        var types = Poe2Items.Load(Path.Combine(stage, "data/poe2/item-types.json"));
        var byHash = types.Values.ToDictionary(t => t.Hash);
        var blades = types.Values.Where(t => t.Components.Contains("Transformed")
            && t.ClassName is "One Hand Sword" or "Two Hand Sword").ToArray();
        Assert.Equal(2, blades.Length);
        var sword = types.Values.First(t => t.ClassName == "One Hand Sword" && !t.Components.Contains("Transformed"));
        foreach (var blade in blades)
        {
            foreach (byte slot in new byte[] { 2, 3, 14, 15 }) Assert.False(Poe2Equipment.Fits(blade, slot));
            Assert.False(Poe2Equipment.Together(sword, blade));
            Assert.False(Poe2Equipment.Together(blade, sword));
            Assert.Empty(Poe2Equipment.Preview([new(3, 0, 0, blade.Hash, 1)], byHash));
            var saves = new List<IReadOnlyList<SavedItem>>();
            SavedItem saved = new(15, 0, 0, blade.Hash, 1);
            IReadOnlyList<SavedItem> items = [new(3, 0, 0, sword.Hash, 1), saved];
            for (int n = 0; n < 2; n++)
            {
                var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100),
                    itemTypes: types, items: items, onItems: saves.Add);
                s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
                Assert.Empty(s.Worn[14]);
                var id = Assert.Single(s.Worn[2]).Id;
                saves.Clear();
                s.Handle(Convert.FromHexString($"00390000000003{id:X8}00000000FF0000"), 1);
                s.Handle(Convert.FromHexString("00380000000003000000000000000000FF0000"), 2);
                items = saves.Last();
                Assert.Equal(saved, Assert.Single(items, i => i.TypeHash == blade.Hash));
                Assert.Equal(3u, Assert.Single(items, i => i.TypeHash == sword.Hash).InventoryId);
            }
        }
    }
}
