using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// "build": the character becomes a preset (Data/Presets): level, flags, tree, gems, worn items and skill bar. "sheet" and "effects" read it.
internal sealed partial class SceneSetupPoe2
{
    static string Leaf(string path) => path[(path.LastIndexOf('/') + 1)..];

    // The name and types of a skill no socketed gem gives: its granted effect's, from the gem table where that has it.
    private (string Name, IReadOnlyList<string> Types) OwnSkill(GrantedSkillPoe2 skill)
    {
        if (it.HandSkillOf(skill.Id) is { } hand) return (hand.Effect.Effect.SkillName ?? "", hand.Effect.Effect.Types ?? []);
        string? effect = skill.Id == Poe2StartingSkills.DodgeRollId ? "DodgeRollPlayer" : it.PlayerEffectId(skill.Id);
        var own = effect is not null ? it._gemTable.Gems.FirstOrDefault(g => g.Effect.Id == effect)
            : skill.EffectsPerLevelRow != 0 ? it._gemTable.Gems.FirstOrDefault(g => g.Levels.Any(l => l.EffectsPerLevelRow == skill.EffectsPerLevelRow))
            : null;
        string? name = own?.Effect.SkillName is { Length: > 0 } shown ? shown
            : skill.Id == Poe2StartingSkills.WeaponGrantedSkillId ? it.MainHand?.Grants?.Name : null;
        return (name ?? effect ?? own?.Effect.Id ?? "", own?.Effect.Types ?? []);
    }

    static readonly Dictionary<string, byte> PresetRows = new(StringComparer.Ordinal)
    {
        ["weapon1"] = Poe2Equipment.Weapon1Row, ["offhand1"] = Poe2Equipment.Offhand1Row, ["weapon2"] = Poe2Equipment.Weapon2Row,
        ["offhand2"] = Poe2Equipment.Offhand2Row, ["weapon3"] = Poe2Equipment.Weapon3Row, ["offhand3"] = Poe2Equipment.Offhand3Row, ["helmet"] = Poe2Equipment.HelmRow, ["body"] = Poe2Equipment.BodyArmourRow,
        ["gloves"] = Poe2Equipment.GlovesRow, ["boots"] = Poe2Equipment.BootsRow, ["amulet"] = Poe2Equipment.AmuletRow,
        ["ring1"] = Poe2Equipment.Ring1Row, ["ring2"] = Poe2Equipment.Ring2Row, ["belt"] = Poe2Equipment.BeltRow,
    };

