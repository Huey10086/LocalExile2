using GameServer.Core.Accounts;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Localhost control channel from GameServer.Gateway to GameServer.Auth (one JSON object per line, one request per TCP
/// connection). Auth owns the login connections and the <see cref="World.InstanceRegistry"/>; the Gateway asks it which
/// area/instance a ticket belongs to, for instance lists, and to move a player (Auth issues the new ticket; the Gateway
/// sends it to the client in 0x27).
/// Port: Game_AUTH_CONTROL_PORT (default 20495), bound to 127.0.0.1 only.
/// </summary>
public static class InstanceControl
{
    public const int DefaultPort = 20495;

    public static int Port => int.TryParse(Environment.GetEnvironmentVariable("Game_AUTH_CONTROL_PORT"), out var p) ? p : DefaultPort;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>How long a call waits for its answer. An Auth that takes a request and does not answer has failed too: whoever asks is a
    /// player on a loading screen, or a connection that cannot close before.</summary>
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Sends one request to Auth and returns its answer (Ok = false with Error on any failure, no answer in time included).</summary>
    public static async Task<ControlResponse> CallAsync(ControlRequest request, int? port = null, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(AnswerTimeout);
        try
        {
            using var tcp = new TcpClient();   // closed when the time is up, by which Auth knows that nobody waits
            await tcp.ConnectAsync("127.0.0.1", port ?? Port, limit.Token);
            using var stream = tcp.GetStream();
            byte[] line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json) + "\n");
            await stream.WriteAsync(line, limit.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? reply = await reader.ReadLineAsync(limit.Token);
            return reply is null
                ? new ControlResponse { Ok = false, Error = "no reply" }
                : JsonSerializer.Deserialize<ControlResponse>(reply, Json) ?? new ControlResponse { Ok = false, Error = "bad reply" };
        }
        catch (Exception ex) when (ex is IOException or SocketException or JsonException)
        {
            return new ControlResponse { Ok = false, Error = ex.Message };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ControlResponse { Ok = false, Error = "no answer in time" };
        }
    }
}

