using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Diagnostics;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

/// <summary>
/// Auth's side of area instances: which instance each ticket belongs to, the live login connection of each in-game
/// character (its session issues the tickets), and the localhost control server the Gateway calls
/// (<see cref="InstanceControl"/>).
/// </summary>
sealed class InstanceDirectory(InstanceRegistry registry, AccountService? accounts = null)
{
    private readonly (string Id, ushort Hash16)[] _towns = Poe2Areas.Towns;

    public InstanceRegistry Registry => registry;

    private readonly ConcurrentDictionary<uint, TicketInfo> _tickets = new();
    // Each character's latest ticket: a connection closing after its character re-entered the same instance (Instance
    // Manager) must not take it out of that instance.
    private readonly ConcurrentDictionary<string, uint> _latest = new();
    private readonly ConcurrentDictionary<string, LoginLink> _links = new(StringComparer.OrdinalIgnoreCase);

    // Which "resolve" last loaded each character, and each account's stashes (by character and account id). Logins of one
    // account may overlap and a ticket stays valid after a newer one, so an earlier session can still send its snapshot.
    private readonly Dictionary<Guid, ulong> _loads = [];
    // From the clock, as Auth forgets it when it stops: a Gateway that ran on has sessions with this Auth's and the last one's numbers,
    // and the higher one must be the later one (Poe2LiveSessions).
    private ulong _lastLoad = (ulong)DateTimeOffset.UtcNow.Ticks;
    // What the character's present session saved last, by its number (ControlRequest.Order), for each thing it saves.
    private readonly Dictionary<Guid, (ulong Session, Dictionary<string, ulong> Orders)> _saved = [];

    public sealed record TicketInfo(string Character, ulong Instance, ushort Area, League? League, CharacterClass Class,
        int Level, Guid? CharacterId);

    /// <summary>A logged-in client's login connection. Writes go through <see cref="SendAsync"/> (the reply loop and the
    /// control server both write).</summary>
    public sealed class LoginLink(NetworkStream stream, ConnectionCiphers ciphers, LoginServerSession session, string peer)
    {
        private readonly SemaphoreSlim _lock = new(1, 1);
        public LoginServerSession Session => session;
        public string Peer => peer;

        public async Task SendAsync(ILoginMessage message)
        {
            await _lock.WaitAsync();
            try
            {
                var logged = message switch
                {
                    LoginResultPoe2 result => result with { Digest = [], Data = [] },
                    InstanceInfoPoe2 info => info with { Key64 = [] },
                    _ => message,
                };
                Console.WriteLine($"[auth] {peer} => {LoginMessageFormat.Describe(logged)}");
                byte[] wire = LoginMessage.Encode(message);
                ciphers.Send.Process(wire);
                await stream.WriteAsync(wire);
            }
            finally { _lock.Release(); }
        }
    }

    /// <summary>Register the login link and enter the configured PoE2 start area. Null: no ticket can be given for the character (its
    /// league is not one of this server's, or it changed since the choice), and it is in no instance.</summary>
    public (ushort Area, uint Ticket)? AssignStart(LoginServerSession session, LoginLink link)
    {
        string character = session.CharacterName ?? "?";
        if (!TicketAllowed(session, character))
        {
            Console.WriteLine($"[auth] {character}: no ticket, its league \"{accounts?.FindCharacter(character)?.League}\" is not served or has changed");
            return null;
        }
        _links[character] = link;
        var (start, seed) = Poe2Login.StartArea is { } test ? (test, 0u)
            : Poe2Areas.LoginArea(Poe2Login.CampaignStart ? accounts?.FindCharacter(character) : null);
        var inst = registry.Enter(start,
            character, session.CharacterLeague?.Name, session.CharacterLeague?.Ssf ?? false, session.CharacterId?.ToString("N"), seed);
        return (inst.AreaHash, NewTicket(session, character, inst));
    }

    private bool TicketAllowed(LoginServerSession session, string character) => accounts is null || accounts.FindCharacter(character) is { } canonical
        && HardcoreDeathRules.TicketMatches(canonical, session.CharacterId, session.CharacterLeague?.Name);