    private Answer Build(string json, string area, List<byte[]> sent)
    {
        Poe2BuildPreset preset;
        try { preset = Poe2BuildPreset.Parse(json); }
        catch (JsonException e) { return Fail($"build: {e.Message}"); }
        if (it._playerLife <= 0) return Fail("build: the player is dead (heal first)");
        if (!Enum.TryParse<CharacterClass>(preset.Class, true, out var @class) || Poe2Classes.Of(@class).Index != it._player.ClassRow)
            return Fail($"build: the preset is a {preset.Class}, this character is a {it.ClassRow.Class}");
        if (it._levelStarts.Count == 0) return Fail("build: no experience table");
        var problems = new List<string>();
        var pick = it._passiveTree.Ascendancies.FirstOrDefault(a => a.Name == preset.Ascendancy && a.Character == it._player.ClassRow && !a.Disabled);
        if (preset.Ascendancy is not null && pick is null) return Fail($"build: no ascendancy {preset.Ascendancy} for this class");

        foreach (string flag in preset.QuestFlags ?? [])
            if (it._quests.FlagRow(flag) is null) problems.Add($"no quest flag {flag}"); else it._questFlags.Add(flag);
        it._onQuestFlags?.Invoke([.. it._questFlags]);

        PresetPassives(preset, pick, problems);
        PresetGems(preset, problems);
        PresetItems(preset, problems);
        it.ForgetCombatStats();
        // The game disables these: a character that seems complete would fight without its weapon.
        problems.AddRange(Poe2Crafting.OverLimit([.. Poe2Equipment.Rows.Select(row => it.Equipment[row].Items.FirstOrDefault()?.Item).OfType<Item>()], it.CraftingData,
            hash => it._itemTypesByHash.GetValueOrDefault(hash)).Select(i => $"{it._itemTypesByHash[i.TypeHash].Name}: it gives nothing, the character wears more of its augment than allowed"));
        sent.AddRange(SetExperience(it._levelStarts[Math.Clamp(preset.Level, 1, Math.Min(it._levelStarts.Count, Progression.MaxLevel)) - 1]));

        it._slots.Clear();
        foreach (var (slot, name) in preset.Bar ?? new Dictionary<string, string>())
        {
            int gem = (preset.Skills ?? []).ToList().FindIndex(s => s.Gems.Count > 0 && s.Gems[0].Name == name);
            // A spirit gem's own entry only reserves: its bar place is the skill it grants. What a Command or a weapon gives has no gem in the preset.
            uint? granted = gem < 0 || preset.Skills![gem].GrantedBy != Poe2BuildPreset.WeaponAttack && it.GemOf(InstanceGemsPoe2.GemSkillId(PresetSlots(preset.Skills)[gem]))?.Gem.Is("HasReservation") == true ? SkillNamed(name) : null;
            if (!byte.TryParse(slot, out byte n) || n >= InstanceProtocolPoe2.SkillBarSlots || gem < 0 && granted is null) problems.Add($"skill bar {slot}: no skill {name}");
            else it._slots[n] = granted is { } own ? own : name == "Move" ? InstanceSessionPoe2.ClickMoveSkill : preset.Skills![gem].GrantedBy == Poe2BuildPreset.WeaponAttack
                ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(PresetSlots(preset.Skills)[gem]);
        }
        it._onSkillSlots?.Invoke([.. it._slots.Select(s => (int)((uint)s.Key << 24 | InstanceSessionPoe2.SavedSkillId(s.Value))).Order()]);

        if (it.PointsLeft() < 0) problems.Add($"{-it.PointsLeft()} more passive points spent than the character has");
        if (it.PointsLeft(it.Allocations()).WeaponSet is < 0 and var over) problems.Add($"{-over} more weapon set points spent than the character has");
        if (it.AscendancyPointsTotal() < it._passiveTree.Spend(it.Allocations()).Ascendancy) problems.Add("more ascendancy points spent than the character has");
        var loose = it.Unconnected(it.Allocations());
        // Worn, but of no use: its requirements are not met, or it holds more of a limited augment than a character can have.
        foreach (byte row in it.UnmetRows().Order()) problems.Add($"{it.WornType(row)?.Name} in {PresetRows.FirstOrDefault(r => r.Value == row).Key}: gives nothing");
        if (loose.Count > 0) problems.Add($"nodes not connected: {string.Join(", ", loose.Order())}");
        var travel = Travel(area.Length > 0 ? area : it._area?.Id ?? "", 0, sent);
        return new(travel.Ok, $"{preset.Name}: level {preset.Level} {preset.Ascendancy ?? preset.Class}, {it._passives.Count} nodes, {it._gems.Count} skills, "
            + $"{(preset.Items ?? []).Count} items, {travel.Text}{(problems.Count > 0 ? $"; {problems.Count} problems: {string.Join("; ", problems)}" : "")}", problems);
    }