/// <summary>
/// Ops: "resolve" (Ticket) → the ticket's area, seed, instance, character; "list" (Ticket, Area) → live instances of
/// Area; "transfer" (Ticket, Area, Instance = 0 for the default choice, New = true for a fresh instance) → Auth moves
/// the ticket's player and returns the destination's new Ticket (with New, Seed ≠ 0 gives the new instance that seed:
/// the Gateway's capture tour); "leave" (Ticket) → the player left its instance (expiry starts);
/// "set_level" (Ticket, Level) → the ticket's character gets that level (1 to 100) in the account store;
/// "set_portrait" (Ticket, Portrait) → the ticket's character's worn portrait, which the character list shows;
/// "set_quest_flags" (Ticket, Flags) → the ticket's PoE2 character's whole quest flag list (QuestFlags Ids);
/// "set_waypoints" (Ticket, Flags) → its whole list of activated waypoints (WorldAreas Ids);
/// "set_passives" (Ticket, Values) → its whole list of allocated passive nodes;
/// "set_progress" (Ticket, Experience, Gold) → its total experience and gold;
/// "set_gems" (Ticket, SkillGems) → its whole list of socketed skill gems;
/// "set_items" (Ticket, Items, Stash) → its whole inventory, and with Stash its account's whole PoE2 stash in the same write,
/// with Progress its total experience and gold too (a vendor trade), with SkillGems its socketed skill gems (a gem cut),
/// with Flags its quest flags (a reward taken, a quest item used), with Values its passive nodes (a refund), with Atlas its
/// endgame Atlas (a waystone spent on a map) and with Merchant its account's Earnings and Sales History (a Merchant's tab's
/// item sold, the currency taken out);
/// "set_stash_settings" (Ticket, StashSettings) → its account's stash tab order, affinities and public flags;
/// "set_shop" (Ticket, ShopPoints, Microtransactions) → its account's shop points and owned microtransactions (wave 56);
/// "set_cosmetics" (Ticket, Cosmetics) → its whole list of worn cosmetics (wave 56);
/// "set_last_area" (Ticket, Area, Seed) → the area the character is in and its seed, where its next login goes;
/// "set_hardcore_death" (Ticket) → it died in its Hardcore league and goes on in the parent league, for good;
/// "set_caravan_stop" (Ticket, CaravanStop) → the area Act 2's caravan stands by;
/// "set_mystery_boxes" (Ticket, MysteryBoxes) → its account's unopened mystery boxes (wave 58);
/// "set_character_slots" (Ticket, CharacterSlots, ShopPoints) → its account's bought character slots and shop points in
/// one write (wave 59);
/// "set_skill_slots" (Ticket, Values) → its whole skill bar; "set_skill_switches" (Ticket, Values) → its persistent
/// skills' switches; "set_guild" (Ticket, Guild) → its account's guild (wave 60;
/// "set_items" with GuildStash saves the guild stash with the inventory); "set_atlas" (Ticket, Atlas) → its endgame Atlas
/// seed, completed nodes and open map (wave 105). "resolve" returns all of them; "save_fields" (Build, SaveFields; no ticket) → Auth's own, asked once by a
/// Gateway that starts (<see cref="Accounts.SaveFields"/>).
/// </summary>
public sealed record ControlRequest
{
    /// <summary>"save_fields": the asking build and the fields it knows.</summary>
    public string? Build { get; init; }
    public List<string>? SaveFields { get; init; }
    /// <summary>What a newer Gateway sent beside the fields above: Auth has no place for it and says so.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; init; }
    public string Op { get; init; } = "";
    public uint Ticket { get; init; }
    public ushort Area { get; init; }
    public ulong Instance { get; init; }
    public bool New { get; init; }
    public uint Seed { get; init; }
    public int Level { get; init; }
    public ushort Portrait { get; init; }
    /// <summary>"set_quest_flags" / "set_waypoints": the whole new list; "set_items": the quest flags that changed with the items
    /// (null: unchanged).</summary>
    public List<string>? Flags { get; init; }
    /// <summary>"set_passives": the whole new list of PassiveSkillGraphIds, also "set_items" after a refund (null: unchanged);
    /// "set_skill_slots": the bound slots.</summary>
    public List<int>? Values { get; init; }
    /// <summary>"set_gems": the whole new list of socketed gems; also "set_items" when a gem change moved an item (a gem cut,
    /// a support put in), saved with <see cref="Items"/> in one write (null: unchanged).</summary>
    public List<SavedGem>? SkillGems { get; init; }
    /// <summary>"set_progress": the character's total experience and gold.</summary>
    public uint Experience { get; init; }
    public uint Gold { get; init; }
    /// <summary>"set_items": the whole inventory.</summary>
    public List<SavedItem>? Items { get; init; }
    /// <summary>"set_items": the character's total experience and gold after a vendor trade, a reward or a refund (null: unchanged), saved with
    /// <see cref="Items"/> in one write, so an item is never kept without its price or the other way round.</summary>
    public SavedProgress? Progress { get; init; }
    /// <summary>set_trial only. Null keeps the old snapshot and an empty string clears it.</summary>
    public string? SekhemasCheckpoint { get; init; }
    /// <summary>"set_weapon_set": the active weapon set (0 or 1).</summary>
    public int WeaponSet { get; init; }
    /// <summary>"set_items": the account's whole PoE2 stash (null: unchanged), saved with <see cref="Items"/> in one write
    /// (an item moved between the inventory and the stash; wave 47).</summary>
    public List<SavedItem>? Stash { get; init; }
    /// <summary>"set_stash_folders": the account's whole list of PoE2 stash folders (wave 53).</summary>
    public List<SavedStashFolder>? StashFolders { get; init; }
    /// <summary>"set_stash_tabs": the account's whole list of bought PoE2 stash tabs (wave 57), and the shop points to save
    /// with them (null: unchanged, a rename or a colour).</summary>
    public List<SavedStashTab>? StashTabs { get; init; }
    public uint? StashTabPoints { get; init; }
    /// <summary>"set_stash_settings": the account's whole list of PoE2 stash tab settings (order, affinities, public).</summary>
    public List<SavedStashTabSettings>? StashSettings { get; init; }
    /// <summary>"set_shop": the account's shop points and its whole list of owned microtransactions (MtxTypes HASH32s).</summary>
    public uint ShopPoints { get; init; }
    public List<uint>? Microtransactions { get; init; }
    /// <summary>"set_cosmetics": the character's whole list of worn cosmetics (wave 56).</summary>
    public List<SavedCosmeticPoe2>? Cosmetics { get; init; }
    /// <summary>"set_mystery_boxes": the account's whole list of unopened mystery boxes (a MtxTypes HASH32 per box; wave 58).</summary>
    public List<uint>? MysteryBoxes { get; init; }
    /// <summary>"set_character_slots": the account's bought character slots, all of them (with <see cref="ShopPoints"/>).</summary>
    public int CharacterSlots { get; init; }
    /// <summary>"set_guild": the account's whole guild, null = it has none (wave 60).</summary>
    public SavedGuild? Guild { get; init; }
    /// <summary>"set_items": the account's whole PoE2 guild stash (null: unchanged), saved with <see cref="Items"/> (and
    /// <see cref="Stash"/>) in one write (wave 60).</summary>
    public List<SavedItem>? GuildStash { get; init; }
    /// <summary>"set_items": the account's Earnings and Sales History (null: unchanged), saved with <see cref="Items"/> and
    /// <see cref="Stash"/> in one write, so a sold item is never kept with its price nor lost without it.</summary>
    public SavedMerchant? Merchant { get; init; }
    /// <summary>Every "set_" op: the number "resolve" gave the session with what it changes. Auth refuses the save once a
    /// newer session loaded the character, or (for what is the account's: the stashes, the shop, the guild) any character of
    /// the account: these are whole snapshots, so an older one would undo the newer session's.</summary>
    public ulong Session { get; init; }
    /// <summary>Every "set_" op: the session's own count of its saves (0: not counted). Auth refuses one that comes behind a later one
    /// of the same thing: the session stopped waiting for it and went on.</summary>
    public ulong Order { get; init; }
    /// <summary>"set_atlas": the owner from resolve, checked against the current ticket before a retry.</summary>
    public Guid? AtlasCharacterId { get; init; }
    /// <summary>"set_atlas": the character's endgame Atlas: seed, completed nodes and open map (wave 105); also "set_items" when
    /// a waystone was spent or given back, saved with <see cref="Items"/> in one write (null: unchanged).</summary>
    public SavedAtlasPoe2? Atlas { get; init; }
    /// <summary>"set_caravan_stop": the area Act 2's caravan stands by (WorldAreas Id).</summary>
    public string? CaravanStop { get; init; }
}

