using System.Globalization;
using System.Runtime.CompilerServices;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Sets a scene for a test: gems, worn items, levels, places. It is in the test project alone and changes a session through its
/// internal members; the server has no such commands.</summary>
internal static class SceneSetup
{
    static readonly ConditionalWeakTable<InstanceSessionPoe2, SceneSetupPoe2> Of = [];

    /// <summary>Where the player is while it walks up to something it clicked, or its walk's estimate; moves nothing on.</summary>
    public static (int X, int Y) CellOnTheWay(InstanceSessionPoe2 session, double now) =>
        session._talk?.Way is { Walks: true } way ? session.WayCell(way, now) : session.Walk.Peek(now).Cell;

    /// <summary>For a scene wider than the player's sight: from now on every monster is there, however far it stands (InstanceSessionPoe2.Sight.cs).</summary>
    public static void SeesAll(InstanceSessionPoe2 session, double now)
    {
        session.SightRange = false;
        for (int i = 0; i < session._monsters.Count; i++) if (session.OutOfSight(i)) session.PlaceMonster(i, session.MonsterCell(i, now), now);
    }

    /// <summary>Puts a second talisman in weapon set II and chooses its form (0 bear, 1 wolf, 2 wyvern): a talisman takes only its own.</summary>
    public static void SecondTalisman(InstanceSessionPoe2 session, byte form, double at)
    {
        var type = PresetWorldPoe2.Items["Metadata/Items/Weapons/TwoHandWeapons/Talismans/Talisman1"];
        var sent = new List<byte[]>();
        Xunit.Assert.True(PutOn(session, Poe2Items.Create(type), type, Poe2Equipment.Weapon2Row, sent));
        Dressed(session, sent);
        session.Handle([0x03, 0x23, 0x00, 1, form], at);
    }

    /// <summary>Puts one item on, whatever the character's level and attributes; false when it is not for that place.</summary>
    public static bool PutOn(InstanceSessionPoe2 session, Item item, Poe2Items.ItemType type, byte row, List<byte[]> sent) => For(session).PutOn(item, type, row, sent);
    public static void Undress(InstanceSessionPoe2 session, double now, List<byte[]> sent) => For(session).Undress(now, sent);
    /// <summary>After the last change of what is worn.</summary>
    public static void Dressed(InstanceSessionPoe2 session, List<byte[]> sent) => For(session).Dressed(sent);

    /// <summary>An attack gem's hit by stat set and type, as the server works it out.</summary>
    public static Dictionary<string, string>? SheetDamage(InstanceSessionPoe2 session, uint skillId, AttackPoe2? weapon, double now) => For(session).SheetDamage(skillId, weapon, now);

    /// <summary>The milliseconds until a gem's skill can be used again.</summary>
    public static int ReadyInMs(InstanceSessionPoe2 s, string gem, double now)
    {
        uint id = s._player.Skills!.First(k => s.GemOf(k.Id)?.Gem.Name == gem).Id;
        double ready;
        if (s.SkillKind(id) is { Info.Kind: Poe2SkillKinds.Kind.Warcry } cry)
        {
            var cooldown = s.WarcryCooldown(id, cry.Gem, cry.Combat);
            ready = s.WarcryReady(id, cry.Gem, cooldown, now, out _) ? 0 : s._skillCooldowns.PeekReadyIn(id, cooldown, now);
        }
        else ready = s.AttackCast(id, now) is { } cast ? s._skillCooldowns.PeekReadyIn(cast.SkillId, s.CooldownOf(cast), now) : 0;
        return (int)Math.Ceiling(ready * 1000);
    }

    /// <summary>The flasks and charms from the left: their charges and what a use takes.</summary>
    public static List<(string Kind, int Charges, int PerUse)> Flasks(InstanceSessionPoe2 s) => [.. s._flasks.Items.OrderBy(e => e.X).Select(e =>
    {
        var type = s._itemTypesByHash[e.Item.TypeHash];
        var use = Poe2FlaskRules.UseOf(type.Flask!, e.Item.Quality, s.LocalFlaskStats(e.Item, type), s.PlayerStatBag(), s.PlayerOnLowLife, s.PlayerOnLowMana);
        return (Poe2FlaskRules.KindOf(type.Flask!).ToString(), (int)e.Item.Charges, (int)use.PerUse);
    })];

    static SceneSetupPoe2 For(InstanceSessionPoe2 session) => Of.GetValue(session, s => new(s));