    private void PresetPassives(Poe2BuildPreset preset, Poe2PassiveTree.Ascendancy? pick, List<string> problems)
    {
        it._passives.Clear();
        it._passiveSets.Clear();
        it._ascendancyClass = (byte)Math.Clamp(pick?.ClassNo ?? 0, 0, 7);
        foreach (var node in preset.Nodes ?? [])
        {
            if (node.Id is < Poe2Passives.FirstGraphId or > ushort.MaxValue || it._passiveNodes.Find((ushort)node.Id) is not { } skill)
            {
                problems.Add($"no passive node {node.Id} {node.Name}");
                continue;
            }
            ushort choice = (ushort)node.Choice;
            if (node.Attribute is { } attribute)
            {
                string stat = attribute switch { "str" => "strength", "dex" => "dexterity", _ => "intelligence" };
                choice = (skill.Choices ?? []).FirstOrDefault(c => it._passiveNodes.Find(c)?.Stats is [var only] && only.Id.EndsWith(stat, StringComparison.Ordinal));
                if (choice == 0) problems.Add($"node {node.Id}: no choice of {attribute}");
            }
            else if (skill.Choices is { Count: > 0 } choices && !choices.Contains(choice)) problems.Add($"node {node.Id} {node.Name}: none of its options is chosen");
            it._passives[(ushort)node.Id] = choice;
            if (node.WeaponSet is 1 or 2) it._passiveSets[(ushort)node.Id] = (byte)node.WeaponSet;
            else if (node.WeaponSet != 0) problems.Add($"node {node.Id} {node.Name}: no weapon set {node.WeaponSet}");
        }
        it._onPassives?.Invoke(it.SavedPassives());
    }

    // Gems whose supports also support the skill they trigger (the Mirage's spawn, Wind Dancer's Gale Force): gems.json has the
    // main effect's types only, so a support that does not fit those is the triggered skill's.
    static readonly HashSet<string> TriggersAnother = ["MetaMirageDeadeyePlayer", "MetaMirageArcherPlayer", "WindDancerPlayer"];

    // The slot of each skill: its place in the list without those that passive nodes grant, which take the next of the granted gems'.
    private static byte[] PresetSlots(IReadOnlyList<Poe2BuildPreset.PresetSkill> skills)
    {
        byte granted = InstanceGemsPoe2.FirstAscendancySlot, own = 0;
        return [.. skills.Select(s => s.GrantedBy?.StartsWith(Poe2BuildPreset.PassiveNode, StringComparison.Ordinal) == true ? granted++ : own++)];
    }

    private void PresetGems(Poe2BuildPreset preset, List<string> problems)
    {
        it.OwnKept();
        it._gems.Clear();
        it._supports.Clear();
        it._gemItems.Clear();
        it._keptFromSets.Clear();
        foreach (var entry in it._skillSlots.Items.ToList()) it._skillSlots.Remove(entry.Id);
        foreach (var entry in it._ascendancySkills.Items.ToList()) it._ascendancySkills.Remove(entry.Id);
        var made = new List<SavedGem>();
        void Make(Poe2Gems.Gem gem, Poe2BuildPreset.PresetGem g, byte slot, int? socket, int sockets = 0) =>
            made.Add(new(gem.Hash, g.Level, slot, socket, new(it._skillSlots.InventoryId, slot, 0, gem.Hash, 1, GemExperience: gem.ItemExperience(g.Level),
                Craft: new((byte)Math.Clamp(g.Quality, 0, Poe2Gems.MaximumQuality), GemSockets: (byte)sockets))));
        var skills = preset.Skills ?? [];
        var slots = PresetSlots(skills);
        for (int n = 0; n < skills.Count; n++)
        {
            byte slot = slots[n];
            Poe2Gems.Gem? Gem(Poe2BuildPreset.PresetGem g)
            {
                var found = it._gemTable.Gems.FirstOrDefault(x => x.Id == g.Gem);
                if (found is null) problems.Add($"no gem {g.Name}");
                return found;
            }
            // The weapon grants its own attack (Poe2StartingSkills): it takes none of the slots.
            if (skills[n].GrantedBy == Poe2BuildPreset.WeaponAttack) continue;
            if (slot >= it.OpenSkillSlots && !InstanceSessionPoe2.IsGranted(slot) || slot >= InstanceGemsPoe2.GemSlotCount) { problems.Add($"no slot left for {skills[n].Gems[0].Name}"); continue; }
            if (skills[n].Gems.FirstOrDefault() is not { } main || Gem(main) is not { } skill) continue;
            var sockets = new SortedList<int, (Poe2Gems.Gem Gem, int Level)>();
            foreach (var g in skills[n].Gems.Skip(1))
            {
                if (Gem(g) is not { } socketed) continue;
                if (sockets.Count >= InstanceGemsPoe2.MaximumSupportSockets) { problems.Add($"{main.Name}: no socket left for {g.Name}"); continue; }
                Make(socketed, g, slot, sockets.Count);
                sockets[sockets.Count] = (socketed, g.Level);
            }
            // Bit n is weapon set n + 1 (InstanceProtocolPoe2.SkillList).
            if (skills[n].WeaponSets is { } sets)
                it._keptFromSets[InstanceGemsPoe2.GemSkillId(slot)] = (byte)(InstanceProtocolPoe2.AllWeaponSets & ~sets.Where(s => s is >= 1 and <= 3).Sum(s => 1 << s - 1));
            Make(skill, main, slot, null, Math.Max(sockets.Count, InstanceGemsPoe2.SupportSocketCount));
            // A meta gem's supports support the meta gem or the skill in it.
            (Poe2Gems.Gem Gem, int Level)[] supports = [.. sockets.Values.Where(s => s.Gem.Kind == Poe2Gems.SupportKind)];
            var fitting = sockets.Values.Where(s => s.Gem.Kind != Poe2Gems.SupportKind).Select(s => s.Gem).Prepend(skill)
                .SelectMany(g => SupportsPoe2.Taken(g, supports)).Select(c => c.Gem.Row).ToHashSet();
            foreach (var s in supports)
                if (!fitting.Contains(s.Gem.Row) && !TriggersAnother.Contains(skill.Effect.Id)) problems.Add($"{skill.Name}: {s.Gem.Name} does not support it");
        }
        it.LoadGems(Poe2SavedGems.ToRows(it._gemTable, made, out _), made);
        it.SyncGrantedGems();
        it._onGems?.Invoke(it.GemsToSave());
        it.SaveSwitches();
    }