    private uint NewTicket(LoginServerSession session, string character, AreaInstanceState inst)
    {
        if (!TicketAllowed(session, character))
            throw new InvalidOperationException("The character's league changed; return to character selection");
        uint ticket = session.Keyring.NewTicket();
        _tickets[ticket] = new TicketInfo(character, inst.Id, inst.AreaHash, session.CharacterLeague, session.CharacterClass,
            session.CharacterLevel, session.CharacterId);
        _latest[character] = ticket;
        Console.WriteLine($"[auth] ticket 0x{ticket:x8}: {character} → instance {inst.Id} (area 0x{inst.AreaHash:x4}, seed {inst.Seed}, {inst.Players.Count} player(s))");
        return ticket;
    }

    public void Forget(LoginLink link)
    {
        foreach (var kv in _links.Where(kv => kv.Value == link).ToList()) _links.TryRemove(kv.Key, out _);
    }

    /// <summary>Serves <see cref="InstanceControl"/> requests on 127.0.0.1.</summary>
    public Task ServeControlAsync(int port)
    {
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Console.WriteLine($"[auth] instance control on 127.0.0.1:{port}");
        return ServeControlAsync(listener);
    }

    /// <summary>The same on a listener that is already started (tests: one on a free port).</summary>
    internal Task ServeControlAsync(TcpListener listener) => ServeControlAsync(listener.AcceptTcpClientAsync);