    /// <summary>Runs one step of the setup at <paramref name="now"/> and returns its answer with the messages it made.</summary>
    public static (SceneSetupPoe2.Answer Result, IReadOnlyList<byte[]> Sent) Arrange(this InstanceSessionPoe2 session, string what, double now, params string[] args)
    {
        var sent = new List<byte[]>();
        return (For(session).Do(what, args, session.GameTime(now), sent), sent);
    }
}

internal sealed partial class SceneSetupPoe2(InstanceSessionPoe2 it)
{
    public sealed record Answer(bool Ok, string Text, object? Data = null);

    static Answer Fail(string text) => new(false, text);

    // What the character had before the first "gems" and "wear", for "restore".
    private (IReadOnlyList<SavedGem> Gems, Dictionary<byte, uint> Bar)? _gemsBefore;
    private IReadOnlyList<SavedItem>? _wornBefore;

    /// <summary>More than any skill of a test costs, and more than any blow of one takes.</summary>
    public const int Plenty = 100_000_000;

    public Answer Do(string what, string[] args, double now, List<byte[]> sent)
    {
        string Arg(int i) => i < args.Length ? args[i].Trim() : "";
        int Number(int i) => int.Parse(Arg(i), NumberStyles.Integer, CultureInfo.InvariantCulture);
        if (what is "sheet" or "effects" or "active") return what switch { "sheet" => new(true, what, Sheet(now)), "effects" => new(true, what, (List<object>)[.. EffectsNow(now), .. Grounds(now)]), _ => Active() };
        if (!it.InWorld) return Fail("the player is not in the world yet");
        switch (what)
        {
            // A pool that does not run dry: the skills pay their costs as in play.
            case "mana":
                // Skills cost no mana, and the pool keeps its real size: many tests look at a share of it.
                if (Arg(0) == "on") (it._playerMana, it.BonusPlayerStats["base_mana_cost_-%"]) = (it._maximumMana, 100);
                else it.BonusPlayerStats.Remove("base_mana_cost_-%");
                it.ForgetCombatStats();
                return new(true, what);
            case "life":
                it._playerLife = Arg(0) == "on" ? Plenty : Math.Min(it._playerLife, it.LifeKept());
                return new(true, what);
            case "heal": return Heal(now, sent);
            case "level":
                sent.AddRange(SetExperience(it._levelStarts[Number(0) - 1]));
                return new(true, $"level {it._level}");
            case "experience":
                sent.AddRange(SetExperience((uint)Number(0)));
                return new(true, $"level {it._level}");
            case "gold":
                it._gold = (uint)Math.Clamp(it._gold + Number(0), 0, uint.MaxValue);
                sent.Add(it.GoldMessage());
                it.ProgressChanged();
                return new(true, $"gold {it._gold}");
            case "item": return GiveItem(Arg(0), args.Length > 1 ? Number(1) : 1, Math.Clamp(it.AreaLevel, 1, 100), sent);
            case "unique": return GiveUnique(Arg(0), Math.Clamp(it.AreaLevel, 1, 100), sent);
            case "killall": return KillAll(args.Length > 0 ? Number(0) : 0, args.Length > 1 ? it.MonsterSlot(uint.Parse(Arg(1), CultureInfo.InvariantCulture)) : null, now, sent);
            case "tp": return Teleport(args, now, sent);
            case "build": return Build(Arg(0), Arg(1), sent);
            case "flag": return Flag(Arg(0), Arg(1), sent);
            case "gems": return Gems(args, now, sent);
            case "wear": return Wear(string.Join(' ', args).Trim(), now, sent);
            default: return DoState(what, args, now, sent) ?? throw new ArgumentException($"no step {what}");
        }
    }

    public const int TeleportSearchCells = 12;