    private void PresetItems(Poe2BuildPreset preset, List<string> problems)
    {
        // What of it was the character's own is in the bag already (StowWorn).
        foreach (var inventory in it.Equipment.Values.Append(it._flasks).Append(it._treeJewels))
            foreach (var worn in inventory.Items.ToList()) inventory.Remove(worn.Id);
        // The belt before the charms (its charm slots), the bow before its quiver. A piece whose requirements are not met yet
        // waits for the attributes of the others.
        var waiting = new List<(string Called, byte Row, Poe2Items.ItemType Type, Item Made)>();
        bool Wear(byte row, Poe2Items.ItemType type, Item made)
        {
            it.ForgetCombatStats();
            return it.CanWear(made, type, row) && it.Equipment[row].Restore(made, type.Width, type.Height, 0, 0) is not null;
        }
        void WearWaiting() { while (waiting.RemoveAll(w => Wear(w.Row, w.Type, w.Made)) > 0) { } }
        foreach (var item in (preset.Items ?? []).OrderBy(i => i.Slot.StartsWith("charm", StringComparison.Ordinal) ? 2 : i.Slot.StartsWith("offhand", StringComparison.Ordinal) ? 1 : 0))
        {
            string called = $"{item.Slot} {item.Name}".TrimEnd();
            if (it._itemTypes.GetValueOrDefault(item.Base) is not { } type) { problems.Add($"{called}: no base {item.Base}"); continue; }
            var saved = PresetItem(item, type, called, problems);
            var made = it.Restored(type, saved);
            if (PresetRows.TryGetValue(item.Slot, out byte row))
            {
                if (!Wear(row, type, made)) waiting.Add((called, row, type, made));
                WearWaiting();
                continue;
            }
            if (item.Slot.StartsWith(Poe2BuildPreset.JewelSlot, StringComparison.Ordinal))
            {
                int at = int.TryParse(item.Slot.AsSpan(Poe2BuildPreset.JewelSlot.Length), out int node) ? it._passiveTree.Jewels.Slots.ToList().FindIndex(s => s.Node == node) : -1;
                if (at < 0 || !it.TreeSocketTakes(made, (uint)at, preset.Level) || it._treeJewels.Restore(made, 1, 1, (byte)at, 0) is null) problems.Add($"{called}: that socket does not take it");
                continue;
            }
            int cell = item.Slot switch { "flask1" => 0, "flask2" => 1, "charm1" => 2, "charm2" => 3, "charm3" => 4, _ => -1 };
            if (cell < 0 || !it.FlaskBarAccepts(type, (uint)cell, 0) || type.Flask is not { } flask
                || it._flasks.Restore(made with { Charges = flask.MaxCharges }, type.Width, type.Height, (byte)cell, 0) is null)
                problems.Add($"{called}: no such cell on the flask bar");
        }
        problems.AddRange(waiting.Select(w => $"{w.Called}: cannot be worn there"));
        it.ItemsChanged();
    }