    internal async Task ServeControlAsync(Func<CancellationToken, ValueTask<TcpClient>> accept)
    {
        while (true)
        {
            var tcp = await LocalAccept.NextAsync(accept, "auth");
            _ = Task.Run(async () =>
            {
                using (tcp)
                try
                {
                    var stream = tcp.GetStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
                    string? line = await reader.ReadLineAsync();
                    if (line is null) return;
                    ControlResponse reply;
                    try { reply = Handle(JsonSerializer.Deserialize<ControlRequest>(line, InstanceControl.Json)!, () => Closed(tcp.Client)); }
                    catch (Exception ex) { reply = new ControlResponse { Ok = false, Error = ex.Message }; }
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply, InstanceControl.Json) + "\n"));
                }
                catch (Exception e) when (e is IOException or SocketException) { }   // the asker is gone
            });
        }
    }

    // The asker closed its end: it waits for the answer no more (InstanceControl.AnswerTimeout).
    private static bool Closed(Socket socket)
    {
        try { return socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0; }
        catch (Exception e) when (e is SocketException or ObjectDisposedException) { return true; }
    }

    /// <summary>The load generation the directory currently holds for a ticket's character: a save must carry it.</summary>
    internal ulong GenerationForTicket(uint ticket)
    {
        lock (_loads)
            return _tickets.TryGetValue(ticket, out var info) ? _loads.GetValueOrDefault(accounts?.FindCharacter(info.Character)?.Id ?? Guid.Empty) : 0;
    }

    /// <param name="gone">Whether the asker still waits. What it gave up is not done late: a load would take the character from the
    /// session that loaded it since (whose saves are then refused), a transfer would take the player out of its instance. A save is
    /// done all the same, as its Gateway may have been closed right behind it; it never goes over a later one.</param>
    internal ControlResponse Handle(ControlRequest req, Func<bool>? gone = null)
    {
        bool save = req.Op.StartsWith("set_", StringComparison.Ordinal);
        bool GivenUp() => !save && req.Op != "leave" && gone?.Invoke() == true;
        ControlResponse Late()
        {
            Console.WriteLine($"[auth] {req.Op} not done: the Gateway no longer waits for it");
            return new ControlResponse { Ok = false, Error = "nobody waits for the answer" };
        }
        if (accounts is null || req.Op != "resolve" && !save) return GivenUp() ? Late() : Answer(req);
        // Together with the read or the write itself: a save let through just before a load must be in what is loaded.
        lock (_loads)
        {
            if (GivenUp()) return Late();
            var character = _tickets.TryGetValue(req.Ticket, out var info) ? accounts.FindCharacter(info.Character) : null;
            if (save && character is not null
                && (_loads.GetValueOrDefault(character.Id) != req.Session
                    || SavesAccount(req) && _loads.GetValueOrDefault(character.AccountId) != req.Session))
            {
                Console.WriteLine($"[auth] {character.Name}: {req.Op} of session {req.Session} refused, a newer session loaded it");
                return new ControlResponse { Ok = false, Error = "a newer session loaded the character or its stash" };
            }
            if (save && character is not null && req.Order != 0 && !InOrder(character.Id, req))
            {
                Console.WriteLine($"[auth] {character.Name}: {req.Op} refused, a later save of the session is in already");
                return new ControlResponse { Ok = false, Error = "a later save of the session is in already" };
            }
            var reply = Answer(req);
            if (req.Op != "resolve" || !reply.Ok || character is null) return reply;
            _loads[character.Id] = _loads[character.AccountId] = ++_lastLoad;
            return reply with { Session = _lastLoad };
        }
    }

    // A save its session stopped waiting for can come here behind the session's next ones. Only what a later one has saved too is
    // refused: the quest flags of a late save are still the newest when nothing but items came after them.
    private bool InOrder(Guid character, ControlRequest req)
    {
        if (!_saved.TryGetValue(character, out var saved) || saved.Session != req.Session) _saved[character] = saved = (req.Session, []);
        string[] changes = [.. Changes(req)];
        if (changes.Any(c => saved.Orders.GetValueOrDefault(c) > req.Order)) return false;
        foreach (string change in changes) saved.Orders[change] = req.Order;
        return true;
    }

    // What a save changes, by the op that saves it alone.
    private static IEnumerable<string> Changes(ControlRequest req)
    {
        yield return req.Op;
        if (req.Op is "set_shop" or "set_character_slots" || req.Op == "set_stash_tabs" && req.StashTabPoints is not null) yield return "shop points";
        if (req.Op is not ("set_items" or "set_trial")) yield break;
        if (req.Op == "set_trial" && req.Items is not null) yield return "set_items";
        if (req.Progress is not null) yield return "set_progress";
        if (req.SkillGems is not null) yield return "set_gems";
        if (req.Flags is not null) yield return "set_quest_flags";
        if (req.Values is not null) yield return "set_passives";
        if (req.Atlas is not null) yield return "set_atlas";
    }

    // Whether a save changes the account's record, which its characters share.
    private static bool SavesAccount(ControlRequest req) => req.Op switch
    {
        "set_items" => req.Stash is not null || req.GuildStash is not null || req.Merchant is not null,
        "set_stash_folders" or "set_stash_tabs" or "set_shop" or "set_character_slots" or "set_mystery_boxes" or "set_guild" => true,
        _ => false,
    };

    // The fields of requests that this build has no place for, each told once.
    private readonly ConcurrentDictionary<string, byte> _unsaved = new();

    private ControlResponse Answer(ControlRequest req)
    {
        // A Gateway starting has no connections: whoever its last run had in an instance is gone, and a run that stopped
        // without closing them never sent "leave" (no ticket needed).
        if (req.Op == "gateway_started")
        {
            int removed = registry.LeaveAll();
            Console.WriteLine($"[auth] gateway started: {removed} player(s) left their instances");
            return new ControlResponse { Ok = true };
        }
        if (req.Op == "save_fields")
        {
            if (SaveFields.Difference("this Auth", "the Gateway", req.Build, req.SaveFields) is { } line) Console.WriteLine($"[auth] {line}");
            return new ControlResponse { Ok = true, Build = SaveFields.Build, SaveFields = [.. SaveFields.Known] };
        }
        foreach (string name in req.Unknown?.Keys ?? Enumerable.Empty<string>())
            if (_unsaved.TryAdd(name, 0))
                Console.WriteLine($"[auth] WARNING: the Gateway sent \"{name}\" with {req.Op}, which this Auth does not know: NOT SAVED. Build and start both from the same commit.");
        if (!_tickets.TryGetValue(req.Ticket, out var info))
            return new ControlResponse { Ok = false, Error = $"unknown ticket 0x{req.Ticket:x8}" };
        // Dead/migrated characters retain old ticket records only so disconnect cleanup can leave the old instance.
        // Resolve and transfer must use the current committed account record, never a cached login or ticket snapshot.
        if (req.Op != "leave" && accounts is not null)
        {
            var canonical = accounts.FindCharacter(info.Character);
            if (canonical is null || !HardcoreDeathRules.TicketMatches(canonical, info.CharacterId, info.League?.Name))
                return new ControlResponse { Ok = false, Error = "character is dead or its league has changed" };
        }
        switch (req.Op)
        {
            case "resolve":
            {
                var inst = registry.Get(info.Instance);
                if (inst is not null && info.League is { Name: var league } && !string.Equals(inst.League, league, StringComparison.OrdinalIgnoreCase))
                    return new ControlResponse { Ok = false, Error = "instance belongs to another league" };
                if (_latest.GetValueOrDefault(info.Character) == req.Ticket) registry.Arrive(info.Instance, info.Character, info.CharacterId?.ToString("N"));
                // The Gateway resolves a ticket once the client connects to its instance: a town is entered, so it is
                // where the character's next login starts.
                if (inst is { IsTown: true } && _towns.FirstOrDefault(t => t.Hash16 == inst.AreaHash) is { Id: { } town }
                    && accounts?.SetLastTown(info.Character, town) is { Ok: true })
                    Console.WriteLine($"[auth] {info.Character}: last town {town}");
                var character = accounts?.FindCharacter(info.Character);
                var shopOwner = character is { } buyer ? accounts!.GetAccount(buyer.AccountId) : null;
                return new ControlResponse
                {
                    Ok = inst is not null, Error = inst is null ? "instance expired" : null, Area = info.Area,
                    Seed = inst?.Seed ?? 0, Instance = info.Instance, Created = inst?.Created.ToUnixTimeMilliseconds() ?? 0, Lifetime = inst?.Lifetime.TotalSeconds ?? 0, IsTown = inst?.IsTown ?? false, Character = info.Character,
                    AreaFlags = inst?.QuestFlags is { } made ? [.. made] : null,
                    CharacterId = info.CharacterId,
                    Account = character is { } owner ? accounts!.GetAccount(owner.AccountId)?.Name : null,
                    AccountCharacters = character is { } one ? [.. accounts!.Characters(one.AccountId).Select(c => c.Id)] : null,
                    League = info.League?.Name, Hardcore = info.League?.Hardcore ?? false,
                    Ssf = info.League?.Ssf ?? false,
                    Class = (int)info.Class, Level = info.Level,
                    LastTown = character?.LastTown is { } last
                        && _towns.FirstOrDefault(t => t.Id == last) is { Id: not null } known ? known.Hash16 : (ushort)0,
                    QuestFlags = [.. character?.QuestFlags ?? []], Waypoints = [.. character?.Waypoints ?? []],
                    Passives = [.. character?.Passives ?? []],
                    Experience = character?.Experience ?? 0, Gold = character?.Gold ?? 0,
                    Gems = [.. character?.Gems ?? []], SkillGems = character?.SkillGems is { } gems ? [.. gems] : null,
                    Items = character?.Items is { } items ? [.. items] : null,
                    SekhemasCheckpoint = character?.Poe2SekhemasCheckpoint,
                    SkillSwitches = character?.Poe2SkillSwitches is { } switches ? [.. switches] : null,
                    SkillSlots = [.. character?.SkillSlots ?? []], WeaponSet = character?.WeaponSet ?? 0,
                    Stash = [.. (character is { } holder ? accounts!.GetAccount(holder.AccountId)?.Poe2Stash : null) ?? []],
                    StashFolders = [.. (character is { } folderHolder ? accounts!.GetAccount(folderHolder.AccountId)?.Poe2StashFolders : null) ?? []],
                    StashTabs = [.. shopOwner?.Poe2StashTabs ?? [], .. shopOwner?.Poe2FreeTabUpgrades ?? []],
                    StashSettings = [.. shopOwner?.Poe2StashSettings ?? []],
                    ShopPoints = shopOwner?.Poe2ShopPoints ?? 0,
                    Microtransactions = [.. shopOwner?.Poe2Microtransactions ?? []],
                    Cosmetics = [.. character?.Poe2Cosmetics ?? []],
                    MysteryBoxes = [.. shopOwner?.Poe2MysteryBoxes ?? []],
                    CharacterSlots = shopOwner?.Poe2CharacterSlots ?? 0, CharacterSlotBase = accounts?.MaxCharacters ?? 0,
                    Guild = shopOwner?.Poe2Guild,
                    GuildStash = [.. shopOwner?.Poe2GuildStash ?? []],
                    Merchant = shopOwner?.Poe2Merchant,
                    Atlas = character?.Poe2Atlas,
                    CaravanStop = character?.Poe2CaravanStop,
                };
            }
            case "list":
            {
                var list = registry.List(req.Area, info.Character, info.League?.Name, info.League?.Ssf ?? false,
                        info.CharacterId?.ToString("N"))
                    .Select(i => new ControlInstance(i.Id, i.Created.ToUnixTimeSeconds(), (int)registry.TimeLeft(i).TotalSeconds, [.. i.Players]))
                    .ToList();
                return new ControlResponse { Ok = true, Area = req.Area, IsTown = registry.IsTown(req.Area), Instances = list };
            }
            case "transfer":
            {
                if (!_links.TryGetValue(info.Character, out var link))
                    return new ControlResponse { Ok = false, Error = $"{info.Character} has no login connection" };
                if (!TicketAllowed(link.Session, info.Character))   // before it is put into an instance that it gets no ticket for
                    return new ControlResponse { Ok = false, Error = $"{info.Character} is no longer in the league it logged in to" };
                AreaInstanceState? inst = req.Instance != 0
                    ? registry.EnterExisting(req.Instance, info.Character, info.League?.Name, info.League?.Ssf ?? false,
                        req.Area, info.CharacterId?.ToString("N"))
                    // The Gateway requests a fresh town with an explicit seed only for a capture tour.
                    : req.New ? registry.EnterNew(req.Area, info.Character, info.League?.Name, info.League?.Ssf ?? false,
                        info.CharacterId?.ToString("N"), req.Seed, allowTownSeed: true)
                    : registry.Enter(req.Area, info.Character, info.League?.Name, info.League?.Ssf ?? false,
                        info.CharacterId?.ToString("N"));
                if (inst is null) return new ControlResponse { Ok = false, InstanceGone = true, Error = $"instance {req.Instance} unavailable in this league" };
                // The Gateway hands the ticket to the client in 0x27: in game the client ignores login 0x14.
                uint ticket = NewTicket(link.Session, info.Character, inst);
                return new ControlResponse
                {
                    Ok = true, Area = inst.AreaHash, Instance = inst.Id, Seed = inst.Seed, IsTown = inst.IsTown, Ticket = ticket,
                };
            }
            case "set_level":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetLevel(info.Character, req.Level);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                // This ticket and the next ones (area changes) carry the new level.
                _tickets[req.Ticket] = info with { Level = req.Level };
                if (_links.TryGetValue(info.Character, out var link)) link.Session.CharacterLevel = req.Level;
                Console.WriteLine($"[auth] {info.Character} set to level {req.Level}");
                return new ControlResponse { Ok = true, Character = info.Character, Level = req.Level };
            }
            case "set_portrait":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetPortrait(info.Character, req.Portrait);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: portrait {req.Portrait}");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_passives":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetPassives(info.Character, req.Values ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: passives {(req.Values ?? []).Count}");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_trial":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                if (req.Session == 0 || req.Stash is not null || req.GuildStash is not null ||
                    req.SekhemasCheckpoint is { Length: > 65536 } ||
                    (req.Flags is null && req.Values is null && req.Items is null && req.Progress is null && req.SekhemasCheckpoint is null))
                    return new ControlResponse { Ok = false, Error = "invalid trial snapshot" };
                var r = accounts.SetTrial(info.Character, req.Items, req.Flags, req.Values, req.Progress, req.SekhemasCheckpoint);
                return r.Ok ? new ControlResponse { Ok = true, Character = info.Character }
                    : new ControlResponse { Ok = false, Error = r.Error.ToString() };
            }
            case "set_items":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetItems(info.Character, req.Items ?? [], req.Stash, req.GuildStash, req.Progress, req.SkillGems,
                    questFlags: req.Flags, passives: req.Values, merchant: req.Merchant, atlas: req.Atlas);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_stash_folders":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetStashFolders(info.Character, req.StashFolders ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: stash folders {(req.StashFolders ?? []).Count}");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_stash_tabs":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetStashTabs(info.Character, req.StashTabs ?? [], req.StashTabPoints);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: {(req.StashTabs ?? []).Count} bought stash tabs" +
                    (req.StashTabPoints is { } paid ? $", shop points {paid}" : ""));
                return new ControlResponse { Ok = true, Character = info.Character, ShopPoints = r.Value!.Poe2ShopPoints };
            }
            case "set_stash_settings":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetStashSettings(info.Character, req.StashSettings ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: settings of {(req.StashSettings ?? []).Count} stash tabs");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_shop":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetShop(info.Character, req.ShopPoints, req.Microtransactions ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: shop points {r.Value!.Poe2ShopPoints}, {(r.Value.Poe2Microtransactions ?? []).Count} microtransactions");
                return new ControlResponse
                {
                    Ok = true, Character = info.Character, ShopPoints = r.Value.Poe2ShopPoints,
                    Microtransactions = [.. r.Value.Poe2Microtransactions ?? []],
                };
            }
            case "set_character_slots":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetCharacterSlots(info.Character, req.CharacterSlots, req.ShopPoints);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: {r.Value!.Poe2CharacterSlots} bought character slots, shop points {r.Value.Poe2ShopPoints}");
                return new ControlResponse
                {
                    Ok = true, Character = info.Character, ShopPoints = r.Value.Poe2ShopPoints,
                    CharacterSlots = r.Value.Poe2CharacterSlots, CharacterSlotBase = accounts.MaxCharacters,
                };
            }
            case "set_mystery_boxes":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetMysteryBoxes(info.Character, req.MysteryBoxes ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: {(r.Value!.Poe2MysteryBoxes ?? []).Count} unopened mystery boxes");
                return new ControlResponse { Ok = true, Character = info.Character, MysteryBoxes = [.. r.Value.Poe2MysteryBoxes ?? []] };
            }
            case "set_guild":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetGuild(info.Character, req.Guild);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine(req.Guild is { } g ? $"[auth] {info.Character}: guild {g.Name} <{g.Tag}>, {g.Points} points, {g.Tabs} tabs"
                    : $"[auth] {info.Character}: no guild");
                return new ControlResponse { Ok = true, Character = info.Character, Guild = r.Value!.Poe2Guild };
            }
            case "set_gems":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetGems(info.Character, req.SkillGems ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: gems {(req.SkillGems ?? []).Count}");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_skill_slots":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetSkillSlots(info.Character, req.Values ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_skill_switches":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetSkillSwitches(info.Character, req.Values ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_last_area":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetLastArea(info.Character, new SavedAreaPoe2(req.Area, req.Seed));
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_caravan_stop":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetCaravanStop(info.Character, req.CaravanStop);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_atlas":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                if (req.Atlas is not { } atlas) return new ControlResponse { Ok = false, Error = "no atlas" };
                if (info.CharacterId is not Guid owner || req.AtlasCharacterId != owner)
                    return new ControlResponse { Ok = false, Error = "Atlas owner does not match this ticket" };
                var r = accounts.SetAtlas(info.Character, owner, atlas);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                var stored = r.Value!.Poe2Atlas!;
                Console.WriteLine($"[auth] {info.Character}: atlas seed {stored.Seed}, {stored.Completed.Count} nodes completed");
                return new ControlResponse { Ok = true, Character = info.Character, CharacterId = owner, Atlas = stored };
            }
            case "set_cosmetics":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetCosmetics(info.Character, req.Cosmetics ?? []);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: {(r.Value!.Poe2Cosmetics ?? []).Count} worn cosmetics");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_weapon_set":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetWeaponSet(info.Character, req.WeaponSet);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "set_hardcore_death":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                if (info.League is not { Hardcore: true } source) return new ControlResponse { Ok = false, Error = "not in a Hardcore league" };
                var r = accounts.SetHardcoreDeath(info.Character, source);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                // The session's last saves come with this ticket still. It leads to no other area: the login is the old league's.
                _tickets[req.Ticket] = info with { League = source with { Name = r.Value!.League, Hardcore = false, HardcoreParent = "" } };
                Console.WriteLine($"[auth] {info.Character} died in {source.Name}: now in {r.Value.League}");
                return new ControlResponse { Ok = true, Character = info.Character, League = r.Value.League };
            }
            case "set_progress":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var r = accounts.SetProgress(info.Character, req.Experience, req.Gold);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                return new ControlResponse { Ok = true, Character = info.Character, Experience = req.Experience, Gold = req.Gold };
            }
            case "set_quest_flags":
            case "set_waypoints":
            {
                if (accounts is null) return new ControlResponse { Ok = false, Error = "no account store" };
                var list = req.Flags ?? [];
                var r = req.Op == "set_quest_flags" ? accounts.SetQuestFlags(info.Character, list) : accounts.SetWaypoints(info.Character, list);
                if (!r.Ok) return new ControlResponse { Ok = false, Error = r.Error.ToString() };
                Console.WriteLine($"[auth] {info.Character}: {(req.Op == "set_quest_flags" ? "quest flags" : "waypoints")} {list.Count}");
                return new ControlResponse { Ok = true, Character = info.Character };
            }
            case "leave":
                if (_latest.TryGetValue(info.Character, out uint latest) && latest != req.Ticket
                    && _tickets.TryGetValue(latest, out var now) && now.Instance == info.Instance)
                    return new ControlResponse { Ok = true };
                registry.Leave(info.Instance, info.Character);
                if (registry.Get(info.Instance) is { EmptySince: not null } empty)
                    Console.WriteLine($"[auth] {info.Character} left instance {empty.Id} empty: gone in {registry.TimeLeft(empty).TotalMinutes:0.0} min");
                return new ControlResponse { Ok = true };
            default:
                return new ControlResponse { Ok = false, Error = $"unknown op {req.Op}" };
        }
    }
}