    // The item type a name means: its Id, else its name, else the only type whose name or Id holds the text.
    private Poe2Items.ItemType? ItemType(string text, out string? why)
    {
        why = null;
        if (text.Length == 0) { why = "name an item"; return null; }
        if (it._itemTypes.TryGetValue(text, out var byId)) return byId;
        var named = it._itemTypes.Values.Where(t => string.Equals(t.Name, text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count > 0) return named[0];
        var holding = it._itemTypes.Values.Where(t => Match(t.Name, t.Id, text)).Take(6).ToList();
        if (holding.Count == 1) return holding[0];
        why = holding.Count == 0 ? $"no item type like \"{text}\""
            : $"\"{text}\" is several item types: {string.Join(", ", holding.Take(5).Select(t => t.Name))}{(holding.Count > 5 ? ", ..." : "")}";
        return null;
    }

    static bool Match(string? name, string id, string query) =>
        query.Length == 0 || name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
        || id.Contains(query, StringComparison.OrdinalIgnoreCase);

    // Full life, mana and energy shield. A dead player comes back where it lies: the death screen hidden, then life from
    // 0, which runs the client's revive (as Resurrect, without its walk to the checkpoint and the monsters' reset).
    private Answer Heal(double now, List<byte[]> sent)
    {
        bool dead = it._playerLife <= 0;
        if (dead) sent.Add(InstanceCombatPoe2.DeathScreen(InstanceCombatPoe2.HideDeathScreen));
        (it._playerLife, it._playerMana, it._playerEnergyShield, it._shieldOwed) = (it.LifeKept(), it._maximumMana, it._maximumEnergyShield, 0);
        sent.Add(InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._playerLife));
        if (it._maximumEnergyShield > 0) sent.Add(InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool));
        sent.Add(InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._playerMana, InstanceCombatPoe2.ManaPool));
        sent.AddRange(it.FillWard());
        sent.AddRange(it.FillDivinity());
        if (dead) sent.AddRange(it.ClearPlayerAilments(now));
        return new(true, dead ? "revived" : "healed");
    }

    // The experience set to a total, as a kill's gain sends it (GainExperience): the total (0x2f9) and, on another
    // level, the level's sheet, full pools and the tree with the level's points. A lower level is sent the same way.
    private IEnumerable<byte[]> SetExperience(uint experience)
    {
        if (experience == it._experience) yield break;
        it._experience = experience;
        yield return InstanceProgressionPoe2.PlayerExperience(it.PlayerId, it._experience);
        int level = Progression.LevelFor(it._experience, it._levelStarts);
        if (level == it._level) { it.ProgressChanged(); yield break; }
        it._level = level;
        it.ForgetCombatStats();
        var sheet = it.CurrentSheet();
        (it._maximumLife, it._maximumMana, it._playerMana) = (sheet.MaximumLife, sheet.MaximumMana, sheet.MaximumMana);
        it._playerLife = it.LifeKept();
        (it._maximumEnergyShield, it._playerEnergyShield, it._shieldOwed) = (sheet.MaximumEnergyShield, sheet.MaximumEnergyShield, 0);
        (it._maximumWard, it._maximumDivinity) = (sheet.MaximumWard, sheet.MaximumDivinity);
        it.KeepSheetStats(sheet);
        foreach (var statsMessage in it.SheetUpdate(sheet.Stats).Concat(it.SprintStatsAgain())) yield return statsMessage;
        yield return InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._playerLife);
        if (it._maximumEnergyShield > 0) yield return InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._playerEnergyShield, InstanceCombatPoe2.EnergyShieldPool);
        yield return InstanceCombatPoe2.LifeUpdate(it.PlayerId, it._maximumMana, InstanceCombatPoe2.ManaPool);
        foreach (var wardMessage in it.FillWard().Concat(it.FillDivinity())) yield return wardMessage;
        yield return it.PassivesMessage();
        foreach (var granted in it.SyncGrantedGems()) yield return granted;
        foreach (var record in it.PassiveSkillRecordsChanged()) yield return record;
        it._onLevel?.Invoke(level);
        it.ProgressChanged();
    }

    // Items of a type into the main inventory, in stacks, until the count is given or the inventory is full.
    private Answer GiveItem(string text, int count, int itemLevel, List<byte[]> sent)
    {
        if (ItemType(text, out string? why) is not { } type) return Fail($"item: {why}");
        if (!Item.CanSerialize(type.Components)) return Fail($"item: {type.Name} has a component the server cannot send yet");
        int given = 0, stackSize = Math.Max(1, type.MaxStack);
        if (count == 0) count = stackSize;
        while (given < count)
        {
            int stack = Math.Min(stackSize, count - given);
            var item = type.Flask is not null ? Poe2Items.CreateFlask(type) : Poe2Items.Create(type, stack, it._random);
            item = item with { ItemLevel = (byte)itemLevel };
            if (it._mainInventory.Add(item, type.Width, type.Height, type.MaxStack) is not { } added) break;
            sent.Add(added);
            given += stack;
        }
        if (given == 0) return Fail($"item: no room in the inventory for {type.Name}");
        it.ItemsChanged();
        return new(true, given < count ? $"{given} of {count} {type.Name} (the inventory is full)" : $"{given} {type.Name}");
    }

    private Answer GiveUnique(string name, int itemLevel, List<byte[]> sent)
    {
        var uniques = Poe2Uniques.Current;
        var unique = uniques.ByName(name) ?? uniques.All.FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
        if (unique is null)
        {
            var holding = uniques.All.Where(u => name.Length > 0 && u.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).DistinctBy(u => u.Name).Take(6).ToList();
            if (holding.Count != 1)
                return Fail(holding.Count == 0 ? $"unique: none like \"{name}\"" : $"unique: \"{name}\" is several: {string.Join(", ", holding.Select(u => u.Name))}");
            unique = holding[0];
        }
        if (!it._itemTypes.TryGetValue(unique.Base, out var type) || uniques.Create(unique, it._itemTypes, it._random, Math.Max(itemLevel, unique.Level)) is not { } item)
            return Fail($"unique: {unique.Name}'s base cannot be sent yet");
        if (it._mainInventory.Add(item, type.Width, type.Height, type.MaxStack) is not { } added) return Fail($"unique: no room in the inventory for {unique.Name}");
        sent.Add(added);
        it.ItemsChanged();
        return new(true, $"{unique.Name} ({type.Name})");
    }

    // Every living monster within the radius (0: the whole area) takes a hit of its remaining life, as the player's: the
    // kill's experience, drop and flask charges follow, and a boss stops at its next phase as under any hit.
    // With a spared monster the radius is around it, not around the player.
    private Answer KillAll(int radius, int? spared, double now, List<byte[]> sent)
    {
        if (it._playerLife <= 0) return Fail("killall: the player is dead (heal first)");
        var (px, py) = spared is { } centre ? it.MonsterCell(centre, now) : it.Walk.Cell(now);
        int hit = 0, killed = 0;
        for (int i = 0; i < it._monsters.Count; i++)
        {
            if (i == spared || it._monsterLife[i] <= 0 || (it._dormant.Length > i && it._dormant[i])) continue;
            if (radius > 0)
            {
                var (mx, my) = it.MonsterCell(i, now);
                if ((long)(mx - px) * (mx - px) + (long)(my - py) * (my - py) > (long)radius * radius) continue;
            }
            int k = i;
            it._beyondSight = true;
            try { sent.AddRange(it.AsPlayer(() => it.DamageMonster(k, it._monsterLife[k], now, pastShield: true, kill: true))); }
            finally { it._beyondSight = false; }
            hit++;
            if (it._monsterLife[i] <= 0) killed++;
        }
        return new(true, hit == killed ? $"{killed} monsters killed" : $"{killed} monsters killed, {hit - killed} still alive (a boss holds at its next phase)");
    }

    private Answer Travel(string id, uint seed, List<byte[]> sent)
    {
        if (it._playerLife <= 0) return Fail("travel: the player is dead (heal first)");
        // The waypoint table finds an id written in another case; it also lists areas this server does not serve.
        var area = Poe2Areas.ById(id) ?? (it._quests.Waypoints.FirstOrDefault(w => string.Equals(w.Id, id, StringComparison.OrdinalIgnoreCase)) is { } named
            ? Poe2Areas.ByHash(named.Hash) : null);
        if (area is null) return Fail($"travel: no served area {id}");
        (it.LeavingBy, it.LeavingTo) = (null, area.Hash);
        sent.Add(InstanceProtocolPoe2.ChangeArea(area.Hash));
        return new(true, $"travelling to {id}{(seed == 0 ? "" : $", a new one of seed {seed}")}");
    }

    // "tp <x> <y>" or "tp exit <n>": the player placed on a cell of this area (0x1dd), refused on a wall. Beside an exit
    // it arrives a few cells short of it, so the exit is not taken at once.
    private Answer Teleport(IReadOnlyList<string> args, double now, List<byte[]> sent)
    {
        if (it._playerLife <= 0) return Fail("tp: the player is dead (heal first)");
        int x, y;
        if (args.Count == 2 && args[0] == "exit")
        {
            if (!int.TryParse(args[1], out int n) || n < 0 || n >= it._exits.Count) return Fail($"tp: this area has exits 0 to {it._exits.Count - 1}");
            (x, y) = (it._exits[n].GridX, it._exits[n].GridY);
        }
        else if (args.Count != 2 || !int.TryParse(args[0], out x) || !int.TryParse(args[1], out y))
            return Fail("tp <x> <y> | tp exit <n>");
        if (it._walkable is { } walkable && !walkable(x, y))
        {
            // The nearest walkable cell within a few cells (an exit's own cell is often on its doorway's wall).
            (int X, int Y)? near = null;
            for (int r = 1; r <= TeleportSearchCells && near is null; r++)
                for (int dx = -r; dx <= r && near is null; dx++)
                    for (int dy = -r; dy <= r && near is null; dy++)
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && walkable(x + dx, y + dy)) near = (x + dx, y + dy);
            if (near is not { } cell) return Fail($"tp: ({x}, {y}) is not walkable, nor any cell within {TeleportSearchCells} of it");
            (x, y) = cell;
        }
        // The player's actions end, as on the game's own teleports: a walk to a target left running would put it back.
        it.CancelAttack(now);
        it.EndObjectWalks(now);
        (it._approach, it._held, it._talk) = (null, null, null);
        it.PlaceFar(x, y, now);
        it._minionsLeftBehind = true;
        sent.Add(InstanceMovementPoe2.Teleport(it.PlayerId, x, y));
        return new(true, $"at ({x}, {y})");
    }

    // "flag <name>" sets a quest flag through SetQuestFlags (the save, the client's set, the objects that follow it);
    // "flag <name> off" takes it from the character and the client, without undoing what it gave.
    private Answer Flag(string name, string state, List<byte[]> sent)
    {
        if (name.Length == 0) return Fail("flag <name> [off]");
        if (it._quests.FlagCount > 0 && it._quests.FlagRow(name) is null && !Poe2Benches.LeagueFlagIds.ContainsKey(name)) return Fail($"flag: no quest flag {name}");
        if (state == "off")
        {
            if (!it._questFlags.Remove(name)) return new(true, $"{name} was not set");
            it._onQuestFlags?.Invoke([.. it._questFlags]);
            if (it._quests.FlagCount > 0) sent.Add(InstanceQuestsPoe2.PlayerQuestFlags(it.PlayerId, it._quests.FlagRows(it._questFlags)));
            return new(true, $"{name} cleared (objects it changed stay until the area is entered again)");
        }
        if (state.Length != 0 && state != "on") return Fail("flag <name> [off]");
        if (it._questFlags.Contains(name)) return new(true, $"{name} was already set");
        sent.AddRange(it.SetQuestFlags([name]));
        return new(true, $"{name} set");
    }

    private Answer Active()
    {
        string[] on = [.. it._activePersistent.Values.Select(a => it.GemOf(a.SkillId)?.Gem.Name ?? $"skill {a.SkillId:x}")];
        return new(true, on.Length == 0 ? "none is on" : string.Join(", ", on), on);
    }

    private Answer Gems(IReadOnlyList<string> args, double now, List<byte[]> sent)
    {
        if (args is ["restore"])
        {
            if (_gemsBefore is not { } before) return new(true, "the gems were not changed");
            SetGems(Poe2SavedGems.ToRows(it._gemTable, before.Gems, out _), before.Gems, now, sent);
            foreach (byte slot in it._slots.Keys.Union(before.Bar.Keys).ToList())
                if (it._slots.GetValueOrDefault(slot) != before.Bar.GetValueOrDefault(slot)) sent.AddRange(it.BindSlot(slot, before.Bar.GetValueOrDefault(slot)));
            _gemsBefore = null;
            return new(true, $"{it._gems.Count} gems restored");
        }
        var chosen = new List<(Poe2Gems.Gem Gem, int Level, List<(Poe2Gems.Gem Gem, int Level)> Supports)>();
        for (int from = 0, to; from <= args.Count; from = to + 1)
        {
            for (to = from; to < args.Count && args[to] != "+";) to++;
            if (GemWith([.. args.Skip(from).Take(to - from)], chosen) is { } refusal) return refusal;
        }

        _gemsBefore ??= (it.GemsToSave(), new Dictionary<byte, uint>(it._slots));
        SetGems([.. chosen.SelectMany((c, slot) => (int[])[Poe2Gems.Encode(c.Gem.Row, c.Level, slot), .. c.Supports.Select((s, i) => Poe2Gems.EncodeSupport(s.Gem.Row, s.Level, slot, i))])],
            [], now, sent);
        for (int slot = 0; slot < chosen.Count; slot++) PutOnBar(InstanceGemsPoe2.GemSkillId(slot), sent);
        sent.AddRange(it.ChooseTalismanFormOf(chosen.Select(c => c.Gem)));
        return new(true, string.Join(" and ", chosen.Select(c =>
            $"{c.Gem.Name} level {c.Level}{(c.Supports.Count == 0 ? "" : $" with {string.Join(", ", c.Supports.Select(s => s.Gem.Name))}")}")) + ", no other gem");
    }

    // One skill gem of "gems" with its supports, added to the chosen ones; a result only when it is refused.
    private Answer? GemWith(IReadOnlyList<string> args, List<(Poe2Gems.Gem Gem, int Level, List<(Poe2Gems.Gem Gem, int Level)> Supports)> chosen)
    {
        if (args.Count < 2 || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int level))
            return Fail("gems <skill gem> <level> [<support gem> | in:<skill gem>[:<level>] ...] [+ <skill gem> <level> ...]");
        if (chosen.Count == it.OpenSkillSlots) return Fail($"gems: a character has {it.OpenSkillSlots} skill gem slots");
        if (Gem(args[0], support: false, out string? why) is not { } gem) return Fail($"gems: {why}");
        if (chosen.Any(c => c.Gem.Row == gem.Row)) return Fail($"gems: {gem.Name} twice");
        if (level < 1 || gem.At(level)?.GemLevel != level) return Fail($"gems: {gem.Name} has no level {level}");
        if (args.Count - 2 > InstanceGemsPoe2.SupportSocketCount) return Fail($"gems: a skill gem has {InstanceGemsPoe2.SupportSocketCount} support sockets");
        var supports = new List<(Poe2Gems.Gem Gem, int Level)>();
        foreach (string name in args.Skip(2))
        {
            // "in:<skill gem>[:<level>]": a skill gem socketed in a meta gem (Weaver's Trap, Cast on Critical).
            if (name.StartsWith("in:", StringComparison.Ordinal))
            {
                string[] inner = name[3..].Split(':');
                if (!gem.Effect.Is("Meta")) return Fail($"gems: {gem.Name} takes no skill gem in it");
                if (Gem(inner[0], support: false, out why) is not { } socketed) return Fail($"gems: {why}");
                int socketedLevel = 1;
                if (inner.Length > 2 || inner.Length == 2 && !int.TryParse(inner[1], NumberStyles.None, CultureInfo.InvariantCulture, out socketedLevel)
                    || socketedLevel < 1 || socketed.At(socketedLevel)?.GemLevel != socketedLevel) return Fail($"gems: {socketed.Name} has no level {name[(3 + inner[0].Length)..].TrimStart(':')}");
                if (socketed.Row == gem.Row || supports.Any(s => s.Gem.Row == socketed.Row)) return Fail($"gems: {socketed.Name} twice");
                supports.Add((socketed, socketedLevel));
                continue;
            }
            if (Gem(name, support: true, out why) is not { } support) return Fail($"gems: {why}");
            if (supports.Any(s => s.Gem.Row == support.Row)) return Fail($"gems: {support.Name} twice");
            supports.Add((support, 1));
        }
        // A meta gem's supports support the meta gem or a skill in it, as in a preset.
        var plain = supports.Where(s => s.Gem.Kind == Poe2Gems.SupportKind).ToList();
        var taken = supports.Except(plain).Select(s => s.Gem).Prepend(gem).SelectMany(g => SupportsPoe2.Compatible(g, plain)).ToList();
        if (plain.FirstOrDefault(s => taken.All(t => t.Gem.Row != s.Gem.Row)) is { Gem: { } refused }) return Fail($"gems: {gem.Name} cannot take {refused.Name}");
        if (InstanceGemsPoe2.Skill(gem, it.EquippedLevel(gem, level), 0, it.HandOf(it._player.Skills), supports, playerRecoveryPercent: it.PlayerCooldownRecovery(), playerStats: it.SkillPlayerStats()) is null)
            return Fail($"gems: the server has no skill data for {gem.Name} at level {level}");
        chosen.Add((gem, level, supports));
        return null;
    }

    // Puts a skill on a free slot of the bar, else on one that holds a skill the character no longer has. False: the bar is full.
    internal bool PutOnBar(uint skill, List<byte[]> sent)
    {
        skill = it.BarSkill(skill);
        if (it._slots.ContainsValue(skill)) return true;
        var held = it.SkillIds.ToHashSet();
        var slots = Enumerable.Range(0, InstanceProtocolPoe2.SkillBarSlots).Select(s => (byte)s).ToList();
        int free = slots.FindIndex(s => !it._slots.TryGetValue(s, out uint id) || !held.Contains(id));
        if (free < 0) return false;
        sent.AddRange(it.BindSlot((byte)free, skill));
        return true;
    }

    private Poe2Gems.Gem? Gem(string text, bool support, out string? why)
    {
        why = null;
        bool Wanted(Poe2Gems.Gem g) => g.Kind == Poe2Gems.SupportKind == support;
        text = text.Trim();
        if (it._itemTypes.TryGetValue(text, out var type) && it._gemTable.FindHash(type.Hash) is { } byId && Wanted(byId)) return byId;
        if (it._gemTable.Gems.FirstOrDefault(g => Wanted(g) && g.Effect.Id == text) is { } byEffect) return byEffect;
        var named = it._gemTable.Gems.Where(g => Wanted(g) && string.Equals(g.Name, text, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (named.Count == 1) return named[0];
        why = named.Count == 0 ? $"no {(support ? "support" : "skill")} gem \"{text}\"" : $"\"{text}\" is several gems: name its item type id or its granted effect";
        return null;
    }

    // What a minion takes from its gem when it is summoned: the skill and its supports with their levels and qualities.
    private List<(int Row, int Level, int Quality)> GemAsSummoned(byte slot) =>
        [.. new[] { it._gems[slot] }.Concat(it._supports.GetValueOrDefault(slot)?.Values ?? []).Select(g => (g.Gem.Row, g.Level, g.Gem.Quality))];

    // The character's gems become the encoded ones: their items, the skills with the bar's list, and the save.
    private void SetGems(IReadOnlyList<int> encoded, IReadOnlyList<SavedGem> whole, double now, List<byte[]> sent)
    {
        // An action of a skill that goes away would run on without it.
        it.CancelAttack(now);
        (it._approach, it._held) = (null, null);
        foreach (var entry in it._skillSlots.Items.ToList())
            if (it._skillSlots.Remove(entry.Id) is { } removed) sent.Add(removed);
        foreach (var entry in it._ascendancySkills.Items.ToList())
            if (it._ascendancySkills.Remove(entry.Id) is { } removed) sent.Add(removed);
        // As by hand (PlaceGem): a gem that goes takes its buff and minions along. Left on, a persistent skill put in its slot
        // counted as on under the old gem's buff and sent none of its own (2026-12-26).
        var kept = encoded.Where(g => !Poe2Gems.IsSupport(g)).Select(Poe2Gems.Decode).Select(g => (g.Slot, g.Row)).ToHashSet();
        foreach (var (slot, row) in it._gems.Select(g => ((int)g.Key, g.Value.Gem.Row)).ToList())
            if (!kept.Contains((slot, row))) sent.AddRange(it.LeaveSlot((byte)slot));
        var before = it._gems.Keys.ToDictionary(slot => slot, GemAsSummoned);
        it.OwnKept();
        it._gems.Clear();
        it._supports.Clear();
        it._gemItems.Clear();
        sent.AddRange(it.LoadGems(encoded, whole));
        foreach (byte slot in it._gems.Keys.ToList()) it.EnterSlot(slot);
        // The same skill with other supports, level or quality: its minions that are out were summoned without them.
        foreach (var (slot, was) in before)
            if (it._gems.ContainsKey(slot) && !was.SequenceEqual(GemAsSummoned(slot))) it.GemChanged(slot);
        var old = (it._player.Skills ?? []).Where(s => InstanceGemsPoe2.IsGemSkill(s.Id)).Select(s => s.Id).ToList();
        var hand = it.HandOf(it._player.Skills);
        var skills = it._gems.Keys.ToList().Select(slot => it.GemSkill(InstanceGemsPoe2.GemSkillId(slot), hand)).OfType<GrantedSkillPoe2>().ToList();
        var gone = old.Where(id => skills.All(s => s.Id != id)).ToList();
        it._player = it._player with { Skills = [.. (it._player.Skills ?? []).Where(s => !old.Contains(s.Id)), .. skills] };
        it._clientSkills.ExceptWith(gone);
        it._clientSkills.UnionWith(skills.Select(s => s.Id));
        if (skills.Count > 0 || gone.Count > 0) sent.Add(it.SkillsUpdate(skills, gone));
        if (skills.Count > 0) sent.Add(it.SkillListUpdate(skills.Select(s => s.Id)));
        sent.AddRange(it.SyncGrantedGems());
        it._onGems?.Invoke(it.GemsToSave());
        it.ItemsChanged();
    }

    private Answer Wear(string text, double now, List<byte[]> sent)
    {
        if (text == "restore")
        {
            if (_wornBefore is not { } before) return new(true, "the equipment was not changed");
            Undress(now, sent);
            int back = 0;
            foreach (var saved in before)
                if (it._itemTypesByHash.GetValueOrDefault(saved.TypeHash) is { } type && it.EquipmentRowOf(saved.InventoryId) is byte worn
                    && PutOn(it.Restored(type, saved), type, worn, sent)) back++;
            _wornBefore = null;
            Dressed(sent);
            return back == before.Count ? new(true, $"{back} items worn again") : Fail($"wear: only {back} of {before.Count} items could be worn again");
        }
        // Each goes in the first place it fits that none before it took: "a mace + a mace" is one in each hand.
        // "item{modifier}": the item with that modifier of the table (its Id) at its highest values, at item level 82.
        var chosen = new List<(Poe2Items.ItemType Type, byte Row, Item? Unique)>();
        foreach (string whole in text.Split(" + "))
        {
            Item? made = null;
            string one = whole;
            Poe2ModTable.Mod? modifier = null;
            if (whole.IndexOf('{') is >= 0 and var brace)
            {
                string id = whole[(brace + 1)..].Trim().TrimEnd('}');
                if (it._modTable.ById(id) is not { } found) return Fail($"wear: no modifier \"{id}\"");
                (one, modifier) = (whole[..brace], found);
            }
            Poe2Items.ItemType? wanted;
            if (one.Trim().StartsWith("unique:", StringComparison.OrdinalIgnoreCase))
            {
                string name = one.Trim()["unique:".Length..].Trim();
                // As "unique" gives it, at the area's level or its own.
                if (Poe2Uniques.Current.ByName(name) is not { } unique) return Fail($"wear: no unique \"{name}\"");
                made = Poe2Uniques.Current.Create(unique, it._itemTypes, it._random, Math.Max(Math.Clamp(it.AreaLevel, 1, 100), unique.Level));
                if (made is null || !it._itemTypes.TryGetValue(unique.Base, out wanted)) return Fail($"wear: {name} could not be made");
            }
            else
            {
                wanted = ItemType(one.Trim(), out string? why);
                if (wanted is null) return Fail($"wear: {why}");
                if (modifier is not null)
                    made = Poe2Items.Create(wanted) with { Rarity = ItemRarity.Magic, ItemLevel = 82, Mods = [new(ModSection.Explicit, modifier.Hash, [.. modifier.Stats.Select(s => s.Max)])] };
            }
            if (!Item.CanSerialize(wanted.Components)) return Fail($"wear: {wanted.Name} has a component the server cannot send yet");
            var rows = it.ActiveRows.Where(r => Poe2Equipment.Fits(wanted, r) && chosen.All(w => w.Row != r)).ToList();
            if (rows.Count == 0) return Fail(chosen.Count == 0 ? $"wear: {wanted.Name} is not worn" : $"wear: no place is left for {wanted.Name}");
            chosen.Add((wanted, rows[0], made));
        }
        string names = string.Join(" and ", chosen.Select(w => w.Unique is null ? w.Type.Name : $"{w.Type.Name} ({(w.Unique.Rarity == ItemRarity.Unique ? "unique" : "with a modifier")})"));
        _wornBefore ??= [.. it.SaveEquipment()];
        Undress(now, sent);
        bool done = chosen.Count(w => PutOn(w.Unique ?? Poe2Items.Create(w.Type) with { Mods = [] }, w.Type, w.Row, sent)) == chosen.Count;
        Dressed(sent);
        // A talisman takes only its form's skills: the player has clicked the first animal's.
        sent.AddRange(it.ChooseTalismanFormOf(it._gems.OrderBy(g => g.Key).Select(g => g.Value.Gem)));
        return done ? new(true, $"only {names} worn") : Fail($"wear: {names} could not be put on");
    }

    internal void Undress(double now, List<byte[]> sent)
    {
        it.CancelAttack(now);
        (it._approach, it._held) = (null, null);
        foreach (var row in it.Equipment.Values)
            foreach (var entry in row.Items.ToList())
                if (row.Remove(entry.Id) is { } removed) sent.Add(removed);
    }

    internal bool PutOn(Item item, Poe2Items.ItemType type, byte row, List<byte[]> sent)
    {
        // A scene is set whatever the character's level and attributes, as a saved item is worn again.
        if (!it.MayStayWorn(type, row) || it.Equipment[row].Restore(item, type.Width, type.Height, 0, 0) is not { } change) return false;
        sent.Add(change);
        return true;
    }

    internal void Dressed(List<byte[]> sent)
    {
        sent.AddRange(it.EquipmentChanged());
        it.ItemsChanged();
    }
}