    private SavedItem PresetItem(Poe2BuildPreset.PresetItem item, Poe2Items.ItemType type, string called, List<string> problems)
    {
        var mods = item.Mods ?? [];
        SavedMod[] Of(string section) => [.. mods.Where(m => m.Section == section).OrderByDescending(m => m.Fractured).Select(m => new SavedMod(m.Hash, m.Values))];
        foreach (var m in mods)
        {
            bool fits = item.Rarity == "unique" && item.Name is { } own && Poe2Uniques.Current.ByName(own)?.Word is uint its && Poe2Uniques.Current.Owns(its, new(ModSection.Explicit, m.Hash, m.Values)) ? true
                : m.Section == "implicit" ? Poe2Items.ImplicitFits(type, new(ModSection.Implicit, m.Hash, m.Values))
                : it._modTable.Fits(new(ModSection.Explicit, m.Hash, m.Values));
            if (!fits) problems.Add($"{called}: the server does not know the mod \"{m.Text ?? m.Id}\"");
        }
        uint Socket(Poe2BuildPreset.PresetSocket s)
        {
            if (it._itemTypes.GetValueOrDefault(s.Base) is { } rune) return rune.Hash;
            problems.Add($"{called}: no rune {s.Name ?? s.Base}");
            return 0;
        }
        return new(0, 0, 0, type.Hash, 1, (byte)Math.Clamp(item.ItemLevel, 1, 100),
            item.Rarity switch { "magic" => (byte)ItemRarity.Magic, "rare" => (byte)ItemRarity.Rare, "unique" => (byte)ItemRarity.Unique, _ => (byte)0 },
            Mods: Of("explicit"), Implicits: Of("implicit"), Name: item.Rarity == "unique" && item.Name is { } unique && Poe2Uniques.Current.ByName(unique)?.Word is uint word ? [word] : PresetName(item.Name),
            Craft: new((byte)Math.Clamp(item.Quality, 0, byte.MaxValue), item.Corrupted, (byte)mods.Count(m => m is { Section: "explicit", Fractured: true }),
                Enchants: Of("enchant"), Sockets: [.. (item.Sockets ?? []).Select(Socket)], QualityType: item.QualityType));
    }

    // A rare item's two name words ("Storm Knot"), or the table's nearest nothing: an item may go without a name.
    private IReadOnlyList<uint>? PresetName(string? name)
    {
        if (name?.Split(' ', 2) is not [var first, var second]) return null;
        uint? Word(string text, int list) => it._modTable.Words.FirstOrDefault(w => w.List == list && w.Text.Trim() == text)?.Hash;
        return Word(first, Poe2ModTable.FirstWords) is uint a && Word(second, Poe2ModTable.SecondWords) is uint b ? [a, b] : null;
    }

    // The character's skill of this name, as the bot's state names it; the one that is used by hand before the one that reserves.
    private uint? SkillNamed(string name) => (it._player.Skills ?? []).Select(k => (k.Id, Named: it.GemOf(k.Id) is { } g
            ? (Name: g.Gem.Name.Contains('{') ? g.Gem.Effect.Id : g.Gem.Name, Types: (IReadOnlyList<string>)(g.Gem.Effect.Types ?? [])) : OwnSkill(k)))
        .Where(k => k.Named.Name == name && !k.Named.Types.Contains("HasReservation")).Select(k => (uint?)k.Id).FirstOrDefault()
        // Their records come with the next session: a Command, and the skill a worn weapon grants.
        ?? it.SecondSkills().Where(h => h.Effect.Effect.Id == name).Select(h => (uint?)h.Id).FirstOrDefault()
        ?? (new[] { it.MainHand, it.WornType(Poe2Equipment.MainRow(0)), it.WornType(Poe2Equipment.MainRow(1)) }.Any(w => w?.Grants is { } grants
            && (grants.Name == name || it._gemTable.Gems.Any(g => g.Effect.Id == grants.Id && g.Effect.SkillName == name))) ? Poe2StartingSkills.WeaponGrantedSkillId : null);