public sealed record ControlResponse
{
    /// <summary>"save_fields": Auth's build and the fields it knows.</summary>
    public string? Build { get; init; }
    public List<string>? SaveFields { get; init; }
    public bool Ok { get; init; }
    public string? Error { get; init; }
    /// <summary>"transfer" to an instance, not Ok because it is gone or closed to the character: another one may be asked for.</summary>
    public bool InstanceGone { get; init; }
    public ushort Area { get; init; }
    public uint Seed { get; init; }
    public ulong Instance { get; init; }
    /// <summary>"resolve": when Auth created the instance (Unix ms). With <see cref="Instance"/> it names the instance
    /// across Auth restarts, which start the ids at 1 again.</summary>
    public long Created { get; init; }
    /// <summary>"resolve": how many seconds the instance is kept once it is empty (<see cref="World.AreaInstanceState.Lifetime"/>).</summary>
    public double Lifetime { get; init; }
    public uint Ticket { get; init; }
    /// <summary>"resolve": this load of the character and its account's stashes, for <see cref="ControlRequest.Session"/>.</summary>
    public ulong Session { get; init; }
    public bool IsTown { get; init; }
    public string? Character { get; init; }
    /// <summary>Stable account-character identity; reused display names must not reactivate old tickets/world state.</summary>
    public Guid? CharacterId { get; init; }
    /// <summary>"resolve": the name of the account the character belongs to (its stash is the account's).</summary>
    public string? Account { get; init; }
    /// <summary>"resolve": the ids of all the account's characters, so what the Gateway keeps for a deleted one can go.</summary>
    public List<Guid>? AccountCharacters { get; init; }
    /// <summary>The canonical full league name; selected modes are explicit flags, not inferred from this display name.</summary>
    public string? League { get; init; }
    public bool Hardcore { get; init; }
    public bool Ssf { get; init; }
    /// <summary>The character's class: Characters.dat IntegerId (CharacterClass), the Witch (3) if unknown.</summary>
    public int Class { get; init; } = 3;
    /// <summary>The character's level (from the account store).</summary>
    public int Level { get; init; } = 1;
    /// <summary>"resolve": the character's last town (HASH16): Resurrect in Town goes there. 0 before it has entered a
    /// town (the death screen then has no Resurrect in Town). The fallback is G1_town (Clearfell Encampment).</summary>
    public ushort LastTown { get; init; } = 0x3f70;
    public List<ControlInstance>? Instances { get; init; }
    /// <summary>"resolve": a PoE2 character's quest flags (QuestFlags Ids) and activated waypoints (WorldAreas Ids).</summary>
    public List<string>? QuestFlags { get; init; }
    /// <summary>"resolve": the quest flags the instance's creator had when it was made, for the area's level (null: a town,
    /// or not known).</summary>
    public List<string>? AreaFlags { get; init; }
    public List<string>? Waypoints { get; init; }
    public List<int>? Passives { get; init; }
    /// <summary>"resolve": a PoE2 character's total experience and gold (wave 29).</summary>
    public uint Experience { get; init; }
    public uint Gold { get; init; }
    /// <summary>"resolve": a PoE2 character's socketed skill gems (wave 30) and saved inventory (wave 31; null:
    /// never saved, a new character that still gets its class's starting items).</summary>
    public List<int>? Gems { get; init; }
    /// <summary>"resolve": the skill gems by item hash; null when only <see cref="Gems"/> (by row) was ever saved.</summary>
    public List<SavedGem>? SkillGems { get; init; }
    public List<SavedItem>? Items { get; init; }
    /// <summary>"resolve": a PoE2 character's saved skill bar.</summary>
    public List<int>? SkillSlots { get; init; }
    /// <summary>"resolve": a PoE2 character's saved persistent skills' switches; null: never saved.</summary>
    public List<int>? SkillSwitches { get; init; }
    public string? SekhemasCheckpoint { get; init; }
    /// <summary>"resolve": a PoE2 character's active weapon set (0 or 1; wave 48).</summary>
    public int WeaponSet { get; init; }
    /// <summary>"resolve": the PoE2 stash of the character's account (wave 47).</summary>
    public List<SavedItem>? Stash { get; init; }
    /// <summary>"resolve": the stash folders of the character's account (wave 53).</summary>
    public List<SavedStashFolder>? StashFolders { get; init; }
    /// <summary>"resolve": the stash tabs the character's account bought (wave 57).</summary>
    public List<SavedStashTab>? StashTabs { get; init; }
    /// <summary>"resolve": the stash tab settings of the character's account (order, affinities, public).</summary>
    public List<SavedStashTabSettings>? StashSettings { get; init; }
    /// <summary>"resolve" and "set_shop": the account's shop points and owned microtransactions (MtxTypes HASH32s; wave 56).</summary>
    public uint ShopPoints { get; init; }
    public List<uint>? Microtransactions { get; init; }
    /// <summary>"resolve": the character's worn cosmetics (wave 56).</summary>
    public List<SavedCosmeticPoe2>? Cosmetics { get; init; }
    /// <summary>"resolve": the account's unopened mystery boxes (a MtxTypes HASH32 per box; wave 58).</summary>
    public List<uint>? MysteryBoxes { get; init; }
    /// <summary>"resolve" and "set_character_slots": the account's bought character slots, and
    /// <see cref="CharacterSlotBase"/> the slots every account has (AccountService.MaxCharacters; wave 59).</summary>
    public int CharacterSlots { get; init; }
    public int CharacterSlotBase { get; init; }
    /// <summary>"resolve": the account's guild (null: none) and its guild stash's items (wave 60).</summary>
    public SavedGuild? Guild { get; init; }
    public List<SavedItem>? GuildStash { get; init; }
    /// <summary>"resolve": the account's Earnings and Sales History (null: none saved).</summary>
    public SavedMerchant? Merchant { get; init; }
    /// <summary>"resolve": the character's endgame Atlas (null: none saved; wave 105).</summary>
    public SavedAtlasPoe2? Atlas { get; init; }
    /// <summary>"resolve": the area the PoE2 character's caravan stands by; null: none saved.</summary>
    public string? CaravanStop { get; init; }
}

public sealed record ControlInstance(ulong Id, long CreatedUnix, int SecondsLeft, List<string> Players);