    // An attack gem's hit by stat set and type, as WithPlayerDamage gives it: "LightningArrowPlayer": "Physical 10-20, ...".
    internal Dictionary<string, string>? SheetDamage(uint skillId, AttackPoe2? weapon, double now)
    {
        if (weapon is null || it.GemAttackOf(skillId) is not { } g) return null;
        var use = it.WithPlayerDamage(new InstanceSessionPoe2.AttackUse(skillId, g.Gem, g.Combat, weapon, it.GemModifiers(skillId), false), now);
        return Enumerable.Range(0, use.Count).Where(k => use.TypedOf(k) is not null).ToDictionary(use.Id, k => string.Join(", ", DamagePoe2.Types
            .Where(t => use.TypedOf(k)!.Maximum[t] > 0).Select(t => $"{t} {use.TypedOf(k)!.Minimum[t]:0}-{use.TypedOf(k)!.Maximum[t]:0}")));
    }

    // What the character's skills have in the world now: kind, where, on which object, the seconds left (null: until it is
    // taken away) and what is left of its count (a rod's chains, a tornado's arrows, a buff's stacks).
    private List<object> Effects(double now)
    {
        var list = new List<object>();
        void Add(string kind, uint on, (int X, int Y) at, double until, int left, (int X, int Y)? end = null) => list.Add(new
        {
            kind, on, x = at.X, y = at.Y, seconds = double.IsInfinity(until) ? (double?)null : Math.Round(until - now, 2), left, endX = end?.X, endY = end?.Y,
        });
        foreach (var r in it._rods) Add("rod", r.Id, r.Cell, r.Until, r.ChainsLeft);
        if (it._mirage is { } mirage) Add("mirage", mirage.Id, mirage.Cell, mirage.Until, mirage.Shots);
        foreach (var t in it._tornados) Add("tornado", t.Id, t.Cell, t.Until, t.HitsLeft);
        foreach (var storm in it._spellStorms) Add(it.GemOf(storm.SkillId)?.Gem.Effect.Id ?? "storm", 0, storm.Centre(now), double.PositiveInfinity, 0);
        // A fissure of Entangle: from where to where it grows, the time its last piece has left; 1 if it has become overgrown.
        foreach (var f in it._vineFissures.Where(f => f.Pieces.Count > 0)) Add(it.GemOf(f.Skill)?.Gem.Effect.Id ?? "fissure", f.Index, f.Pieces[0].From, now + f.Pieces.Max(p => p.Left), f.Overgrew ? 1 : 0, f.Pieces[^1].To);
        foreach (var f in it._forests) Add(InstanceSessionPoe2.ThrashingVinesEffect, 0, f.Centre, double.PositiveInfinity, 0);
        foreach (var r in it._fireRunes) if (now >= r.From) Add("fire_rune", 0, r.At, r.Until, 0);
        foreach (var s in it._sigils) Add("sigil", s.Id, s.Cell, s.Until, s.Stage);
        foreach (var r in it._remnants) Add($"remnant_{r.Look.Kind}", 0, r.Cell, r.Until, 0);
        foreach (var p in it._pillars) if (p.Until > now) Add("pillar", it.PlayerId, p.At, p.Until, 1);
        // Counts of the player, no effects: what a rotation goes by and the client shows in its own places.
        var here = it.Walk.Cell(now);
        void Count(string kind, int left) { if (left > 0) Add(kind, it.PlayerId, here, double.PositiveInfinity, left); }
        Count("rage", it._rage);
        Count("empowered_attacks", it._empowered);
        if (new[] { Poe2Equipment.MainRow(1), Poe2Equipment.OffRow(1) }.Any(row => it.Equipment[row].Items.Any())) Count("weapon_set", it._weaponSet + 1);
        foreach (var (skill, way) in it._movedSince) Count("cells_to_move:" + it.GemOf(skill)?.Gem.Name, (int)Math.Ceiling(way.Least - (it.MovedBy(now) - way.From)));
        for (int i = 0; i < it._monsters.Count; i++)
            if (it._monsterLife[i] > 0)
            {
                foreach (var d in it.DebuffsOn(i, now)) Add(d.EffectId, it.MonsterId(i), it.MonsterCell(i, now), d.Until, 0);
                // What the player sees as the shine of a primed enemy and as its lying down.
                if (it.MonsterHeavyStunned(i, now)) Add("heavy_stunned", it.MonsterId(i), it.MonsterCell(i, now), double.PositiveInfinity, 1);
                else if (it.MonsterPrimedForStun(i)) Add("primed_for_stun", it.MonsterId(i), it.MonsterCell(i, now), double.PositiveInfinity, 1);
            }
        foreach (var ((on, row), b) in it._buffs)
            if (b.Ends > now && (on == it.PlayerId || it.MonsterSlot(on) is int m && it._monsterLife[m] > 0))
                Add(it.Buffs.FindRow(row)?.Id ?? it._unknownBuffs.FirstOrDefault(u => u.Value == row).Key ?? row.ToString(), on, on == it.PlayerId ? it.Walk.Cell(now) : it.MonsterCell(it.MonsterSlot(on)!.Value, now), b.Ends, b.Stacks);
        return list;
    }

    // The character sheet as the server's own rules see it, to compare a preset with the tool it came from.
    private object Sheet(double now)
    {
        var sheet = it.CurrentSheet();
        var stats = it.CombatStatsLocked(now);
        return new
        {
            level = it._level, sheet.Strength, sheet.Dexterity, sheet.Intelligence, life = it._maximumLife, mana = it._maximumMana,
            energyShield = it._maximumEnergyShield, armour = it.PlayerArmour(now), evasion = it.PlayerEvasion(now),
            resistances = new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos }
                .ToDictionary(t => t.ToString(), t => it.PlayerResistanceLocked(t, now)),
            movementPercent = sheet.MovementPercent, walkSpeed = it.Walk.Speed, spirit = it.SpiritMaximumUnlocked(), accuracy = it.PlayerAccuracy(now),
            criticalBonus = it.PlayerAttackCriticalBonus(now),
            skills = (it._player.Skills ?? []).Select(s => (Skill: s, Gem: it.GemOf(s.Id), Attack: AttackPoe2.Of(s))).Where(s => s.Gem is not null)
                .Select(s => new
                {
                    name = s.Gem!.Value.Gem.Name, level = s.Gem.Value.Level, mana = it.GemCombat(s.Skill.Id)?.Mana ?? 0,
                    supports = SupportsPoe2.Compatible(s.Gem.Value.Gem, it.SupportsOf(s.Gem.Value.Slot)).Select(x => x.Gem.Name).ToList(),
                    attackMs = s.Attack?.AttackMs, usesPerSecond = s.Attack is { } a ? Math.Round(1 / it.PlayerAttackClock(s.Skill.Id, a, it.GemCombat(s.Skill.Id)).Seconds, 3) : (double?)null, damage = SheetDamage(s.Skill.Id, s.Attack, now),
                    projectiles = s.Attack is null ? (int?)null : it.AttackProjectileCount(s.Skill.Id, 1, it.UpcomingSequence(it.PlayerId)),
                    criticalChance = Math.Round(it.PlayerAttackCriticalChance(s.Skill.Id, now), 2),
                }).ToList(),
            // As the save has them: to compare two logins.
            gems = it.GemsToSave(),
            gear = it.Equipment.Values.Append(it._flasks).SelectMany(i => i.Items.Select(e => it.Saved(i.InventoryId, e))).ToList(),
            stats = stats.Where(s => s.Value != 0).OrderBy(s => s.Key, StringComparer.Ordinal).ToDictionary(s => s.Key, s => s.Value),
        };
    }
}
