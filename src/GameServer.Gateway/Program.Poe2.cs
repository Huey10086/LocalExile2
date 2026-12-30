using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The PoE2 lockstep client needs a server frame every 33 ms.
partial class Program
{
    // What the Gateway enters a PoE2 client with: Auth's area and character for the ticket, with the character's quest
    // flags (QuestFlags Ids) and activated waypoints (WorldAreas Ids).
    sealed record Poe2Ticket(ushort Area, uint Seed, ulong Instance, string Character, CharacterClass Class, int Level,
        Poe2VendorStocks VendorStocks, IReadOnlyList<string> QuestFlags, IReadOnlyList<string> Waypoints, IReadOnlyList<int> Passives, uint Experience = 0, uint Gold = 0,
        IReadOnlyList<int>? Gems = null, IReadOnlyList<SavedItem>? Items = null,
        IReadOnlyList<int>? SkillSlots = null, byte WeaponSet = 0, IReadOnlyList<SavedItem>? Stash = null,
        IReadOnlyList<SavedStashFolder>? StashFolders = null, uint ShopPoints = 0, IReadOnlyList<uint>? Microtransactions = null,
        IReadOnlyList<SavedCosmeticPoe2>? Cosmetics = null, IReadOnlyList<SavedStashTab>? StashTabs = null,
        IReadOnlyList<uint>? MysteryBoxes = null, int CharacterSlots = 0, int CharacterSlotBase = 0)
    {
        /// <summary>The character's account and id, its guild (null: none) and the guild stash's items (wave 60).</summary>
        public string? Account { get; init; }
        public Guid? CharacterId { get; init; }
        /// <summary>What this Gateway's memory of the character goes by, never the name: a renamed character keeps it, and a
        /// new one with a deleted one's name does not get it.</summary>
        public string MemoryKey => CharacterId?.ToString("N") ?? Character;
        public SavedGuild? Guild { get; init; }
        public IReadOnlyList<SavedItem>? GuildStash { get; init; }
        /// <summary>The account's stash tab settings: order, affinities, public.</summary>
        public IReadOnlyList<SavedStashTabSettings>? StashSettings { get; init; }
        /// <summary>The account's Earnings and Sales History (null: none saved).</summary>
        public SavedMerchant? Merchant { get; init; }
        /// <summary>The character's endgame Atlas (wave 105; null: none saved).</summary>
        public SavedAtlasPoe2? Atlas { get; init; }
        /// <summary>Auth's number for this load, sent with every inventory save.</summary>
        public ulong Session { get; init; }
        /// <summary>The persistent skills' switches as saved; null: a save from before they were kept.</summary>
        public IReadOnlyList<int>? SkillSwitches { get; init; }
        public string? SekhemasCheckpoint { get; init; }
        /// <summary>The character is in a Hardcore league.</summary>
        public bool Hardcore { get; init; }
        /// <summary>The area the character's caravan stands by ("set_caravan_stop"); null: none saved.</summary>
        public string? CaravanStop { get; init; }
        /// <summary>The socketed gems as saved (<c>Gems</c> has their rows); null: a save that only has the rows.</summary>
        public IReadOnlyList<SavedGem>? SavedGems { get; init; }

        /// <summary>The quest flags the instance was made with (its level: <see cref="Poe2Areas.Area.AtLevel"/>).</summary>
        public IReadOnlyList<string>? AreaFlags { get; init; }
        /// <summary>When the instance was made, and how long Auth keeps it once it is empty.</summary>
        public long Created { get; init; }
        public TimeSpan Lifetime { get; init; }
    }

    // Which explored map the client takes back, kept across restarts as the client's file is.
    static readonly Lazy<Poe2MapChecks> Poe2MapNumbers = new(() =>
        new(Path.Combine("data", "poe2-map-numbers.json"), line => Console.WriteLine($"[gateway] {line}")));

    // Game_POE2_TRACE=1 logs every decrypted client chunk (its first 48 bytes), to map new C→S messages.
    static bool Poe2Trace = Environment.GetEnvironmentVariable("Game_POE2_TRACE") == "1";

    // The client build's message ids, as shifts from the code's (Poe2WireIds): Game_POE2_ID_SHIFTS
    // gives others ("2f1:3": hex first id, shift; "0:0" for none), to find the ids of a new build.
    static readonly Poe2WireIds Poe2Ids = Environment.GetEnvironmentVariable("Game_POE2_ID_SHIFTS") is { Length: > 0 } shifts
        ? Poe2WireIds.Parse(shifts)
        : Poe2WireIds.Client;

    // The server mods (Agents/docs/modding.md), from the mods folder or the one Game_POE2_MODS names (0: none).
    static GameServer.Core.Modding.ModHost? Poe2Mods;

    static async Task<int> RunPoe2Gateway(int port, InstanceKeyring keyring)
    {
        Console.WriteLine($"[gateway] PoE2 profile {GameServer.Core.Protocol.Poe2Build.Profile}");
        if (Poe2DataBuild.Refusal(Path.Combine("data", "poe2")) is { } otherData)
        {
            Console.Error.WriteLine($"[gateway] {otherData}");
            return 2;
        }
        var bind = IPAddress.Parse(Environment.GetEnvironmentVariable("Game_BIND") ?? "127.0.0.1");
        if (!IPAddress.IsLoopback(bind))
        {
            Console.Error.WriteLine("[gateway] PoE2 requires a loopback Game_BIND.");
            return 2;
        }
        var listener = new TcpListener(bind, port);
        listener.Start();
        Console.WriteLine($"[gateway] PoE2 client: listening on {bind}:{port}");
        if (RollDataMissing(InstanceSessionPoe2.RollAvoidsHits, Poe2HitTypes.Shared) is { } rollData) Console.WriteLine(rollData);
        // The server's own level generation against every captured Act 1 area (in the background; drift shows in the log).
        var levels = ServerLevelsPoe2.Shared;
        _ = Poe2BuffTable.Value;   // read now: its warning belongs to the start
        // A misspelt name would open nothing: say what is open.
        if (InstanceSessionPoe2.UntriedDefault is { Count: > 0 } open)
            Console.WriteLine($"[gateway] poe2 untried, open (Game_POE2_UNTRIED): {string.Join(", ", open.Where(IsUntried))}; no such name: {string.Join(", ", open.Where(n => !IsUntried(n)))}");
        static bool IsUntried(string name) => InstanceSessionPoe2.UntriedNames.Concat(InstanceSessionPoe2.UntriedOnlyByName).Contains(name, StringComparer.OrdinalIgnoreCase);
        Console.WriteLine($"[gateway] poe2 levels: {levels.Policy} (Game_POE2_SERVER_LEVELS: 1 prefers the generator, 0 turns it off)");
        if (Environment.GetEnvironmentVariable("Game_POE2_LEVEL_CHECK") != "0") _ = levels.CheckCaptures();
        var questData = Poe2QuestTables.Value;
        var gemData = Poe2GemTable.Value;
        Console.WriteLine($"[gateway] {questData.Definitions.Count} quests, {questData.Definitions.Values.Sum(q => q.States.Length)} stages, " +
            $"{gemData.Count} gems, {gemData.ClientTables.Counts.GetValueOrDefault("ActiveSkills")} active skills, " +
            $"{gemData.ClientTables.Counts.GetValueOrDefault("GrantedEffects")} effects");
        Poe2Mods = GameServer.Core.Modding.ModHost.Load(Environment.GetEnvironmentVariable("Game_POE2_MODS") is { Length: > 0 } mods ? mods : "mods",
            line => Console.WriteLine($"[gateway] mod {line}"));
        using var modHost = Poe2Mods;
        modHost.Watch();
        StartPoe2LaterActs();   // wave 90, Game_POE2_LATER_ACTS=1
        Poe2GroundEffects.Default.ModelExists = ServerLevelsPoe2.GameFileExists;
        StartPoe2Endgame();     // wave 105, Game_POE2_ENDGAME=1
        using var cts = new CancellationTokenSource();
        using var localStop = GameServer.Core.Diagnostics.LocalStop.Listen(cts);
        void OnCancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; cts.Cancel(); }
        Console.CancelKeyPress += OnCancel;
        GameServer.Core.Protocol.Instance.KeptCheck.Start(Environment.GetEnvironmentVariable("Game_POE2_KEPT_CHECK"), Console.WriteLine);
        StartPoe2WarmUp();      // Program.Poe2WarmUp.cs
        StartPoe2StageCheck();  // Program.Poe2Stage.cs
        StartPoe2SaveFieldsCheck(cts.Token);   // Program.Poe2SaveFields.cs
        var toldAuth = TellPoe2AuthOfStart(InstanceControl.Port);   // Program.Poe2SaveFields.cs
        var sessions = new Poe2GatewaySessions(cts, Console.Error.WriteLine);
        bool drained;
        // Windows timers tick every 15.6 ms unless a process asks for finer: the 33 ms frames then came 31 or 46 ms
        // apart, and the lockstep client, which moves a frame at a time, hitched (measured 2026-11-29).
        bool fineTimer = OperatingSystem.IsWindows() && timeBeginPeriod(1) == 0;
        try
        {
            await toldAuth;   // before the first player: it takes everybody out of the instances
            while (!cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await GameServer.Core.Diagnostics.LocalAccept.NextAsync(listener.AcceptTcpClientAsync, "gateway", cts.Token); }
                catch (OperationCanceledException) { break; }
                catch (SocketException e)
                {
                    // A connection reset before it was accepted: the listener goes on.
                    Console.WriteLine($"[gateway] accept failed: {e.Message}");
                    continue;
                }
                sessions.Run(stop => HandlePoe2Async(client, keyring, stop));
            }
        }
        finally
        {
            try
            {
                listener.Stop();
                // The local adapter waits ten seconds for Gateway before stopping Auth.
                drained = await sessions.StopAsync(TimeSpan.FromSeconds(8));
            }
            finally
            {
                Console.CancelKeyPress -= OnCancel;
                if (fineTimer) _ = timeEndPeriod(1);
            }
        }
        if (!drained) return 1;
        Console.WriteLine("[gateway] stopped");
        return 0;
    }

    [DllImport("winmm.dll")]
    static extern uint timeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll")]
    static extern uint timeEndPeriod(uint milliseconds);

    // A client that has not sent its opening by then is dropped; unread client bytes above the cap close the connection.
    static readonly TimeSpan Poe2OpeningTimeout = TimeSpan.FromSeconds(10);
    const int Poe2UnreadCap = 64 * 1024;
    static readonly TimeSpan Poe2EndTimeout = TimeSpan.FromSeconds(2);   // for the client to close after the reason

    static readonly Poe2LiveSessions Poe2Live = new();

    // The client's table for the latency answers (Poe2LatencyAnswers), read once it is there.
    internal static byte[]? Poe2LatencyMask;

    static async Task HandlePoe2Async(TcpClient client, InstanceKeyring keyring, CancellationToken stop)
    {
        string remote = "?";
        string reason = "closed by the client";
        Poe2InventorySaves? inventorySaves = null;
        Poe2AtlasSaves? atlasSaves = null;
        Task frameLoop = Task.CompletedTask;
        Action? flushFlasks = null;
        Action<bool>? leaveInstance = null;   // wave 107; whether everything was saved
        uint entered = 0;   // the ticket whose character Auth has in the instance
        Poe2LiveSessions.Entry? live = null;
        bool transferred = false, replaced = false;
        Poe2ProtocolLog.Connection? protocolLog = null;
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var playing = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);   // the frames; a write of theirs is never cut off by it
        // Keep the connection open until Auth has finished the pending writes: a close answers Exit to Character Selection.
        // A new session invalidates the old session's save generation.
        using (client)
        {
            try
            {
                remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
                client.NoDelay = true;
                Console.WriteLine($"[gateway] CONNECT {remote} (PoE2)");
                var stream = client.GetStream();   // owned and disposed by client after the finally block
                var buffer = new byte[8192];
                var pending = new List<byte>();
                InstanceOpeningPoe2? opening = null;
                using (var openingTime = CancellationTokenSource.CreateLinkedTokenSource(closed.Token))
                {
                    openingTime.CancelAfter(Poe2OpeningTimeout);
                    while (opening is null)
                    {
                        int n = await stream.ReadAsync(buffer, openingTime.Token);
                        if (n == 0) return;
                        pending.AddRange(buffer.AsSpan(0, n));
                        opening = InstanceOpeningPoe2.TryRead([.. pending]);
                    }
                }
                Console.WriteLine($"[gateway] {remote} PoE2 opening: ticket=0x{opening.Ticket:x8} address=0x{opening.Address:x8} " +
                    $"digest={Convert.ToHexString(opening.Digest)} time={opening.Time} flag={opening.Flag}");
                if (await ResolvePoe2Ticket(remote, opening.Ticket) is not { } ticket)
                {
                    // No made-up character: Auth would take its saves for the real one's. Auth put that one in the instance
                    // when it gave the ticket out.
                    (entered, reason) = (opening.Ticket, "ticket not resolved");
                    return;
                }
                var save = Poe2InventorySaves.InSession(ticket.Session, (request, token) => InstanceControl.CallAsync(request, ct: token));
                if (Poe2Endgame.Enabled && ticket.CharacterId is Guid owner)
                {
                    atlasSaves = new(opening.Ticket, owner, ticket.Character, save, error =>
                        {
                            Console.WriteLine($"[gateway] {remote} {error}, closing the session");
                            closed.Cancel();
                        });
                    if (!await atlasSaves.Reconnect(ticket.Atlas)) { (entered, reason) = (ticket.Session == 0 ? 0 : opening.Ticket, "Atlas save failed"); return; }
                }
                inventorySaves = new(opening.Ticket, save, error =>
                {
                    Console.WriteLine($"[gateway] {remote} inventory save failed ({error}), closing the session");
                    closed.Cancel();
                });
                // A session that sent its player on to the next area is left to the client, which closes it itself.
                if (ticket.Session != 0)
                    live = Poe2Live.Enter(ticket.Character, ticket.Session, () =>
                    {
                        if (transferred) return;
                        replaced = true;
                        try { closed.Cancel(); }
                        catch (ObjectDisposedException) { }   // it ended meanwhile
                    });
                var (area, instance) = (ticket.Area, ticket.Instance);
                string instanceKey = Poe2InstanceKey(area, instance, ticket.Created);
                if (ticket.Session != 0) entered = opening.Ticket;
                // What belongs to the instance she left stays there, and this one's is hers again (before anybody reads her flags).
                var instanceFlags = Poe2InstanceFlags.Enabled ? Poe2InstanceFlags.Of(Poe2GemTable.Value.ClientTables) : null;
                if (instanceFlags is not null)
                    ticket = ticket with { QuestFlags = [.. Poe2FlagsOfInstances.Enter(instanceKey, ticket.MemoryKey, Poe2Areas.ByHash(area)?.Town == true, ticket.QuestFlags, instanceFlags)] };
                // An open map is served as it was checked before its waystone was taken (PreparePoe2Map). Else a seed that stops the
                // generator is replaced before the client hears of it. The capture tour keeps its own.
                var prepared = atlasSaves is null ? null : PreparedFor(ticket.MemoryKey, area, ticket.Seed, instance);
                uint seed = prepared is null && Poe2TourState.Value is null ? await ServerLevelsPoe2.Shared.PlayableSeed(Poe2AreaId(area), ticket.Seed) : ticket.Seed;
                // The area's walk grid and objects: its capture, or the server's own generation (ServerLevelsPoe2),
                // which the transfer started already (TransferPoe2).
                var areaData = prepared is null ? LoadPoe2Layout(Poe2AreaId(area), seed) : Task.FromResult(prepared.Layout);
                var areaRow = Poe2Areas.ByHash(area)?.AtLevel(ticket.AreaFlags ?? ticket.QuestFlags);

                var ciphers = keyring.Ciphers(opening.Ticket);
                // Without the table the client's ticks stay unanswered and its F1 network graph climbs.
                var latency = (Poe2LatencyMask ??= Poe2LatencyAnswers.LoadMask()) is { } mask
                    ? new Poe2LatencyAnswers(keyring.Key(opening.Ticket), mask) : null;
                if (latency is null)
                    Console.WriteLine($"[gateway] {remote} no {Poe2LatencyAnswers.DefaultPath} or {Poe2LatencyAnswers.SideStreamPath}: the F1 network graph does not work (scripts/re/poe2/client_constants.py or side_stream.py)");
                var gate = new SemaphoreSlim(1, 1);
                var silence = new Poe2ClientSilence();
                static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                // The id as the client's build numbers it, encrypted in wire order (the caller holds the gate).
                byte[] Seal(byte[] message, string? log)
                {
                    message = Poe2Ids.ToWire(message);
                    if (log is not null)
                    {
                        Console.WriteLine($"[gateway] {remote} => {log}");
                        silence.Sent(Now(), log);
                    }
                    ciphers.Send.Process(message);
                    return message;
                }
                async Task Send(byte[] message, string? log)
                {
                    await gate.WaitAsync(closed.Token);
                    try { await stream.WriteAsync(Seal(message, log), closed.Token); }
                    finally { gate.Release(); }
                }
                // Messages that must reach the client together (a frame's work and its end, an answer framed by
                // Poe2FrameClock.Flush): built under the gate, so the frame lengths are worked out in wire order, and
                // written in one go.
                var frames = new Poe2Frames();
                async Task SendBatch(Func<IEnumerable<(byte[] Message, string? Log)>> build)
                {
                    await gate.WaitAsync(closed.Token);
                    try
                    {
                        var wire = new List<byte>();
                        foreach (var (message, log) in build()) wire.AddRange(Seal(message, log));
                        if (wire.Count > 0) await stream.WriteAsync(wire.ToArray(), closed.Token);
                    }
                    finally { gate.Release(); }
                }

                // 0x11 goes in plaintext; everything after it is encrypted, the client's bytes after its opening too.
                await stream.WriteAsync(InstanceProtocolPoe2.StartEncryption(), closed.Token);
                // Wave 105 (Game_POE2_ENDGAME=1): the character's Atlas, and the waystone run of the map it entered, whose
                // tier sets the area's level (0: the client takes WorldAreas').
                // A character Auth knows without a saved Atlas has no open map either (its first one may have failed to save).
                var savedAtlas = ticket.Atlas ?? (ticket.Session == 0 ? null : new SavedAtlasPoe2(0, []));
                var mapRun = atlasSaves is null ? null : Poe2EndgameRun(remote, ticket.Character, savedAtlas, area, ticket.Seed, instance,   // Auth's seed: PlayableSeed may serve another
                    ticket.MemoryKey);
                areaRow = Poe2Endgame.AtLevel(areaRow, mapRun);
                uint worldMapSeed = Poe2MapChecks.Enabled && !Poe2MapWorld.Set && Poe2Areas.ByHash(area) is { } visited
                    ? Poe2MapNumbers.Value.For(visited, ticket.MemoryKey, instance, ticket.Created) : 0;
                await Send(Poe2AreaInstance(area, seed, instance, ticket.QuestFlags, Poe2QuestObjectTypes.Value, areaRow, worldMapSeed).Encode(),
                    $"0x1e area 0x{area:x4} seed {seed} instance {instance} map number 0x{worldMapSeed:x8}");
                Poe2OldConnections.Arrived(opening.Ticket);

                var row = Poe2Classes.Of(ticket.Class);
                // The client derives no life or mana from the attributes: the final values go in the Stats, full pools.
                // The quest flags' permanent stats (QuestStaticRewards: a Spirit Draught's spirit ...) count as the passives' do.
                var sheet = Poe2CharacterStats.For(row, ticket.Level, [.. Poe2PassiveNodes.Value.ModifiersOf(ticket.Passives, ticket.WeaponSet, Poe2PassiveTreeTable.Value, row.Index),
                    .. Poe2QuestTables.Value.RewardStats(ticket.QuestFlags),
                    .. Poe2MoveSpeedPercent != 0 ? new[] { ("base_movement_velocity_+%", 0xadu, Poe2MoveSpeedPercent) } : []]);
                if (Poe2PassiveNodes.Value.Count == 0)
                    Console.WriteLine($"[gateway] {remote} no {Poe2Passives.DefaultPath}: passives grant nothing (scripts/re/poe2/passives.py)");
                Console.WriteLine($"[gateway] {remote} {ticket.Character}: level {ticket.Level} {ticket.Class} ({row.ObjectType}), "
                    + $"life {sheet.MaximumLife}, mana {sheet.MaximumMana}");
                // The PoE2 level start needs data/tables/ExperienceLevels.json;
                // without it the experience is 0, the client shows level 1 and kills level nobody up.
                var tour = Poe2TourState.Value;
                if (Poe2Walkmap.Recording || tour is not null) Poe2Announce(area, seed);
                var floorCleared = Poe2AreaId(area) == TrialFloor && ticket.QuestFlags.Contains(Poe2PassiveTree.FirstTrialFlag) &&
                    ticket.QuestFlags.Contains("Sanctum-KillFloorBossCompleted");
                bool trialsEnabled = TrialRoutesEnabled;
                var trials = trialsEnabled && TrialArea(Poe2AreaId(area));
                var sessionArea = areaRow;
                if (trials && TrialExpeditionsEnabled) sessionArea = TrialSessionArea(sessionArea, ticket.QuestFlags);
                bool trialDrops = !trials && TrialExpeditionsEnabled && tour is null &&
                    Poe2Areas.ByHash(area) is { Town: false } dropArea && (mapRun?.Level ?? dropArea.Level) >= 60;
                var attempt = trials && (Poe2AreaId(area) == Poe2ChaosTrial.Arena || GenerateTrialFloor(Poe2AreaId(area)));
                var layout = await areaData;
                var (exits, objects) = Poe2Layout(remote, area, seed, layout);
                var serverObjects = Poe2AreaServerObjects(remote, area,
                    Poe2WithTileNpcs(remote, area, Poe2WithQuestObjects(remote, area, objects, layout), layout), areaRow?.Level, Poe2InstanceMemory.Altars(instanceKey));   // wave 102; the tiles' glyphs
                serverObjects = Poe2SwitchDoors.Served(serverObjects, Poe2SwitchesUsed(instanceKey));
                var crowbellPlaces = Poe2Bosses.Enabled && Poe2CrowbellArena.Enabled
                    ? Poe2CrowbellArena.Of([.. (layout.Objects ?? []).Select(o => (o.Type, o.X, o.Y)), .. layout.Points.Select(o => (o.Name, o.X, o.Y))]) : null;
                bool crowbellDead = crowbellPlaces is null || Poe2KilledBosses.In(instanceKey).Any(k => k.Split('#')[0] == Act1BossScripts.Crowbell);
                serverObjects = Poe2CrowbellArena.Served(serverObjects, crowbellDead);
                serverObjects = Poe2ArenaDoors.Served(serverObjects, !Poe2Bosses.Enabled || Poe2KilledBosses.In(instanceKey).Any(k => k.Split('#')[0] == Act1BossScripts.Executioner));
                // Before anybody reads the walk grid: the player's walk, the monsters' and minions', the packs, the drops and the chests.
                layout = Poe2ClosedBySent(remote, Poe2AreaId(area), layout, serverObjects);
                if (tour is null)
                    layout = Poe2ClosedByChests(remote, Poe2AreaId(area), layout, Poe2StandingChests(objects, layout, Poe2ChestTable.Value, Poe2ChestsOn, Poe2QuestObjectsOn), Poe2ChestTable.Value,
                        ServerLevelsPoe2.HullOf, Environment.GetEnvironmentVariable("Game_POE2_SENT_HULLS"));
                layout = WithTrialRoomsOnOpenGround(layout);   // the crystals stand in the ground they close
                var walkable = Poe2Walkability(remote, area, seed, layout);
                exits = Poe2CaravanExits(remote, opening.Ticket, ticket.CaravanStop, area, objects, exits);   // wave 90, 99
                ticket = Poe2EnterCaravan(remote, opening.Ticket, ticket, area, inventorySaves);
                bool login = !Poe2Areas.CameFrom.ContainsKey(opening.Ticket);   // Poe2Spawn takes the entry
                var lit = Poe2Checkpoints.Enter(ticket.Character, area, instance, login);
                // An area without a level, or not served, sends the player on to a town once the client is in it: that is no visit.
                var rescue = Poe2Rescue(remote, area, layout, login,
                    chosen: tour is not null || Environment.GetEnvironmentVariable("Game_POE2_START_AREA") is { Length: > 0 });
                var spawn = Poe2Spawn(remote, opening.Ticket, area, exits, objects, walkable, layout.Points,
                    Poe2ScriptedWays.ComesBeforeTheZiggurat(Poe2AreaId(area), ticket.QuestFlags.ToHashSet(StringComparer.Ordinal)) ? Poe2ScriptedWays.BeforeTheZiggurat : null,
                    prepared?.Spawn);
                if (layout.Sekhemas is { } route) spawn = floorCleared ? route.RewardLanding : layout.TrialRooms.FirstOrDefault()?.Entry ?? route.Entry;
                // The tour only waits for the client's capture: no monsters on the way.
                // Wave 107: a map's instance, with Game_POE2_PROGRESSION_RULES=1 every one, keeps its monsters (the killed ones stay dead).
                if (prepared is not null) Poe2KeepPlaced(PreparedKey(area, ticket.Seed), instanceKey);
                (IReadOnlyList<Poe2Monster> monsters, Poe2InstanceMonsters.Visit? monsterVisit) = tour is not null
                    ? ([], null) : attempt
                    ? (Poe2AreaMonsters(remote, area, seed, objects, layout, spawn, exits, instanceKey, mapRun, sessionArea?.Level, ticket.Class, serverObjects), null)
                    : Poe2InstanceMonstersFor(remote, areaRow, instanceKey, ticket.Lifetime, () => prepared?.Monsters ??
                        [.. Poe2AreaMonsters(remote, area, seed, objects, layout, spawn, exits, instanceKey, mapRun, areaRow?.Level, ticket.Class, serverObjects),
                            .. Poe2BuriedMonsters(remote, area, Poe2BuriedTargets(area, seed, instance, objects, layout), layout, areaRow?.Level)],
                        keepForMap: prepared is not null);
                // The strongboxes are drawn with the monsters: from here on they are walls too, for the chests' places, the walks and the shots.
                if (Poe2StrongboxWalls && tour is null && Poe2Strongboxes.Enabled)
                {
                    layout = Poe2ClosedByStrongboxes(layout, Poe2PlacedStrongboxes.GetValueOrDefault(instanceKey) ?? []);
                    walkable = layout.Walkable ?? walkable;
                }
                var questFlagSet = new HashSet<string>(ticket.QuestFlags, StringComparer.Ordinal);
                if (floorCleared && layout.Sekhemas is not null) monsters = [];
                if (trials && Poe2AreaId(area) == "G2_13")
                    serverObjects = [.. serverObjects.Select(o => InstanceSessionPoe2.PrepareRelicDevice(o, questFlagSet, TrialChallengesEnabled))];
                // Chests and breakables (wave 68), only with Game_POE2_CHESTS=1: the level's (a capture's or a generated
                // level's placed objects) and the area's pool scattered.
                var chaosRooms = trials && TrialExpeditionsEnabled && tour is null && Poe2AreaId(area) == Poe2ChaosTrial.Arena
                    ? ChaosExpeditionRooms(layout) : null;
                var chests = tour is null
                    ? Poe2InstanceChests(instanceKey, () => Poe2AreaChests(remote, area, seed, instance, Poe2ChestPlaces(objects, layout), layout,
                        [spawn, .. exits.Select(e => (e.GridX, e.GridY))],
                        [.. monsters.Select(m => (m.Object.GridX, m.Object.GridY)), .. serverObjects.Select(o => (o.GridX, o.GridY))]))
                    : [];
                // What lies buried at Plunder's Point, Game_POE2_EXPLOSIVES=1: the same places for every entry into the instance.
                var buried = tour is null ? Poe2BuriedTargets(area, seed, instance, objects, layout) : [];
                chests = [.. chests, .. Poe2BuriedChests(buried)];
                if (tour is null) chests = [.. chests, .. Poe2QuestChests(remote, area, layout, questFlagSet, row.Index, Poe2StartingGemItem(row.ObjectType))];   // wave 102
                if (tour is null) chests = [.. chests, .. Poe2InstanceCampChests(instanceKey, layout, monsters)];
                // Last, so that the opened chests' places in the list stay.
                if (tour is null && Poe2Strongboxes.Enabled)
                    chests = [.. chests, .. (Poe2PlacedStrongboxes.GetValueOrDefault(instanceKey) ?? []).Select(b => Poe2Strongboxes.ObjectOf(b, Poe2ChestTable.Value)).OfType<ChestObjectPoe2>().Select(b => b with { Blocking = Poe2StrongboxWalls })];
                int levels = serverObjects.Count();
                if (chaosRooms?.Chest is { } chaosChest) chests = [.. chests, chaosChest];
                if (tour is null) serverObjects = [.. serverObjects, .. Poe2PrisonObjects(instanceKey)];
                if (tour is null) serverObjects = [.. serverObjects, .. Poe2ShrineObjects(remote, Poe2AreaId(area), instanceKey, layout, [spawn, .. exits.Select(e => (e.GridX, e.GridY))],
                    [.. monsters.Where(m => !m.Dormant).Select(m => (m.Object.GridX, m.Object.GridY)), .. serverObjects.Select(o => (o.GridX, o.GridY)), .. chests.Select(c => (c.GridX, c.GridY))])];
                // What was placed since the level's own were closed, before the session takes the grids.
                layout = Poe2ClosedByPlaced(remote, Poe2AreaId(area), layout, serverObjects.Skip(levels), ServerLevelsPoe2.ClosingOf, Environment.GetEnvironmentVariable("Game_POE2_SENT_HULLS"));
                // The Devourer's bodies close the ground as the fight goes on. (Before the doors: they open the grids they were given.)
                if (monsters.Any(m => m.VarietyId == Act1BossScripts.Devourer)) layout = layout.WithOwnGrids();
                // The last: opening a door writes into the grids the session reads. The packs were drawn on the open ground, behind the door too.
                (layout, serverObjects, var doorGrounds) = Poe2ClosedByDoors(layout, serverObjects, ServerLevelsPoe2.HullOf, tour is null && Poe2QuestBlocking.Enabled);
                serverObjects = Poe2CrowbellArena.OutIsOpen(serverObjects, doorGrounds);
                // The arenas' fields come and go in the same grids: a second copy would leave the doors' ground in the first.
                (layout, var arenaFields) = Poe2ArenaFields(layout, serverObjects, Poe2FieldHull, tour is null && Poe2QuestBlocking.Enabled && Poe2ArenaDoors.Enabled, own: doorGrounds.Count > 0);
                walkable = layout.Walkable ?? walkable;
                serverObjects = Poe2ArenaTests.WithPassed([.. serverObjects], Poe2ArenaTests.In(Poe2AreaId(area), objects), questFlagSet);
                // The quest tables (data/poe2/quests.json): without them the flags are kept but never reach the client,
                // and the World panel knows no waypoint.
                if (Poe2QuestTables.Value.FlagCount == 0)
                    Console.WriteLine($"[gateway] {remote} no {Poe2Quests.DefaultPath}: quest flags not sent, no waypoint travel (scripts/re/poe2/quests.py)");
                Console.WriteLine($"[gateway] {remote} {ticket.Character}: {ticket.QuestFlags.Count} quest flags, waypoints " +
                    (ticket.Waypoints.Count == 0 ? "none" : string.Join(", ", ticket.Waypoints)));
                // The class's starting weapon in the main hand (data/poe2/item-types.json), swung with Default
                // Attack, and the dodge roll; the main hand's stats go in the player's stats too. The session gives the
                // weapon only to a new character (no items saved yet), and makes the player again for saved
                // equipment (InstanceSessionPoe2.Equipment.cs, wave 39).
                var weapon = Poe2Items.StartingWeapon(Poe2ItemTypes.Value, row.Index);
                var grants = LoginGemGrants(Poe2CampaignStart, Poe2GemsOn, Poe2UncutGem);
                var session = new InstanceSessionPoe2(new PlayerObjectPoe2(spawn.X, spawn.Y,
                    Life: (uint)sheet.MaximumLife, Mana: (uint)sheet.MaximumMana, EnergyShield: (uint)sheet.MaximumEnergyShield,
                    Stats: [.. sheet.Stats, .. Poe2StartingSkills.MainHandStats(row, weapon)],
                    Name: ticket.Character, ClassRow: row.Index, Experience: Math.Max(Poe2Experience.ExperienceFor(ticket.Level), ticket.Experience),
                    // With the gem table, which has the additional stat sets of the Duelist's and the Sorceress's first
                    // weapons: a record without them misaligns the client's reader (Poe2StartingSkills.ExtraStatSets).
                    Skills: [.. Poe2StartingSkills.For(row, weapon, gems: Poe2GemTable.Value, characterLevel: ticket.Level),
                        .. InstanceGemsPoe2.Skills(Poe2GemTable.Value, ticket.Gems ?? [], InstanceGemsPoe2.HandOf(Poe2StartingSkills.For(row, weapon)))],
                    Visible: weapon is null ? null : [Poe2Items.Visible(weapon)],
                    // The flags the character already has: without them the 0x2f9 after the entry turns them all on at
                    // once, which the client can take for quests that just advanced.
                    QuestFlags: [.. Poe2QuestTables.Value.FlagRows([.. ticket.QuestFlags ?? [], .. Poe2ExtraQuestFlags])]),
                    objectType: row.ObjectType, walkable: walkable,
                    walkSpeed: DirectionWalk.DefaultSpeed * (10000 + sheet.MovementPermyriad) / 10000.0, extraMovementPercent: Poe2MoveSpeedPercent, exits: exits, monsters: monsters,
                    minion: Poe2Minion(remote, (byte)Math.Clamp(ticket.Level, 1, 100)), minionAt: level => Poe2Minion(remote, level),
                    levelStarts: Poe2Experience.LevelStarts, onLevel: level => SavePoe2Level(remote, inventorySaves, level),
                    itemTypes: Poe2ItemTypes.Value, weapon: weapon, serverObjects: serverObjects,
                    questFlags: [.. ticket.QuestFlags ?? [], .. Poe2ExtraQuestFlags], waypoints: ticket.Waypoints, quests: Poe2QuestTables.Value, area: sessionArea,
                    onQuestFlags: flags => {
                        if (instanceFlags is not null) Poe2FlagsOfInstances.Note(instanceKey, ticket.MemoryKey, flags, instanceFlags);
                        if (trialsEnabled) inventorySaves.SaveTrialFlags(flags);
                        else SavePoe2List(remote, inventorySaves, "set_quest_flags", flags);
                    },
                    onWaypoints: list => SavePoe2List(remote, inventorySaves, "set_waypoints", list),
                    passives: ticket.Passives, onPassives: nodes => {
                        if (trialsEnabled) inventorySaves.SaveTrialPassives(nodes);
                        else SavePoe2Passives(remote, inventorySaves, nodes);
                    },
                    questPassivePoints: Poe2QuestPassivePoints, passiveNodes: Poe2PassiveNodes.Value,
                    gold: ticket.Gold == 0 ? Poe2StartingGold : ticket.Gold,
                    onProgress: inventorySaves.SaveProgress,
                    gems: Poe2GemsOn ? ticket.Gems : null, savedGems: Poe2GemsOn ? ticket.SavedGems : null, onGems: gems => SavePoe2Gems(remote, inventorySaves, gems), gemTable: Poe2GemTable.Value,
                    startingGem: grants.Socketed, startingUncutGem: grants.Uncut, items: ticket.Items, onItems: items => inventorySaves.Save(items),
                    startingFlasks: Poe2FlasksOn,
                    skillSlots: ticket.SkillSlots, onSkillSlots: slots => SavePoe2SkillSlots(remote, inventorySaves, slots),
                    weaponSet: ticket.WeaponSet, onWeaponSet: set => inventorySaves.SaveWeaponSet(set, error =>
                        Console.WriteLine($"[gateway] {remote} weapon set not saved: {error}")),
                    mods: Poe2ModTable.Value,
                    // Lit in this instance since the character's login (Poe2LitCheckpoints): never saved.
                    checkpoints: lit.Before,
                    onCheckpoints: list =>
                    {
                        lit.Keep(list);
                        Console.WriteLine(Poe2CheckpointLine(remote, area, list));
                    },
                    stash: ticket.Stash, onStashMove: (items, stash) => inventorySaves.Save(items, stash),
                    stashFolders: ticket.StashFolders, onStashFolders: folders => SavePoe2StashFolders(remote, inventorySaves, folders),
                    stashTabs: ticket.StashTabs, onStashTabs: (tabs, points) => SavePoe2StashTabs(remote, inventorySaves, tabs, points),
                    stashSettings: ticket.StashSettings, onStashSettings: settings => SavePoe2StashSettings(remote, inventorySaves, settings),
                    chests: chests, openedChests: Poe2OpenedOf(instanceKey, chests).Where(k => chaosRooms?.Chest is null || k != chests.Count - 1).ToArray(),
                    onChests: list =>
                    {
                        Poe2KeepOpened(instanceKey, chests, list);
                        Console.WriteLine($"[gateway] {remote} area 0x{area:x4}: chests open {string.Join(", ", list)}");
                    },
                    // The stash tab types (data/poe2/stash-layouts.json): the saved bought tabs take their sizes from it.
                    stashLayouts: Poe2StashLayoutTable.Value,
                    bossKillFlags: Poe2BossKillFlags,
                    heldBlockers: Poe2HeldBlockers(remote, area, objects, Poe2QuestObjectTypes.Value),   // the caravan's side ramp
                    entered: rescue is null,
                    trialMode: trials ? TrialModePoe2.Encounter : trialsEnabled ? TrialModePoe2.Campaign : TrialModePoe2.Off)
                {
                    ClientDevice = (byte)opening.Flag,
                    ClosesGround = (model, at, rotation) => layout.CloseUnder(model, ServerLevelsPoe2.HullOf(model), at, rotation),
                    DoorGrounds = doorGrounds, SwitchesUsedBefore = Poe2SwitchesUsed(instanceKey),
                    OnSwitchUsed = type => Poe2UsedSwitches[(instanceKey, type)] = true,
                    StashLayouts = Poe2StashLayoutTable.Value,
                    Mods = Poe2Mods,
                    EssencePrisons = Poe2PlacedPrisons.GetValueOrDefault(instanceKey) ?? [],
                    FungalBurst = Poe2FungalBurst(objects, areaRow?.Level ?? 1),
                    SpiritPlace = tour is null ? Poe2SpiritPlace(objects) : null,
                    Shrines = Poe2PlacedShrines.GetValueOrDefault(instanceKey) ?? [], ShrineTable = Poe2ShrinesServed(instanceKey).Shrines,
                    OnShrineUsed = shrine => Poe2UsedShrines[(instanceKey, shrine)] = true,
                    OnPrisonEmptied = prison => Poe2EmptiedPrisons[(instanceKey, prison)] = true,
                    StrongboxStates = Poe2StrongboxStates(instanceKey), StrongboxTable = Poe2StrongboxesServed(instanceKey),
                    OnStrongbox = state => Poe2OpenedStrongboxes[(instanceKey, state.Box)] = state,
                    SkillSwitches = ticket.SkillSwitches, OnSkillSwitches = switches => SavePoe2SkillSwitches(remote, inventorySaves, switches),
                    TrialChallengesOn = trials && TrialChallengesEnabled,
                    TrialExpeditionsOn = trials && TrialExpeditionsEnabled,
                    ChaosRooms = chaosRooms,
                    TrialSaves = trials || trialDrops ? inventorySaves : null,
                    TrialCheckpoint = TrialExpeditionsEnabled ? TrialCheckpointFor(ticket.CharacterId, ticket.Session,
                        ticket.SekhemasCheckpoint, inventorySaves.SaveSekhemasCheckpoint) : null,
                    TrialBranchingOn = TrialPathsEnabled,
                    TrialRooms = layout.TrialRooms,
                    TrialSelectorOn = trials && TrialExpeditionsEnabled &&
                        Environment.GetEnvironmentVariable("Game_POE2_TRIAL_NATIVE_SELECTOR") == "1",
                    TrialBossEntry = layout.Sekhemas?.Entry,
                    TrialTicketDrops = trialDrops,
                    SekhemasCarry = TrialExpeditionsEnabled ? TrialCarryFor(ticket.CharacterId, Poe2AreaId(area)) : null,
                    SekhemasRewardLanding = layout.Sekhemas?.RewardLanding,
                    OnTrade = inventorySaves.SaveTrade, CommitWaystone = inventorySaves.CommitWaystone, OnGemsWithItems = inventorySaves.GemsWithNextItems, OnWithItems = inventorySaves.WithNextItems,
                    OnNextItemsLost = inventorySaves.IfNextItemsLost,
                    // The walk values for the client's monster path search (Poe2Pathfinder; Game_POE2_MONSTER_CLIENT_PATH).
                    WalkArea = layout.Cells is { } walkCells ? Poe2Pathfinder.Area.FromGrid(walkCells, layout.Width, layout.Height) : null,
                    FieldGrounds = arenaFields,
                    // What a leap or a charge may cross (InstanceSessionPoe2.MoveEnds.cs).
                    ProjectileLayer = layout.ShotCells is { } over ? Poe2Pathfinder.Area.FromGrid(over, layout.Width, layout.Height) : null,
                    GroundHeights = layout.Heights is { } heights ? (heights, layout.Width, layout.Height) : null,
                    ShotGrid = layout.ShotCells is { } shotCells ? (shotCells, layout.Width, layout.Height) : null,
                    // An action starts on a clear line only, where the grid it is asked of is the client's (InstanceSessionPoe2.WalkUps.cs).
                    MonsterStartLine = layout.ShotShapes && Environment.GetEnvironmentVariable("Game_POE2_START_LINE") != "0",
                    RecreateCheckpoints = Poe2CheckpointRecreate,
                    SendCurrentCheckpoint = Poe2CheckpointCurrent, CheckpointTravel = Poe2CheckpointTravel,   // wave 86
                    LaterActsTravel = Poe2LaterActsOn,   // wave 90: the caravan's stops, the towns' connections
                    TownScene = Poe2TownSceneOn,
                    OnCaravanStop = by => SavePoe2CaravanStop(remote, inventorySaves, by),
                    // Wave 105: the hub, the waystone runs and the map objectives (Game_POE2_ENDGAME=1).
                    EndgameOn = atlasSaves is not null, EndgameCharacter = ticket.MemoryKey, MapRun = mapRun, MapSeed = mapRun is null ? 0 : ticket.Seed,
                    MapGenerates = Poe2MapGenerates, MapHasEnemies = Poe2MapHasEnemies, PrepareMap = map => PreparePoe2Map(remote, map, ticket.Class),
                    OnAtlas = atlasSaves is null ? null : atlasSaves.Save, OnAtlasWithItems = inventorySaves.AtlasWithNextItems,
                    SendEquipmentLook = Environment.GetEnvironmentVariable("Game_POE2_EQUIP_LOOK") != "0",
                    SendHandLooks = Environment.GetEnvironmentVariable("Game_POE2_HAND_LOOK") != "0",   // on: works since the component indexes were fixed (live 2026-11-29)
                    // The wave 64 minion skills' minions (Raise Zombie, the skeletons, the hound, Raging Spirits), and
                    // Game_POE2_SPIRIT: Spirit added to the pool, to try the persistent skills before the Spirit Draught.
                    MinionOf = (variety, level) => Poe2Minion(remote, level, variety),
                    TamedAs = hash => Poe2Beasts.Value.GetValueOrDefault(hash), MonsterMods = Poe2MonsterMods.Value,
                    BonusSpirit = int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_SPIRIT"), out int bonusSpirit) ? bonusSpirit : 0,
                    // The buff definitions the skill engine's buff messages need (data/poe2/buffs.json, scripts/re/poe2/buffs.py).
                    Buffs = Poe2BuffTable.Value,
                    // Contagion's debuff with its implementation data (off: the server keeps it unseen; the empty list
                    // crashed the client, PORTING-POE2.md "Contagion crash").
                    ContagionDebuffVisual = Environment.GetEnvironmentVariable("Game_POE2_CONTAGION_DEBUFF") == "1",
                    ServerOnlyStaffUnleash = Environment.GetEnvironmentVariable("Game_POE2_STAFF_EMPOWER") != "0",
                    // The boss framework (wave 75): only with Game_POE2_BOSSES=1; the kills are kept per area instance.
                    BossTable = Poe2Bosses.Enabled ? Poe2BossTable.Value : Poe2Bosses.Empty, LootPlaces = Poe2Bosses.LootPlaces(objects, exits),
                    ArenaTests = Poe2ArenaTests.In(Poe2AreaId(area), objects),
                    OnBossKilled = boss => Poe2BossDied(remote, instanceKey, boss), KilledBefore = Poe2KilledBosses.In(instanceKey),
                    // Wave 97: the Hooded One's "Travel East" (AreaTransitionTo G2_1) sends the player to Act 2, when it is served.
                    QuestTravel = Environment.GetEnvironmentVariable("Game_POE2_QUEST_TRAVEL") != "0",
                    Benches = Poe2Benches.Enabled,   // the crafting benches, Game_POE2_BENCHES (on by default)
                    // Wave 102: the quest objects' triggers, the reward window, SendOpenScreen.
                    QuestObjectsOn = Poe2QuestObjectsOn, QuestTriggers = Poe2QuestTriggers(remote, area, objects, layout),
                    BossMarkers = InstanceSessionPoe2.BossPlaces(layout.Objects ?? []), BossPath = Poe2BossPath.Of(layout.Objects ?? []),
                    CrowbellArena = crowbellPlaces,
                    QuestDropMarkers = [.. layout.QuestMarkers.Where(o => Poe2QuestObjects.DropMarkers.ContainsKey(o.Type))], Telepads = layout.Telepads,
                    FarrowPlaces = Poe2DesertedPost.FarrowPlaces(objects),
                    // Plunder's Point's explosives, Game_POE2_EXPLOSIVES=1 (Poe2Expedition).
                    ExplosiveObject = Poe2Expedition.Enabled && Poe2QuestObjectTypes.Value.TryGetValue(Poe2Expedition.Explosive, out var explosive)
                        ? Poe2ServerObjects.Of(explosive, 0, 0) : null,
                    ExpeditionTargets = buried,
                    MarkerObject = Poe2Expedition.Enabled && Poe2QuestObjectTypes.Value.TryGetValue(Poe2Expedition.Marker, out var marker)
                        ? Poe2ServerObjects.Of(marker, 0, 0) : null,
                    RewardWindow = Poe2RewardWindowOn, OpenScreens = Poe2OpenScreensOn,
                    RowBoatWays = Poe2RowBoatOn ? Poe2Travel.RowBoatWays(objects, walkable) : new Dictionary<string, (int X, int Y)>(),
                    // The server's NPC barks (S→C 0x1f2, Poe2Barks): on unless Game_POE2_BARKS=0.
                    Barks = Environment.GetEnvironmentVariable("Game_POE2_BARKS") != "0",
                    // The town portal (Program.Poe2TownPortal.cs): C→S 0xd0, Portal Scrolls, the portal back in town.
                    RequireMiller = Poe2CampaignStart && Poe2Bosses.Enabled,
                    TownPortalOn = Poe2TownPortalOn, TownPortalCast = Poe2TownPortalCast, TownPortalType = Poe2TownPortalType,
                    PortalCharacter = ticket.Character, PortalKey = ticket.MemoryKey, PortalInstance = instance,
                    TownPortalSpot = Poe2TownPortals.Spot(objects),
                    // The character's vendor stocks, kept across its area visits (a level up's refresh is seen on return).
                    VendorStocks = ticket.VendorStocks,
                    // Wave 109: the Merchant's tabs' local buyer (on unless Game_POE2_MERCHANT_SALES=0), and the account's
                    // Earnings and Sales History, saved with the items they changed with.
                    MerchantSales = Environment.GetEnvironmentVariable("Game_POE2_MERCHANT_SALES") != "0",
                    MerchantLedger = new(ticket.Merchant), OnMerchantWithItems = inventorySaves.MerchantWithNextItems,
                };
                if (Poe2HardcoreDeathsOn && ticket.Hardcore) session.OnHardcoreDeath = () => SavePoe2HardcoreDeath(remote, inventorySaves, ticket.Character);
                session.PortalLog = line => Console.WriteLine($"[gateway] {remote} portal: {line}");
                session.IsCharacterOnline = Poe2Live.IsOnline;
                session.WaitForClient = true;
                var groundVisit = new Poe2InstanceItems.Visit($"{instanceKey}|{ticket.MemoryKey}", session.TakeGroundItems, inventorySaves.Drain);
                leaveInstance = saved =>
                {
                    Poe2LeaveInstance(monsterVisit, session);   // wave 107
                    Poe2GroundItems.Leave(groundVisit, keep: saved);
                };
                await Poe2LayGroundItems(remote, groundVisit, ticket.Lifetime, session);
                // The monsters' estimate for scripts/re/poe2/track_monsters.py: the spawns, then each move sent, with the
                // wall clock (Unix ms) to line them up with the client's positions; Game_POE2_MONSTER_SPEED (percent)
                // scales the estimate's speed, Game_POE2_MONSTER_CORRECT (seconds, 0 = only on turns) sets how often a
                // walking monster's move is sent again.
                if (Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SPEED") is { } monsterSpeed
                    && double.TryParse(monsterSpeed, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double speedPercent) && speedPercent > 0)
                    session.MonsterSpeedScale = speedPercent / 100;
                if (Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CORRECT") is { } monsterCorrect
                    && double.TryParse(monsterCorrect, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double correctSeconds) && correctSeconds >= 0)
                    session.MonsterCorrectionSeconds = correctSeconds == 0 ? double.PositiveInfinity : correctSeconds;
                // The microtransaction shop (wave 56): the account's points and owned microtransactions, saved by Auth at
                // each change; purchases grant from data/poe2/mtx.json (scripts/re/poe2/mtx.py).
                // The unique items (wave 70, data/poe2/uniques.json): the drops' pool (wave 71) and the Orb of Chance (wave 72).
                session.Uniques = Poe2Uniques.Current.DropPool(Poe2ItemTypes.Value);
                session.UniqueRoller = (type, random) => Poe2Uniques.Current.ChanceUnique(type, Poe2ItemTypes.Value, random);
                session.ClassUniqueRoller = (type, level, random) => Poe2Uniques.Current.ClassUnique(type, Poe2ItemTypes.Value, random, level);
                session.ClassUniqueBases = type => Poe2Uniques.Current.ClassBases(type, Poe2ItemTypes.Value);
                session.ExplainOfflineShopFailures = true;
                session.SetUpShop(ticket.ShopPoints, ticket.Microtransactions, Poe2MtxTable.Value,
                    (points, owned) => SavePoe2Shop(remote, inventorySaves, points, owned));
                // What the character wears (0x22c → 0x226), saved with the character ("set_cosmetics"). Game_POE2_MTX_LISTS=0
                // turns the owned lists and the worn table off again (the shop then works without them, no Equip).
                session.SetUpCosmetics(ticket.Cosmetics, worn => SavePoe2Cosmetics(remote, inventorySaves, worn));
                session.SendOwnedLists = Environment.GetEnvironmentVariable("Game_POE2_MTX_LISTS") != "0";
                // Wave 94: the worn cosmetics drawn (skins, weapon effects, attachments, pets, stats), off unless
                // Game_POE2_MTX_DRAW=1 (data/poe2/mtx-looks.json, scripts/re/poe2/mtx_looks.py).
                try
                {
                    session.CosmeticSlotRules = Poe2CosmeticLooks.Current;
                    if (Poe2CosmeticLooks.Enabled) session.CosmeticLooks = session.CosmeticSlotRules;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                    or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
                {
                    Console.WriteLine($"[gateway] cosmetic slot table unavailable, model updates disabled: {e.Message}");
                }
                session.TrialLog = line => Console.WriteLine($"[gateway] ERROR {remote} trial: {line}");
                session.CosmeticLog = line => Console.WriteLine($"[gateway] {remote} cosmetics: {line}");
                session.ShopLog = line => Console.WriteLine($"[gateway] {remote} shop: {line}");
                // Bundles grant their parts (data/poe2/mtx-bundles.json, from the client's cached catalogue by mtx.py).
                session.SetUpShopBundles(Poe2BundleTable.Value);
                // Mystery boxes (wave 58): the unopened ones saved by Auth, the prizes from data/poe2/mystery-boxes.json
                // (scripts/re/poe2/mystery_boxes.py).
                session.SetUpMysteryBoxes(ticket.MysteryBoxes, Poe2MysteryBoxTable.Value,
                    boxes => SavePoe2MysteryBoxes(remote, inventorySaves, boxes));
                SetUpPoe2ShopServices(session, remote, inventorySaves, ticket);
                // Guilds (wave 60), off unless Game_POE2_GUILDS=1: the account's one guild and its guild stash, saved by
                // Auth ("set_guild"; the guild stash with the inventory in "set_items").
                session.GuildLog = line => Console.WriteLine($"[gateway] {remote} guild: {line}");
                session.SetUpGuild(Poe2GuildsOn, ticket.Account ?? ticket.Character, ticket.Guild, ticket.GuildStash,
                    guild => SavePoe2Guild(remote, inventorySaves, guild),
                    inventorySaves.Save,
                    Poe2GuildLeaderType);
                // Wave 101, each off unless set to 1: Game_POE2_PASSIVE_RULES (weapon set nodes, the client's point
                // rules, the tree's connections), Game_POE2_ASCENDANCY (these too, with the choice, its points and nodes),
                // Game_POE2_PASSIVE_DAMAGE (the passives' increased damage in hits); data/poe2/passive-tree.json
                // (scripts/re/poe2/passive_tree.py).
                session.PassiveLog = line => Console.WriteLine($"[gateway] {remote} passives: {line}");
                session.SetUpPassiveRules(Poe2PassiveTreeTable.Value, Poe2PassiveRulesOn, Poe2AscendancyOn, Poe2PassiveDamageOn, dropGone: true);
                session.MonsterLevels = Poe2MonsterLevels.Value;   // the sheet's armour and evasion estimates
                if ((Poe2PassiveRulesOn || Poe2AscendancyOn) && Poe2PassiveTreeTable.Value.Count == 0)
                    Console.WriteLine($"[gateway] {remote} no {Poe2PassiveTree.DefaultPath}: no tree connections or ascendancies (scripts/re/poe2/passive_tree.py)");
                if ((Poe2PassiveRulesOn || Poe2AscendancyOn) && Poe2PassiveNodes.Value.Count > 0 && !Poe2PassiveNodes.Value.HasChoices)
                    Console.WriteLine($"[gateway] {remote} {Poe2Passives.DefaultPath} lists no choices: they are not checked (run scripts/re/poe2/passives.py again)");
                session.EndgameLog = line => Console.WriteLine($"[gateway] {remote} endgame: {line}");
                session.CheckpointLog = line => Console.WriteLine($"[gateway] {remote} {line}");
                session.DropLog = line => Console.WriteLine($"[gateway] {remote} drop: {line}");
                session.SkillLog = line => Console.WriteLine($"[gateway] {remote} {line}");
                session.AmmunitionLog = line => Console.WriteLine($"[gateway] {remote} ammunition: {line}");
                session.CurrencyLog = line => Console.WriteLine($"[gateway] {remote} currency: {line}");
                int aheads = 20;   // a fault of ours; the first ones name who asked
                session.Walk.AskedAhead = line => { if (aheads-- > 0) Console.WriteLine($"[gateway] {remote} {line}"); };
                session.VendorLog = line => Console.WriteLine($"[gateway] {remote} vendor: {line}");
                // Wave 87: the client's own error reports (C→S 0x31e; "Buffer Underflow" = a server message read short).
                session.ClientErrorLog = text => Console.WriteLine($"[gateway] {remote} client error report: {text}");
                // Wave 110: a catalogued C→S message nothing handles (framed by its layout and dropped).
                if (Poe2Trace) session.CataloguedLog = line => Console.WriteLine($"[gateway] {remote} C→S {line}");
                if (Poe2MtxTable.Value.Count == 0)
                    Console.WriteLine($"[gateway] {remote} no {Poe2Microtransactions.DefaultPath}: shop purchases are refused (scripts/re/poe2/mtx.py)");
                if (Poe2Trace)
                {
                    for (int i = 0; i < monsters.Count; i++)
                        Console.WriteLine($"[gateway] {remote} monster-trace {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} spawn " +
                            $"{session.MonsterId(i)} {monsters[i].Object.GridX},{monsters[i].Object.GridY} {monsters[i].Variety?.Id}");
                    session.MonsterTrace = line =>
                        Console.WriteLine($"[gateway] {remote} monster-trace {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {line}");
                }
                session.BossChoiceLog = session.BossVoiceLog = line =>
                    Console.WriteLine($"[gateway] {remote} monster-trace {DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} {line}");
                if (Poe2GemTable.Value.Count == 0)
                    Console.WriteLine($"[gateway] {remote} no {Poe2Gems.DefaultPath}: no gem skills, no uncut gems (scripts/re/poe2/gems.py)");
                if (Poe2ModTable.Value.Count == 0)
                    Console.WriteLine($"[gateway] {remote} no {GameServer.Core.World.Poe2ModTable.DefaultPath}: currency changes no item (scripts/re/poe2/mods.py)");
                var clock = Stopwatch.StartNew();
                session.SentAt = () => clock.Elapsed.TotalSeconds;
                session.FramesReach = () => frames.Clock?.WorldEnd;
                session.WholeFrames = Poe2FrameClock.WholeFrames && InstanceSessionPoe2.PreciseFramesDefault;
                using var combatRecorder = Environment.GetEnvironmentVariable("Game_POE2_MEASURE_DIR") is { Length: > 0 } folder
                    ? new CombatMeasurementPoe2(folder, Environment.GetEnvironmentVariable("Game_POE2_MEASURE_RUN") ?? CombatMeasurementPoe2.ProcessRun,
                        "gateway", new { profile = GameServer.Core.Protocol.Poe2Build.Profile,
                            animation_build = session.AnimationClips.SourceBuild, area = Poe2AreaId(area), seed,
                            revision = typeof(InstanceSessionPoe2).Assembly
                            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                            .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().SingleOrDefault()?.InformationalVersion },
                        uint.TryParse(Environment.GetEnvironmentVariable("Game_POE2_MEASURE_ENTITY"), out var entity) ? entity : null,
                        uint.TryParse(Environment.GetEnvironmentVariable("Game_POE2_MEASURE_SKILL"), out var skillFocus) ? skillFocus : null,
                        Environment.GetEnvironmentVariable("Game_POE2_MEASURE_VERBOSE") == "1" ||
                        Environment.GetEnvironmentVariable("Game_POE2_MEASURE_AREA") == Poe2AreaId(area)) : null;
                if (combatRecorder is not null) session.AttachMeasurement(combatRecorder);
                using var walkRecords = Poe2WalkRecordLog.For(session);
                flushFlasks = session.FlushFlaskCharges;
                double? leavingSince = null;
                string? refused = null;
                uint tourSeed = 0;
                protocolLog = Poe2ProtocolLog.Current?.Begin(opening.Ticket, Poe2Ids);
                byte[] unread = [.. pending.Skip(InstanceOpeningPoe2.Length)];
                ciphers.Receive.Process(unread);
                void Handled()
                {
                    if (session.TakeTravelNote() is { } travelNote) Console.WriteLine($"[gateway] {remote} travel from {travelNote}");
                    walkRecords?.Handled();
                    if (session.TravelRefused is { } why && why != refused) Console.WriteLine($"[gateway] {remote} travel refused: {why}");
                    refused = session.TravelRefused;
                }
                Task<int>? reading = null;   // one read at a time: it goes on while the loop looks after a player who leaves
                while (true)
                {
                    var messages = InstanceSessionPoe2.Split(unread, out int rest, Poe2Ids);
                    protocolLog?.Read(unread, messages, rest);   // Game_POE2_PROTOCOL_LOG (Poe2ProtocolLog.cs)
                    foreach (var message in messages)
                    {
                        if (transferred) continue;
                        bool wasInWorld = session.InWorld;
                        // On its own, not through Flush: it is no world message and ends no frame. What came before it
                        // has been handled, so the graph shows that wait as well.
                        if (latency is not null && Poe2LatencyAnswers.IsTick(message))
                        {
                            if (!Poe2LatencyAnswers.Enabled) latency.TicksLost();   // Game_POE2_HEARTBEAT_ANSWER=0
                            else if (latency.Answer(message) is { } pong) await Send(pong, null);
                            else
                            {
                                Console.WriteLine($"[gateway] {remote} the first latency tick does not decrypt: no answers, the F1 network graph does not work");
                                latency = null;
                            }
                        }
                        // One bad message must cost that message only: a session bug used to take the whole
                        // connection down (and with it the client) mid-session. A dead socket still ends the read loop.
                        try
                        {
                            // With the frames running, the answers go in a frame of their own that ends at once
                            // (Poe2FrameClock.Flush): the client reads them on arrival instead of at the next beat.
                            // Or they wait for the beat (InstanceSessionPoe2.AnswersInBeat); not while the player leaves: that goes on without one.
                            if (InstanceSessionPoe2.AnswersInBeat && frames.Clock is not null && session.InWorld && session.LeavingTo is null)
                            {
                                frames.Wait(now =>
                                {
                                    try { return Timed("message", () => session.AnswerInBeat(message, now)); }
                                    catch (Exception e)
                                    {
                                        Console.WriteLine($"[gateway] {remote} C→S {Convert.ToHexString(message.AsSpan(0, Math.Min(2, message.Length)))}: {e.GetType().Name}: {e.Message}");
                                        return [];
                                    }
                                    finally { Handled(); }
                                });
                                continue;
                            }
                            await frames.InTurn(() => Timed("message", () => session.Answer(message, clock.Elapsed.TotalSeconds)), async answers =>
                            {
                                if (frames.Clock is { } frameClock && answers.Count > 0)
                                    await SendBatch(() => frameClock.Flush(clock.Elapsed.TotalSeconds, answers).Select(Poe2FrameLog));
                                else
                                    foreach (var answer in answers) await Send(answer, DescribePoe2(answer));
                            }, closed.Token);
                            Handled();
                            frames.Poke();   // a use may have made player work due before the next beat
                        }
                        catch (Exception e) when (e is not (IOException or ObjectDisposedException or OperationCanceledException or SocketException))
                        {
                            Console.WriteLine($"[gateway] {remote} C→S {Convert.ToHexString(message.AsSpan(0, Math.Min(2, message.Length)))}: {e.GetType().Name}: {e.Message}");
                        }
                        if (!wasInWorld && session.InWorld)
                        {
                            Poe2RestCollection.Server.Enter();
                            if (session.ClientAreaHashes is { } hashes) _ = ServerLevelsPoe2.Shared.CheckClient(Poe2AreaId(area), seed, hashes.Tile);
                            frameLoop = InstanceSessionPoe2.PreciseFramesDefault
                                ? RunPoe2PreciseFrames(SendBatch, session, clock, frames, instanceKey, playing.Token)
                                : RunPoe2Frames(Send, () => session.Tick(clock.Elapsed.TotalSeconds), playing.Token);
                            _ = frameLoop.ContinueWith(_ => Poe2RestCollection.Server.Leave(), TaskScheduler.Default);
                            _ = WatchPoe2Silence(remote, silence, Now, () => session.LeavingTo is null && !session.ExitRequested, playing.Token);
                            if (tour is not null)
                                _ = RunPoe2TourStop(remote, tour, area, seed, session, Send, s => tourSeed = s, closed.Token);
                            // wave 90: an area past Act 1 the server could not generate sends the player back to a town.
                            // The next login comes back here (LoginArea). Not to an area without a level, nor to one not served.
                            if (tour is null && layout.Source != "none" && Poe2Areas.ByHash(area) is not null)
                                inventorySaves.Report(new ControlRequest { Op = "set_last_area", Area = area, Seed = ticket.Seed }, saved =>
                                {
                                    if (!saved.Ok) Console.WriteLine($"[gateway] {remote} last area not saved: {saved.Error ?? "no answer"}");
                                });
                            if (rescue is ushort town && session.LeaveFor(town) is { } change)
                                await Send(change, $"0x2f1 {Poe2AreaId(area)} not generated or not served: to {Poe2AreaId(town)}");
                        }
                    }
                    // Exit to Character Selection (C→S 0x173, wave 87): the client leaves the connection to the server. Without a
                    // reason first it shows the close as an "Abnormal disconnect".
                    if (session.ExitRequested)
                    {
                        reason = "exit to character selection (0x173)";
                        // The client may choose Play again as soon as it has the reason: that login has to find everything saved.
                        playing.Cancel();
                        await frameLoop;
                        session.FlushFlaskCharges();
                        flushFlasks = null;
                        if (atlasSaves is not null && !await atlasSaves.Drain()) { reason = "Atlas save failed"; break; }
                        bool told = await inventorySaves.TransferOnceSaved(() =>
                            Send(InstanceProtocolPoe2.Disconnect(InstanceProtocolPoe2.NoDisconnectReason), "0x28 disconnect"));
                        if (!told) { reason = "inventory save failed"; break; }
                        client.Client.Shutdown(SocketShutdown.Send);
                        // Closing with unread input would reset the connection, and the client could lose the reason: it closes
                        // its end once it has read it.
                        using var ending = CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
                        ending.CancelAfter(Poe2EndTimeout);
                        try { while (await stream.ReadAsync(buffer, ending.Token) > 0) { } }
                        catch (Exception e) when (e is IOException or OperationCanceledException) { }
                        break;
                    }
                    if (session.LeavingTo is not null && leavingSince is null) leavingSince = clock.Elapsed.TotalSeconds;
                    if (leavingSince is { } since && !transferred
                        && (session.LeaveAcknowledged || clock.Elapsed.TotalSeconds - since >= Poe2LeaveTimeout.TotalSeconds))
                    {
                        transferred = true;
                        session.FlushFlaskCharges();
                        flushFlasks = null;   // the outgoing area must not save over the new one
                        if (atlasSaves is not null && !await atlasSaves.Drain()) { reason = "Atlas save failed"; break; }
                        bool sent = false;
                        bool saved = await inventorySaves.TransferOnceSaved(async () =>
                        {
                            // Through a map's portal (wave 105): its own instance, made with the map's seed the first time.
                            var entering = session.EnteringMap;
                            var byPortal = session.LeavingByPortal;   // a town portal: its instance and arrival
                            // Back into this same instance (a death): what it keeps is stored before the next connection reads it.
                            if (byPortal is not null && byPortal.Instance == instance && session.LeavingTo == area)
                            {
                                leaveInstance?.Invoke(true);
                                leaveInstance = null;
                            }
                            sent = await TransferPoe2(remote, opening.Ticket, area, session.LeavingTo!.Value, session.LeavingAtWaypoint, keyring, Send,
                                seed: tourSeed, instance: byPortal?.Instance ?? 0, portal: byPortal,
                                map: entering, atlasKey: ticket.MemoryKey,
                                landing: session.LeavingBy is { } way ? Poe2ScriptedWays.Of(Poe2AreaId(area), way)?.Landing : null);
                        });
                        // The client waits for its next instance on the loading screen: closed, it says that it lost the connection.
                        if (!sent) { reason = saved ? "area change refused" : "inventory save failed"; break; }
                    }
                    unread = unread[rest..];
                    if (unread.Length >= 2 && !(InstanceSessionPoe2.TryCodeId(Poe2Ids, (ushort)(unread[0] << 8 | unread[1]), out ushort framed)
                        && InstanceSessionPoe2.CanFrame(framed)))
                    {
                        // No length for this id: drop the rest of the read (the client writes one message per chunk).
                        Console.WriteLine($"[gateway] {remote} C→S 0x{unread[0] << 8 | unread[1]:x4} not framed, {unread.Length} B dropped");
                        unread = [];
                        latency?.TicksLost();
                    }
                    long asked = Stopwatch.GetTimestamp();
                    reading ??= stream.ReadAsync(buffer, closed.Token).AsTask();
                    // A client on its loading screen may send nothing more, not even its 0x355: the loop comes round without a message too,
                    // when a frame has sent the player away and when the wait for the 0x355 is over.
                    if (!transferred && !reading.IsCompleted)
                    {
                        if (await Task.WhenAny(reading, frames.Exit, Poe2LeaveWait(session.Leaving, clock.Elapsed.TotalSeconds - leavingSince, closed.Token)) != reading && !closed.IsCancellationRequested)
                        {
                            _ = reading.ContinueWith(r => r.Exception, TaskContinuationOptions.OnlyOnFaulted);   // seen, should the loop end first
                            continue;
                        }
                    }
                    int got = await reading;
                    reading = null;
                    if (got == 0) break;
                    walkRecords?.Arrived(asked);
                    if (silence.Heard(Now()) is { } again) Console.WriteLine($"[gateway] {remote} {again}");
                    byte[] chunk = buffer[..got];
                    ciphers.Receive.Process(chunk);
                    if (Poe2Trace) Console.WriteLine($"[gateway] {remote} C→S chunk {Convert.ToHexString(chunk, 0, Math.Min(got, 48))}");
                    unread = [.. unread, .. chunk];
                    if (unread.Length > Poe2UnreadCap) { reason = $"{unread.Length} B of client data not framed"; break; }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or SocketException)
            {
                reason = replaced ? "the character entered again" : e is OperationCanceledException && !stop.IsCancellationRequested ? "no opening in time" : e.GetType().Name;
            }
            catch (Exception e)
            {
                // A bad opening (InvalidDataException) or a bug in this session.
                reason = $"{e.GetType().Name}: {e.Message}";
            }
            finally
            {
                closed.Cancel();
                reason = await FinishPoe2Writes(frameLoop, inventorySaves, atlasSaves, replaced ? null : flushFlasks) ?? reason;
                leaveInstance?.Invoke(inventorySaves is null || await inventorySaves.Drain());
                // Auth counts the instance's lifetime from here, also when the game was closed. One who went on to another area it
                // has moved already; a session that took this one's place is still in the instance.
                if (entered != 0 && !replaced) await InstanceControl.CallAsync(new ControlRequest { Op = "leave", Ticket = entered });
                if (live is not null) Poe2Live.Leave(live);
                protocolLog?.End();
                Console.WriteLine($"[gateway] DISCONNECT {remote} (PoE2): {reason}");
            }
        }
    }

    // On a timer of its own: the frame loop may stand still in a write to a client that no longer reads.
    static async Task WatchPoe2Silence(string remote, Poe2ClientSilence silence, Func<double> now, Func<bool> expected, CancellationToken stop)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(0.5));
            while (await timer.WaitForNextTickAsync(stop))
                if (silence.Check(now(), expected()) is { } line) Console.WriteLine($"[gateway] {remote} {line}");
        }
        catch (OperationCanceledException) { }
    }

    // A final frame can still enqueue a save. Observe both queues only after it has stopped.
    internal static async Task<string?> FinishPoe2Writes(Task frameLoop, Poe2InventorySaves? inventory, Poe2AtlasSaves? atlas,
        Action? flushFlasks = null)
    {
        await frameLoop;
        flushFlasks?.Invoke();
        bool itemsOk = inventory is null || await inventory.Drain();
        bool atlasOk = atlas is null || await atlas.Drain();
        return !atlasOk ? "Atlas save failed" : !itemsOk ? "inventory save failed" : null;
    }

    // Auth's area, seed, instance and character for the ticket, or null when Auth does not know it. Asked twice: one lost
    // call is no reason to turn the player away.
    static async Task<Poe2Ticket?> ResolvePoe2Ticket(string remote, uint ticket)
    {
        var request = new ControlRequest { Op = "resolve", Ticket = ticket };
        var resolved = await InstanceControl.CallAsync(request);
        if (!resolved.Ok) resolved = await InstanceControl.CallAsync(request);
        IReadOnlyList<SavedGem> unknownGems = [];
        var gems = resolved.SkillGems is { } saved ? Poe2SavedGems.ToRows(Poe2GemTable.Value, saved, out unknownGems) : resolved.Gems ?? [];
        if (unknownGems.Count > 0) Console.WriteLine($"[gateway] {remote} {unknownGems.Count} saved gems are not in the gem table, or another gem has their place: kept aside");
        if (resolved.Ok && resolved.Area != 0)
            return new(resolved.Area, resolved.Seed == 0 ? 1 : resolved.Seed, resolved.Instance,
                string.IsNullOrEmpty(resolved.Character) ? "Exile" : resolved.Character,
                Enum.IsDefined((CharacterClass)resolved.Class) ? (CharacterClass)resolved.Class : CharacterClass.Witch,
                Math.Clamp(resolved.Level, 1, 100),
                Poe2VendorStocksKept.Of(resolved.CharacterId, resolved.Character ?? "Exile", resolved.Account, resolved.AccountCharacters),
                Poe2TicketFlags(resolved, Poe2QuestTables.Value, Poe2ItemTypes.Value), resolved.Waypoints ?? [], resolved.Passives ?? [],
                resolved.Experience, resolved.Gold, gems, resolved.Items, resolved.SkillSlots ?? [],
                (byte)Math.Clamp(resolved.WeaponSet, 0, 1), resolved.Stash ?? [], resolved.StashFolders ?? [],
                resolved.ShopPoints, resolved.Microtransactions ?? [], resolved.Cosmetics ?? [], resolved.StashTabs ?? [],
                resolved.MysteryBoxes ?? [], resolved.CharacterSlots, resolved.CharacterSlotBase)
            { Account = resolved.Account, CharacterId = resolved.CharacterId, Guild = resolved.Guild, GuildStash = resolved.GuildStash ?? [], Merchant = resolved.Merchant,
              StashSettings = resolved.StashSettings ?? [],
              Atlas = resolved.Atlas,
              SekhemasCheckpoint = resolved.SekhemasCheckpoint,
              SavedGems = resolved.SkillGems, SkillSwitches = resolved.SkillSwitches, Session = resolved.Session, Hardcore = resolved.Hardcore,
              CaravanStop = resolved.CaravanStop, AreaFlags = resolved.AreaFlags, Created = resolved.Created, Lifetime = TimeSpan.FromSeconds(resolved.Lifetime) };
        Console.WriteLine($"[gateway] {remote} ticket 0x{ticket:x8} not resolved ({resolved.Error ?? "unknown area"}): the connection is closed");
        return null;
    }

    // The character's saved quest flags, without the held flag of a reward that is in none of its inventories and stashes. It is
    // worked out again at each entry, so it is saved only with the next flag that changes. No items or stash: not known, as saved.
    internal static IReadOnlyList<string> Poe2TicketFlags(ControlResponse resolved, Poe2Quests quests, IReadOnlyDictionary<string, Poe2Items.ItemType> types) =>
        resolved is { Items: { } items, Stash: { } stash }
            ? quests.WithoutLostItems(resolved.QuestFlags ?? [], types, [.. items, .. stash, .. resolved.GuildStash ?? []])
            : resolved.QuestFlags ?? [];

    // The character's whole quest flag list ("set_quest_flags") or waypoint list ("set_waypoints") goes to Auth's account
    // store as soon as it changes (PORTING-POE2.md, wave 27).
    static void SavePoe2List(string remote, Poe2InventorySaves saves, string op, IReadOnlyCollection<string> list)
    {
        saves.Report(new ControlRequest { Op = op, Flags = [.. list] }, saved =>
        {
            string what = op == "set_quest_flags" ? "quest flags" : "waypoints";
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {list.Count} {what} saved"
                : $"[gateway] {remote} {what} not saved: {saved.Error ?? "no answer"}");
        });
    }

    // A test aid, not a game rule: env Game_POE2_MOVE_SPEED (percent, e.g. 100) adds that much
    // base_movement_velocity_+% to the character, as a passive would.
    static int Poe2MoveSpeedPercent =
        int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_MOVE_SPEED"), out int move) && move > -90 ? move : 0;

    static readonly Lazy<Poe2Quests> Poe2QuestTables = new(() => Poe2Quests.Load());

    // A test aid, not a game rule: env Game_POE2_QUEST_FLAGS (QuestFlags Ids, comma-separated) gives every entering
    // character those flags, as if their quest steps were done (UnaLuteQuestDeliveredLute offers Una's QuestReward, the
    // Book of Specialisation; wave 50). They are saved with the next flag change.
    static readonly string[] Poe2ExtraQuestFlags =
        (Environment.GetEnvironmentVariable("Game_POE2_QUEST_FLAGS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Passive points beside the levels' and the quest flags' (QuestStaticRewards, data/poe2/quests.json passiveRewards):
    // env Game_POE2_PASSIVE_POINTS, for tests.
    static readonly Lazy<Poe2Passives> Poe2PassiveNodes = new(() => Poe2Passives.Load());

    // Wave 101: the tree's shape and point rules, and its switches (all off by default).
    static readonly Lazy<Poe2PassiveTree> Poe2PassiveTreeTable = new(() => Poe2PassiveTree.Load());
    static bool Poe2PassiveRulesOn = Environment.GetEnvironmentVariable("Game_POE2_PASSIVE_RULES") == "1";
    static bool Poe2AscendancyOn = Environment.GetEnvironmentVariable("Game_POE2_ASCENDANCY") == "1";
    static bool Poe2PassiveDamageOn = Environment.GetEnvironmentVariable("Game_POE2_PASSIVE_DAMAGE") == "1";

    static readonly Lazy<Poe2Gems> Poe2GemTable = new(() => Poe2Gems.Load());

    // Without data/poe2/buffs.json (scripts/re/poe2/buffs.py) the skill engine keeps buffs on the server but sends none.
    // A file whose lists were not measured on this client withholds each buff that gets an object there: a missing list ends the client.
    // Nor is a row sent whose client object may need data nobody measured.
    static readonly Lazy<Poe2Buffs> Poe2BuffTable = new(() =>
    {
        var table = Poe2Buffs.Load();
        if (table.Unsafe is { } why)
            Console.WriteLine($"[gateway] *** WARNING: THE BUFF TABLE IS NOT SAFE: {why}. Buffs with an object on the client are WITHHELD. Run python scripts/re/poe2/buffs.py ***");
        if (table.Unmeasured is > 0 and int unmeasured)
            Console.WriteLine($"[gateway] data/poe2/buffs.json: {unmeasured} of {table.Count} buffs are not sent, the data their client object "
                + "needs is unknown; generate the data again (scripts/re/poe2/install_data.py)");
        return table;
    });

    // Without data/poe2/mods.json (scripts/re/poe2/mods.py) no currency orb changes an item (wave 39).
    static readonly Lazy<Poe2ModTable> Poe2ModTable = new(() => GameServer.Core.World.Poe2ModTable.Load());

    // A campaign character may have empty sockets before earning a gem or after removing one.
    // Restore only saved gems in every area. The direct-to-town sandbox keeps its test grants.
    static readonly bool Poe2CampaignStart = Environment.GetEnvironmentVariable("Game_POE2_CAMPAIGN_START") == "1";

    /// <summary>The item type of the class's first skill gem (Characters StartSkillGem).</summary>
    static string? Poe2StartingGemItem(string objectType) =>
        Poe2GemTable.Value.StartingGem(objectType) is { } gem ? Poe2ItemTypes.Value.Values.FirstOrDefault(t => t.Hash == gem.Hash)?.Id : null;

    internal static (bool Socketed, bool Uncut) LoginGemGrants(bool campaign, bool gems, bool testUncut) =>
        campaign ? (false, false) : (gems, testUncut);

    // Game_POE2_UNCUT_GEM=1 puts an Uncut Skill Gem (Level 1) in the inventory at each entry without one (to test the gem window).
    static bool Poe2UncutGem = Environment.GetEnvironmentVariable("Game_POE2_UNCUT_GEM") == "1";

    // Game_POE2_GEMS=0 leaves the socketed gems out (saved and starting) and Game_POE2_FLASKS=0 the starting flasks: to
    // bisect a client crash on an item's data (waves 30 and 32 are not verified live).
    static readonly bool Poe2GemsOn = Environment.GetEnvironmentVariable("Game_POE2_GEMS") != "0";
    static bool Poe2FlasksOn = Environment.GetEnvironmentVariable("Game_POE2_FLASKS") != "0";

    // Game_POE2_CHECKPOINT_RECREATE=1 sends a checkpoint's activation as the object removed and created again instead
    // of a StateMachine update (0x2f9), should the client refuse the update (PORTING-POE2.md, "Checkpoints").
    static bool Poe2CheckpointRecreate = Environment.GetEnvironmentVariable("Game_POE2_CHECKPOINT_RECREATE") == "1";

    // The lit checkpoints of each character's area instances, in this process's memory alone (Poe2LitCheckpoints).
    static readonly Poe2LitCheckpoints Poe2Checkpoints = new();

    // Each character's vendor stocks (NPCShop row → the lines rolled for it, at which level), kept while the Gateway runs:
    // the stock outlives the area visit, so a vendor shows the same lines on a return to town, part of them rerolled per
    // level gained (Poe2Shops.RefreshTo). Not saved with the character: a Gateway restart rolls them anew. By the character's id,
    // as MemoryKey; the Merchant's earnings are not kept here, they are saved with the account.
    static readonly Poe2VendorStockStore Poe2VendorStocksKept = new();

    // The whole skill bar goes to Auth ("set_skill_slots") after each change: the next area's session starts from it.
    static void SavePoe2SkillSlots(string remote, Poe2InventorySaves saves, IReadOnlyList<int> slots)
    {
        saves.Report(new ControlRequest { Op = "set_skill_slots", Values = [.. slots] }, saved =>
        {
            if (!saved.Ok) Console.WriteLine($"[gateway] {remote} skill bar not saved: {saved.Error ?? "no answer"}");
        });
    }

    // Game_POE2_HARDCORE_DEATHS=1: a character that dies in a Hardcore league goes on in its parent league. Off: it stays, as before the
    // switch. The move cannot be taken back, so it is not made without being asked for.
    static readonly bool Poe2HardcoreDeathsOn = Environment.GetEnvironmentVariable("Game_POE2_HARDCORE_DEATHS") == "1";

    static void SavePoe2HardcoreDeath(string remote, Poe2InventorySaves saves, string character) =>
        saves.Report(new ControlRequest { Op = "set_hardcore_death" }, saved =>
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {character} died in Hardcore: now in {saved.League}"
                : $"[gateway] {remote} {character} died in Hardcore, NOT SAVED ({saved.Error ?? "no answer"}): it stays in its league"));

    // The persistent skills' switches go to Auth ("set_skill_switches") after each change, as the skill bar does.
    static void SavePoe2SkillSwitches(string remote, Poe2InventorySaves saves, IReadOnlyList<int> switches)
    {
        saves.Report(new ControlRequest { Op = "set_skill_switches", Values = [.. switches] }, saved =>
        {
            if (!saved.Ok) Console.WriteLine($"[gateway] {remote} persistent skills' switches not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The account's whole list of stash folders goes to Auth ("set_stash_folders") at each change (wave 53).
    static void SavePoe2StashFolders(string remote, Poe2InventorySaves saves, IReadOnlyList<SavedStashFolder> folders)
    {
        saves.Report(new ControlRequest { Op = "set_stash_folders", StashFolders = [.. folders] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {folders.Count} stash folders saved"
                : $"[gateway] {remote} stash folders not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The stash tabs' order, affinities and public flags go to Auth ("set_stash_settings") at each change.
    static void SavePoe2StashSettings(string remote, Poe2InventorySaves saves, IReadOnlyList<SavedStashTabSettings> settings)
    {
        saves.Report(new ControlRequest { Op = "set_stash_settings", StashSettings = [.. settings] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} settings of {settings.Count} stash tabs saved"
                : $"[gateway] {remote} stash tab settings not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The stash tabs bought in the shop go to Auth ("set_stash_tabs") at each change, with the points a purchase left
    // (one write: the tabs and their price; wave 57).
    static void SavePoe2StashTabs(string remote, Poe2InventorySaves saves, IReadOnlyList<SavedStashTab> tabs, uint? points)
    {
        saves.Report(new ControlRequest { Op = "set_stash_tabs", StashTabs = [.. tabs], StashTabPoints = points }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {tabs.Count} bought stash tabs saved" + (points is { } p ? $", shop points {p}" : "")
                : $"[gateway] {remote} bought stash tabs not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The stash tab types (data/poe2/stash-layouts.json, scripts/re/poe2/stash_layouts.py): the shop's tabs
    // (ShopItemToStashId), the sizes, the slotted tabs' slots, what the special tabs hold. Without the shop list (no file,
    // or one written before 2026-12-01) no tab can be bought: say so once.
    static readonly Lazy<Poe2StashLayouts> Poe2StashLayoutTable = new(() =>
    {
        var layouts = Poe2StashLayouts.Load();
        // The Map and Unique tabs' sub-stashes (Game_POE2_STASH_SUBSTASHES=0: they take nothing) and the slotted tabs'
        // CurrencyTab_StackSize stacks with their split on the way out (Game_POE2_TAB_STACKS=0: the item's own size).
        layouts.SubStashesOn = Environment.GetEnvironmentVariable("Game_POE2_STASH_SUBSTASHES") != "0";
        layouts.TabStacksOn = Environment.GetEnvironmentVariable("Game_POE2_TAB_STACKS") != "0";
        if (layouts.ShopTabs.Count > 0 && (layouts.MapTiers.Count == 0 || layouts.UniqueTypes.Count == 0))
            Console.WriteLine($"[gateway] {Poe2StashLayouts.DefaultPath}: no map tiers or unique categories (written before the " +
                "sub-stashes): Map and Unique tabs take nothing and slots keep the items' own stacks; run python scripts/re/poe2/stash_layouts.py");
        if (layouts.ShopTabs.Count == 0)
            Console.WriteLine($"[gateway] {Poe2StashLayouts.DefaultPath}: no shop stash tabs (missing or old): stash tab purchases are " +
                "refused; run python scripts/re/poe2/stash_layouts.py");
        return layouts;
    });

    // Guilds (wave 60): Game_POE2_GUILDS=1 turns them on (live on 1.0: the panel, the guild stash and rejoining);
    // Game_POE2_GUILD_LEADER_TYPE overrides the member type sent for the leader (InstanceGuildPoe2.LeaderType).
    static bool Poe2GuildsOn = Environment.GetEnvironmentVariable("Game_POE2_GUILDS") == "1";
    static readonly byte Poe2GuildLeaderType =
        byte.TryParse(Environment.GetEnvironmentVariable("Game_POE2_GUILD_LEADER_TYPE"), out var leaderType) ? leaderType : InstanceGuildPoe2.LeaderType;

    // The account's whole guild (null: left) goes to Auth ("set_guild") at each change.
    static void SavePoe2Guild(string remote, Poe2InventorySaves saves, SavedGuild? guild)
    {
        saves.Report(new ControlRequest { Op = "set_guild", Guild = guild }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} guild {(guild is null ? "removed" : $"{guild.Name} <{guild.Tag}>, {guild.Points} points")} saved"
                : $"[gateway] {remote} guild not saved: {saved.Error ?? "no answer"}");
        });
    }

    static readonly Lazy<Poe2Microtransactions> Poe2MtxTable = new(() => Poe2Microtransactions.Load());
    static readonly Lazy<Poe2ShopBundles> Poe2BundleTable = new(() => Poe2ShopBundles.Load());
    static readonly Lazy<Poe2MysteryBoxes> Poe2MysteryBoxTable = new(() => Poe2MysteryBoxes.Load());

    // The account's unopened mystery boxes go to Auth ("set_mystery_boxes") after each purchase or opening (wave 58).
    static void SavePoe2MysteryBoxes(string remote, Poe2InventorySaves saves, IReadOnlyList<uint> boxes)
    {
        saves.Report(new ControlRequest { Op = "set_mystery_boxes", MysteryBoxes = [.. boxes] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {boxes.Count} unopened mystery boxes saved"
                : $"[gateway] {remote} mystery boxes not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The account's shop points and owned microtransactions go to Auth ("set_shop") after each purchase or /points
    // (wave 56).
    static void SavePoe2Shop(string remote, Poe2InventorySaves saves, uint points, IReadOnlyList<uint> owned)
    {
        saves.Report(new ControlRequest { Op = "set_shop", ShopPoints = points, Microtransactions = [.. owned] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} shop points {points} and {owned.Count} microtransactions saved"
                : $"[gateway] {remote} shop points {points} not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The character's worn cosmetics go to Auth ("set_cosmetics") after each Equip / Unequip (wave 56).
    static void SavePoe2Cosmetics(string remote, Poe2InventorySaves saves, IReadOnlyList<SavedCosmeticPoe2> worn)
    {
        saves.Report(new ControlRequest { Op = "set_cosmetics", Cosmetics = [.. worn] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {worn.Count} worn cosmetics saved"
                : $"[gateway] {remote} worn cosmetics not saved: {saved.Error ?? "no answer"}");
        });
    }

    // The character's whole list of socketed gems goes to Auth ("set_gems") at each cut (wave 30).
    static void SavePoe2Gems(string remote, Poe2InventorySaves saves, IReadOnlyList<SavedGem> gems)
    {
        saves.Report(new ControlRequest { Op = "set_gems", SkillGems = [.. gems] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {gems.Count} gems saved" : $"[gateway] {remote} gems not saved: {saved.Error ?? "no answer"}");
        });
    }

    static readonly ushort Poe2QuestPassivePoints =
        ushort.TryParse(Environment.GetEnvironmentVariable("Game_POE2_PASSIVE_POINTS"), out var points) ? points : (ushort)0;

    // The gold a character without any starts with (env Game_POE2_GOLD, for tests; PoE2 starts at 0): monsters drop
    // gold piles and a passive refund costs GoldRespecPrices' gold at the level; the gold is saved with the experience.
    static readonly uint Poe2StartingGold =
        uint.TryParse(Environment.GetEnvironmentVariable("Game_POE2_GOLD"), out var gold) ? gold : 0;

    // The character's whole list of allocated passive nodes goes to Auth ("set_passives") at each change (wave 28).
    static void SavePoe2Passives(string remote, Poe2InventorySaves saves, IReadOnlyCollection<int> nodes)
    {
        saves.Report(new ControlRequest { Op = "set_passives", Values = [.. nodes] }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} {nodes.Count} passives saved" : $"[gateway] {remote} passives not saved: {saved.Error ?? "no answer"}");
        });
    }

    // A kill's new level goes to Auth's account store (and the next tickets): the character comes back at that level
    // (its experience into it from "set_progress").
    static void SavePoe2Level(string remote, Poe2InventorySaves saves, int level)
    {
        saves.Report(new ControlRequest { Op = "set_level", Level = level }, saved =>
        {
            Console.WriteLine(saved.Ok ? $"[gateway] {remote} level {level} saved"
                : $"[gateway] {remote} level {level} not saved: {saved.Error ?? "no answer"}");
        });
    }

    static string Poe2AreaId(ushort area) =>
        Poe2Areas.ByHash(area)?.Id ?? Poe2QuestTables.Value.WaypointOf(area)?.Id ?? Poe2TourAreaIds.GetValueOrDefault(area) ?? $"0x{area:x4}";

    // The capture tour (Poe2Tour; dev, off by default): Game_POE2_TOUR names its list of "<area id> <seed> [hash]" lines.
    // Game_POE2_CLIENT_LOG (the client's logs/Client.txt) lets it notice a seed the client cannot generate.
    static readonly Lazy<Poe2Tour?> Poe2TourState = new(() =>
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_TOUR") is not { Length: > 0 } list) return null;
        var tour = new Poe2Tour(list, Poe2AreaHash, clientLog: Environment.GetEnvironmentVariable("Game_POE2_CLIENT_LOG") is { Length: > 0 } log ? log : null);
        try { Console.WriteLine($"[gateway] {tour.Load()}"); }
        catch (IOException e)
        {
            Console.WriteLine($"[gateway] Game_POE2_TOUR: {e.Message}; no tour");
            return null;
        }
        return tour;
    });

    // Area ids the tour's list names, for the areas neither Act 1 nor the waypoint table knows (file names, logs).
    static readonly System.Collections.Concurrent.ConcurrentDictionary<ushort, string> Poe2TourAreaIds = new();

    static ushort? Poe2AreaHash(string id) =>
        Poe2Areas.ById(id)?.Hash ?? Poe2QuestTables.Value.Waypoints.FirstOrDefault(w => w.Id == id)?.Hash;

    // data/walkability/current.json: which area and seed the next walk map belongs to (poe2_walkmap.py --follow), as the
    // Poe2Walkmap.Announce supplies it to scripts/walkmaps.
    static void Poe2Announce(ushort area, uint seed)
    {
        try
        {
            Directory.CreateDirectory("data/walkability");
            GameServer.Core.Saves.SaveFiles.Write("data/walkability/current.json", System.Text.Json.JsonSerializer.Serialize(new
            {
                id = Poe2AreaId(area), seed, hash = area, written = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), nonce = Guid.NewGuid().ToString("N"),
            }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // One stop of the capture tour, once the client is in the world: the stop it arrived at waits for the recorder's
    // files and is recorded; then (or at the first arrival anywhere) the next stop's change area goes out. The transfer
    // that follows asks Auth for a new instance with the stop's seed (setSeed).
    static async Task RunPoe2TourStop(string remote, Poe2Tour tour, ushort area, uint seed, InstanceSessionPoe2 session,
        Func<byte[], string?, Task> send, Action<uint> setSeed, CancellationToken closed)
    {
        try
        {
            if (tour.IsCurrent(area, seed) && tour.Current is { } here)
            {
                tour.MarkArrived();
                bool ok = await tour.WaitForCapture(here, closed);
                tour.Record(here, ok ? "captured" : "not captured", session.ClientAreaHashes);
                Console.WriteLine($"[gateway] {remote} tour: {here.Area} seed {seed} " +
                    (ok ? "captured" : $"NOT captured in {tour.Timeout.TotalSeconds:0} s (is scripts/walkmaps/poe2_walkmap.py --follow running?)") +
                    $"; {tour.Summary()}");
            }
            // An area the tour did not send the player to, while a stop is under way: left alone.
            else if (!tour.Waiting) return;
            if (tour.Next() is not { } next)
            {
                Console.WriteLine($"[gateway] {remote} tour finished: {tour.Summary()}");
                return;
            }
            Poe2TourAreaIds[next.Hash] = next.Area;
            if (session.LeaveFor(next.Hash) is not { } change)
            {
                Console.WriteLine($"[gateway] {remote} tour: the player is already leaving; {next.Area} seed {next.Seed} waits for the next arrival");
                return;
            }
            setSeed(next.Seed);
            await send(change, $"0x2f1 tour: {next.Area} (0x{next.Hash:x4}) seed {next.Seed}; {tour.Summary()}");
        }
        catch (OperationCanceledException) { return; }
        // A seed the client cannot generate: it logs the failure and hangs; the next arrival (after a client restart) goes on.
        var stop = tour.Current;
        for (var until = DateTime.UtcNow.AddMinutes(10); stop is not null && DateTime.UtcNow < until && tour.Current == stop; await Task.Delay(2000))
            if (tour.Failed(stop) is { } failure)
            {
                Console.WriteLine($"[gateway] {remote} tour: {stop.Area} seed {stop.Seed} failed in the client ({failure}); restart the client, the tour goes on at the next arrival");
                return;
            }
    }

    // Use the same room points (boss spots, quest chests, tiles) and fixed object heights for preflight and entry.
    static async Task<ServerLevelsPoe2.AreaData> LoadPoe2Layout(string area, uint seed)
    {
        var levels = ServerLevelsPoe2.Shared;
        if (GenerateTrialFloor(area))
        {
            // An invalid or ambiguous boss room must take the normal later-act rescue path.
            if (await levels.Generated(area, seed) is { } arena)
            {
                try
                {
                    return ServerLevelsPoe2.From(arena) with
                    {
                        Sekhemas = GameServer.Data.Terrain.Generation.Poe2TrialTerrain.BossFloor(arena),
                        TrialRooms = TrialExpeditionsEnabled ? TrialRoomPlan(arena) : []
                    };
                }
                catch (InvalidDataException ex) { Console.WriteLine($"[gateway] {area} trial unavailable ({ex.Message})"); }
            }
            return new("none", null, 0, 0, null, new Dictionary<string, int>());
        }
        var layout = await levels.Load(area, seed);
        if (area is "G1_1" or "G1_town" || Poe2Bosses.Enabled || Poe2QuestObjectsOn || Poe2QuestKillsOn || Poe2TileNpcsOn || Poe2ChestsOn || Poe2QuestMarkers.Enabled)
            layout = await levels.WithPoints(layout, area, seed);
        // A capture records no fixed heights: the room lines' come from the generation (the Tree of Souls' Hooded One).
        return await levels.WithHeights(layout, area, seed);
    }

    // The area's walk map: its capture (data/walkability/<id>_seed<seed>.bin, scripts/walkmaps/poe2_walkmap.py) or the
    // server's generation of it (ServerLevelsPoe2), or null: the walk estimate then goes through walls.
    static Func<int, int, bool>? Poe2Walkability(string remote, ushort area, uint seed, ServerLevelsPoe2.AreaData layout)
    {
        string id = Poe2AreaId(area);
        if (layout.Walkable is { } walkable)
        {
            Console.WriteLine($"[gateway] {remote} walk map {id}_seed{seed} ({layout.Width}x{layout.Height}, {layout.Source})");
            return walkable;
        }
        Console.WriteLine($"[gateway] {remote} no walk map data/walkability/{id}_seed{seed}.bin and none generated: walks go through walls " +
                          "(capture it with scripts/walkmaps/poe2_walkmap.py)");
        return null;
    }

    // The area's exits and other server objects, from its capture (data/walkability/<id>_seed<seed>.objects.json,
    // scripts/walkmaps/poe2_walkmap.py) or the server's generation; none without either.
    internal static (IReadOnlyList<AreaTransitionObjectPoe2> Exits, IReadOnlyList<Poe2Areas.PlacedObject> Objects) Poe2Layout(
        string remote, ushort hash, uint seed, ServerLevelsPoe2.AreaData layout)
    {
        string id = Poe2AreaId(hash);
        if (Poe2Areas.ByHash(hash) is not { } area || layout.Objects is not { } objects)
        {
            Console.WriteLine($"[gateway] {remote} no objects for {id}_seed{seed}: no exits (capture them with scripts/walkmaps/poe2_walkmap.py)");
            return ([], []);
        }
        var notes = new List<string>();
        var exits = Poe2Areas.Exits(area, objects, notes, layout.Entrances, Poe2InAreaTags(layout), layout.RoomDestinations,
            Poe2LaterEntrancePoints(area, layout), layout.Telepads);
        if (Poe2InAreaOn && area.Id == "G5_13") exits = CradleArenaExits(area, layout, exits);
        exits = [.. exits.Select(e => e.InAreaTarget is null ? e : e with { LabelRow = layout.Teleports.FirstOrDefault(t => (t.X, t.Y) == (e.GridX, e.GridY))?.LabelRow })];
        // A lift's transition also has a target of its own (Poe2InAreaExits.Pair): the lift is the one served.
        AreaTransitionObjectPoe2[] lifts = [.. Poe2Lifts(area, layout, notes)];
        exits = [.. exits.Where(e => e.InAreaTarget is null || !lifts.Any(l => (l.GridX, l.GridY) == (e.GridX, e.GridY))), .. lifts];
        if (TrialRoutesEnabled) exits = TrialExits(area, layout, exits);
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {id}: {note}");
        Console.WriteLine($"[gateway] {remote} {id}_seed{seed}: {objects.Count} objects ({layout.Source}), exits " +
            string.Join(", ", exits.Select(e => $"({e.GridX}, {e.GridY}) → " +
                (e.InAreaTarget is { } to ? $"({to.X}, {to.Y}) in the area" : Poe2AreaId(e.DestinationHash16)))));
        return (exits, objects);
    }

    // The strongboxes' guards are in it only while the boxes are on: each table is loaded when it is first asked for.
    static Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Poe2Varieties => Poe2Strongboxes.Enabled ? Poe2VarietiesWithGuards : Poe2VarietiesAlone;
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Poe2VarietiesAlone = new(() => LoadPoe2Varieties(guards: false));
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Poe2VarietiesWithGuards = new(() => LoadPoe2Varieties(guards: true));

    static IReadOnlyDictionary<string, Poe2Monsters.Variety> LoadPoe2Varieties(bool guards)
    {
        Poe2AnimationClockReport();
        if (Poe2MonsterTags.Shared.Count == 0)
            Console.WriteLine($"[gateway] PoE2 monster tags: no {Poe2MonsterTags.DefaultPath} (scripts/re/poe2/monster_tags.py): damage against Undead or Demons counts against none");
        return Poe2ResistantVarieties(Poe2ArmedVarieties(Poe2StrongboxVarieties(Poe2EndgameVarieties(Poe2LaterVarieties(Poe2Monsters.Load())), guards)));
    }

    // The resistances the monsters have of their own (data/poe2/monster-resistances.json, scripts/re/poe2/monster_resistances.py).
    static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2ResistantVarieties(IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties)
    {
        if (!Poe2MonsterResistances.Enabled) { Console.WriteLine("[gateway] PoE2 monster base resistances: off (Game_POE2_MONSTER_BASE_RESISTANCES=0)"); return varieties; }
        var table = Poe2MonsterResistances.Load();
        if (table.Count == 0)
        {
            Console.WriteLine($"[gateway] PoE2 monster base resistances: no {Poe2MonsterResistances.DefaultPath} (scripts/re/poe2/monster_resistances.py): " +
                              "monsters resist by their modifiers only");
            return varieties;
        }
        var resistant = table.Attach(varieties);
        Console.WriteLine($"[gateway] PoE2 monster base resistances: {resistant.Values.Count(v => v.ResistanceRows is not null)} of {resistant.Count} varieties");
        return resistant;
    }

    // What the monsters hold (data/poe2/monster-weapons.json, scripts/re/poe2/monster_weapons.py): the client draws a
    // monster's weapons only from the slots the server names in its Inventories component, and fires a bow's arrow only
    // with the bow in its hands (Poe2MonsterWeapons). Without the file every monster has bare hands, as before.
    static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2ArmedVarieties(IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties)
    {
        if (!Poe2MonsterWeapons.Enabled) { Console.WriteLine("[gateway] PoE2 monster weapons: off (Game_POE2_MONSTER_WEAPONS=0)"); return varieties; }
        var table = Poe2MonsterWeapons.Load();
        if (table.Count == 0)
        {
            Console.WriteLine($"[gateway] PoE2 monster weapons: no {Poe2MonsterWeapons.DefaultPath} (scripts/re/poe2/monster_weapons.py): " +
                              "monsters hold nothing, and a bow monster shoots no arrow");
            return varieties;
        }
        var armed = table.Attach(varieties);
        Console.WriteLine($"[gateway] PoE2 monster weapons: {armed.Values.Count(v => v.Weapons is not null)} of {armed.Count} varieties hold something");
        return armed;
    }

    // The animation clock's data (data/poe2/animation-clips.json, scripts/re/poe2/animation_clips.py) and its startup line:
    // how many varieties' melee swings it times by their contact event or sweep, and the gaps by reason. Each gap met in
    // play is logged once (PORTING-POE2.md, "Hit timing from animation data").
    static void Poe2AnimationClockReport()
    {
        Poe2AnimationClips.Log = line => Console.WriteLine($"[gateway] {line}");
        if (Poe2VoiceLines.Shared.Count == 0)
            Console.WriteLine($"[gateway] PoE2 boss voices: no {Poe2VoiceLines.DefaultPath} (scripts/re/poe2/voice_lines.py): no boss waits for his line");
        if (!Poe2AnimationClips.Enabled) { Console.WriteLine("[gateway] PoE2 animation clock: off (Game_POE2_ANIMATION_CLOCK=0)"); return; }
        _ = Poe2PlayerClips.Shared;     // read now, so that what its file lacks is said at the start and not with the first player
        var clips = Poe2AnimationClips.Shared;
        if (clips.VarietyCount == 0)
        {
            Console.WriteLine($"[gateway] PoE2 animation clock: no {Poe2AnimationClips.DefaultPath} (scripts/re/poe2/animation_clips.py): " +
                              "every hit keeps the earlier timing (a gap)");
            return;
        }
        var (n, sweep, contact, gaps) = clips.MeleeCoverage();
        Console.WriteLine($"[gateway] PoE2 animation clock: {clips.VarietyCount} varieties; melee of {n}: {contact} by contact event, " +
                          $"{sweep} by sweep, {n - contact - sweep} gaps (" +
                          string.Join("; ", gaps.OrderByDescending(g => g.Value).Select(g => $"{g.Value} {g.Key}")) + ")");
        // The keys an ACT lacks play their Animation.dat fallback (Game_POE2_ANIMATION_FALLBACK); an older file has none.
        if (Poe2AnimationClips.FallbacksEnabled && clips.FallbackCount == 0)
            Console.WriteLine($"[gateway] PoE2 animation clock: {Poe2AnimationClips.DefaultPath} has no Animation.dat fallbacks: " +
                              "rerun scripts/re/poe2/animation_clips.py (a MeleeCombo or MeleeFire swing whose ACT has only Melee stays a gap)");
    }
    /// <summary>The line for a hit table from before it said what a dodge roll avoids, null when all is well.</summary>
    internal static string? RollDataMissing(bool avoids, Poe2HitTypes hits) => !avoids || hits.KnowsDodged ? null
        : $"[gateway] WARNING: {Poe2HitTypes.DefaultPath} has no \"dodge\" field, a dodge roll avoids nothing: run scripts/re/poe2/monster_hit_types.py again";

    static readonly Lazy<IReadOnlyList<Poe2Monsters.LevelStats>> Poe2MonsterLevels = new(() => Poe2Monsters.LoadLevels());
    // Without data/poe2/item-types.json (scripts/re/poe2/item_types.py) monsters drop nothing.
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Items.ItemType>> Poe2ItemTypes = new(() =>
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_DROP_CHANCE"), out int chance)) Poe2Items.DropChance = chance;
        if (int.TryParse(Environment.GetEnvironmentVariable("Game_POE2_GOLD_CHANCE"), out int gold)) Poe2Drops.GoldChance = gold;
        // The uniques (wave 70; data/poe2/uniques.json, scripts/re/poe2/uniques.py): what a saved or worn unique is.
        Poe2Uniques.Current = Poe2Uniques.Load();
        Poe2Uniques.Current.Affixes = Poe2ModTable.Value;
        // The skills that item modifiers grant (data/poe2/mod-skills.json, scripts/re/poe2/mod_skills.py); without it none does.
        Poe2ModSkills.Current = Poe2ModSkills.Load(Poe2GemTable.Value);
        // Game_POE2_UNIQUE="The Wicked Quill|Bramblejack" hands those uniques out at each entry (a test aid).
        InstanceSessionPoe2.TestUniques = Environment.GetEnvironmentVariable("Game_POE2_UNIQUE");
        Console.WriteLine($"[gateway] PoE2 uniques: {Poe2Uniques.Current.Count}");
        var types = Poe2Items.Load();
        // The granted skills of wands, staves and sceptres in the items sent (Game_POE2_GRANTED_SKILL_ITEMS=0: none).
        UsePoe2GrantedSkills(types, Poe2GrantedSkillItems.Enabled);
        return types;
    });

    static void UsePoe2GrantedSkills(IReadOnlyDictionary<string, Poe2Items.ItemType> types, bool on)
    {
        Poe2GrantedSkillItems.Current = on ? Poe2GrantedSkillItems.Load(types, Poe2GemTable.Value) : null;
        if (Poe2GrantedSkillItems.Current is not { } granted) return;
        var (bases, prices) = granted.Counts;
        Console.WriteLine($"[gateway] PoE2 granted skills in items: {bases} bases, {prices} prices"
            + (prices == 0 ? " (vendor prices lack them: install_data.py --client-tables)" : ""));
    }

    // Unearth's Bone Crawler at a level (data/poe2/monster-varieties.json): the player's, or a socketed Unearth gem's
    // (gems.json "minionLevel"); null: Unearth then raises nothing.
    // The variety the companion of each tameable beast is, by the beast's HASH16.
    static readonly Lazy<Dictionary<ushort, Poe2Monsters.Variety>> Poe2Beasts = new(() => Poe2Monsters.Beasts(Poe2Varieties.Value));

    static Poe2Monster? Poe2Minion(string remote, byte level, string variety = Poe2Monsters.UnearthMinion)
    {
        var notes = new List<string>();
        var minion = Poe2Monsters.InArea([new(variety, null, null, 0, 0, 0)], Poe2Varieties.Value, level,
            Poe2MonsterLevels.Value, notes, minion: true).FirstOrDefault();
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} minion: {note}");
        if (minion is null) Console.WriteLine($"[gateway] {remote} no {variety} in {Poe2Monsters.DefaultPath}: its skill summons nothing (scripts/re/poe2/monster_varieties.py)");
        return minion is not null ? Poe2MonsterSkillTable.Value.EquipMinion(minion) : null;
    }

    /// <summary>Game_POE2_PACKS=0 leaves the packs out (only the capture's monsters).</summary>
    static bool Poe2PacksOn = Environment.GetEnvironmentVariable("Game_POE2_PACKS") != "0";

    static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>>> Poe2Packs = new(() => Poe2EndgamePacks(Poe2LaterPacks(Poe2MonsterPacks.Load())));

    // The packs' members on the area's walk map. A waystone's map (`run`) has them only on ground the player reaches, for the rares
    // or all of them may have to die (InstanceSessionPoe2.SetObjective), and its pack size spreads that many more (wave 105).
    // Nothing without a walk map.
    internal static List<Poe2Areas.PlacedObject> Poe2AreaPacks(IReadOnlyList<Poe2MonsterPacks.Pack> packs, ServerLevelsPoe2.AreaData layout,
        (int X, int Y) spawn, IReadOnlyList<AreaTransitionObjectPoe2> exits, Poe2Waystones.MapRun? run, Random random,
        List<int>? packOf = null, List<Poe2MonsterPacks.Pack>? packRows = null,
        (Func<int, int, bool> Walkable, int Cells)? post = null, IReadOnlyList<(int X, int Y)>? clear = null, List<bool>? companions = null, int monsters = 0)
    {
        if (layout.Walkable is not { } walkable || layout.Cells is not { } cells) return [];
        int count = post?.Cells ?? cells.Count(c => c >= 1);
        if (post is { } own) walkable = own.Walkable;
        if (run is not null)
        {
            walkable = Poe2MonsterPacks.Reached(walkable, layout.Width, layout.Height, spawn,
                exits.Where(e => e.InAreaTarget is not null).Select(e => ((e.GridX, e.GridY), e.InAreaTarget!.Value)), out count);
            if (count > 0) monsters = (int)Math.Round(monsters * (run.PackCells(count) / (double)count));
            count = run.PackCells(count);
        }
        return Poe2MonsterPacks.Place(packs, walkable, layout.Width, layout.Height, count, [spawn, .. exits.Select(e => (e.GridX, e.GridY)), .. clear ?? []],
            random, packOf, packRows, Poe2PacksKeepOut(layout, Poe2IntroClear.KeepOut([.. layout.Objects ?? [], .. layout.QuestTiles], walkable, layout.Width, layout.Height)),
            variety => Poe2Varieties.Value.GetValueOrDefault(variety)?.Body.Size ?? 0, companions, monsters);
    }

    // The monsters the area's capture (or generation) places, and the packs the server spreads over its walk map (data/poe2/monster-packs.json),
    // of the varieties in data/poe2/monster-varieties.json.
    static IReadOnlyList<Poe2Monster> Poe2AreaMonsters(string remote, ushort hash, uint seed, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        ServerLevelsPoe2.AreaData layout, (int X, int Y) spawn, IReadOnlyList<AreaTransitionObjectPoe2> exits, string? instanceKey = null,
        Poe2Waystones.MapRun? run = null, byte? areaLevel = null, CharacterClass? @class = null, IReadOnlyList<ServerObjectPoe2>? sent = null)
    {
        string id = Poe2AreaId(hash);
        if (Poe2Varieties.Value.Count == 0)
        {
            Console.WriteLine($"[gateway] {remote} no {Poe2Monsters.DefaultPath}: no monsters");
            return [];
        }
        var notes = new List<string>();
        // A waystone's map (wave 105) is at its tier's area level (MapTiers).
        byte level = run is { } mapRun ? mapRun.Level : areaLevel ?? Poe2Areas.ByHash(hash)?.Level ?? 1;
        var random = ServerRandom.Create();
        var packOf = new List<int>();
        var packCells = new Dictionary<(int X, int Y), int>();
        // The additional monsters that only a pack's rare is made of (Game_POE2_PACK_EXTRAS=none).
        HashSet<(int X, int Y)>? companions = Poe2MonsterPacks.Additions == Poe2MonsterPacks.AdditionalRule.None ? [] : null;
        // Each pack's MonsterPacks row (by pack index): its rarity numbers and leaders (wave 66); captured and generated
        // areas take the same path.
        var packRows = new List<Poe2MonsterPacks.Pack>();
        // The Deserted Post's packs stand on its own ground (Plunder's Point has none of its own in the tables), and off its Verisium (ours).
        var post = Poe2DesertedPost.Enabled && layout.Walkable is { } ground ? Poe2DesertedPost.Ground(id, objects, ground, layout.Width, layout.Height) : null;
        if (layout.Walkable is not null && Poe2PacksOn && Poe2Packs.Value.TryGetValue(post is null ? id : Poe2DesertedPost.SubArea, out var packs) && layout.Cells is not null)
        {
            List<bool>? drawn = companions is null ? null : [];
            var placed = Poe2AreaPacks(packs, layout, spawn, exits, run, random, packOf, packRows, post,
                post is null ? [] : [.. objects.Where(o => Poe2DesertedPost.Types.Contains(o.Type)).Select(o => (o.X, o.Y))], drawn,
                post is null && Poe2MonsterPacks.ByAreaNumber ? Poe2MonsterPacks.MonstersOf(id, Poe2MonsterMods.Value.Areas?.GetValueOrDefault(id)?.Monsters ?? 0) : 0);
            for (int i = 0; i < drawn?.Count; i++) if (drawn[i]) companions!.Add((placed[i].X, placed[i].Y));
            Console.WriteLine($"[gateway] {remote} {id}: {placed.Count} pack monsters from {packs.Count} packs");
            for (int i = 0; i < placed.Count; i++) packCells[(placed[i].X, placed[i].Y)] = packOf[i];
            objects = [.. objects, .. placed];
        }
        else if (!Poe2Packs.Value.ContainsKey(id))
            Console.WriteLine($"[gateway] {remote} {id}: no packs in {Poe2MonsterPacks.DefaultPath} (scripts/re/poe2/monster_varieties.py)");
        // The area's bosses at their rooms' "mapboss" points (wave 75, Game_POE2_BOSSES=1).
        objects = Poe2BossObjects(remote, id, instanceKey ?? $"{hash:x4}", objects, layout, run is null ? null : layout);
        if (layout.Sekhemas is { } route)
            objects = [.. SekhemasBossPlacement(route), .. TrialRoomEnemies(layout.TrialRooms)];
        // Those of a room's own objects that wait come with the ones of its points, below.
        Poe2Areas.PlacedObject[] waiting = Poe2RoomMonsters.Enabled ? [.. objects.Where(Poe2RoomMonsterTable.Value.Waits)] : [];
        if (waiting.Length > 0) objects = [.. objects.Except(waiting)];
        var monsters = Poe2AtTheirLevels(objects, Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes);
        monsters = Poe2RarityMonsters(remote, id, monsters, packCells, packOf.Count == 0 ? 0 : packOf.Max() + 1, random, packRows,
            run is null ? null : run.Adjust, companions: companions);
        monsters = [.. monsters, .. Poe2NamedRareMonsters(remote, id, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))], level, random),
            .. Poe2ArenaTestMonsters(remote, id, objects, level, random), .. Poe2SpiritMonsters(remote, id, objects, level),
            .. Poe2FungalDaemons(remote, id, objects, level)];
        monsters = Poe2BossMonsters(remote, id, monsters, level, random);
        if (layout.TrialRooms.Count > 0)
            monsters = PrepareRoomGuards(monsters, layout.TrialRooms, random);
        if (TrialRoutesEnabled && id == Poe2ChaosTrial.Arena)
            monsters = ChaosTrialMonsters(remote, monsters, level, layout, random);
        var walkable = layout.Walkable;
        if (Poe2Strongboxes.Enabled && instanceKey is not null && walkable is not null)
        {
            var boxes = Poe2StrongboxesOf(remote, id, instanceKey, level, layout, [spawn, .. exits.Select(e => (e.GridX, e.GridY))],
                [.. objects.Select(o => (o.X, o.Y)), .. monsters.Where(m => !m.Dormant).Select(m => (m.Object.GridX, m.Object.GridY))]);
            layout = Poe2ClosedByStrongboxes(layout, boxes);
            walkable = layout.Walkable ?? walkable;
            monsters = [.. monsters, .. Poe2StrongboxGuards(boxes, Poe2Varieties.Value, level, Poe2MonsterLevels.Value, Poe2MonsterMods.Value, walkable, random, notes)];
        }
        monsters = [.. monsters, .. Poe2ObeliskSoldiers(remote, [.. (sent ?? []).Where(o => string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase)).Select(o => (o.GridX, o.GridY))], level, random, notes)];
        monsters = [.. monsters, .. Poe2BasinAcolyte(objects, level, random, notes)];
        monsters = [.. monsters, .. Poe2RitualGuards(remote, objects, level, walkable, random, notes)];
        if (Poe2EssencePrisons.Enabled && instanceKey is not null && walkable is not null)
        {
            var imprisoned = Poe2PrisonMonsters(Poe2PrisonsOf(remote, id, instanceKey, level, layout, [spawn, .. exits.Select(e => (e.GridX, e.GridY))],
                [.. objects.Select(o => (o.X, o.Y)), .. monsters.Where(m => !m.Dormant).Select(m => (m.Object.GridX, m.Object.GridY)),
                    .. (Poe2PlacedStrongboxes.GetValueOrDefault(instanceKey) ?? []).Select(b => (b.X, b.Y))]),
                Poe2Packs.Value.GetValueOrDefault(id) ?? [], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, Poe2MonsterMods.Value, walkable, random, notes,
                Poe2PrisonTable.Value.VarietyHashes);
            monsters = [.. monsters, .. imprisoned];
            Poe2PlacedPrisons[instanceKey] = Poe2PrisonsWith(Poe2PlacedPrisons[instanceKey], imprisoned);
        }
        monsters = [.. monsters, .. Poe2CampMonsters(remote, id, layout, monsters, level, random)];
        if (Poe2QuestObjectsOn && id == "G4_3_2")
            monsters = [.. monsters, .. Poe2SirenGuards(Poe2QuestChestPlaces(layout), level, notes, Poe2Varieties.Value, Poe2MonsterLevels.Value)];
        monsters = Poe2SkilledMonsters(remote, id, monsters, @class);   // wave 96, Game_POE2_MONSTER_SKILLS=1
        monsters = Poe2EmergeMonsters(remote, id, monsters);
        if (Poe2RoomMonsters.Enabled)
            monsters = Poe2WithRoomMonsters(remote, id, monsters, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)), .. waiting.Select(o => new Poe2Bosses.RoomPoint(o.Type, o.X, o.Y, o.Rotation, o.Room ?? ""))],
                level, Poe2MonsterEmerge.Enabled ? Poe2RoomMonsters.Sleepers : Poe2RoomMonsters.Sleeping.None);
        if (Poe2RoomSpawners.Enabled && Poe2MonsterEmerge.Enabled) monsters = Poe2WithSpawned(remote, id, monsters, [.. layout.Objects ?? [], .. layout.TileSpawners], level);
        monsters = Poe2WithPigs(remote, id, monsters, [.. layout.Objects ?? [], .. layout.TileSpawners], level);
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {id}: {note}");
        Console.WriteLine($"[gateway] {remote} {id}: {monsters.Count} monsters " +
            string.Join(", ", monsters.Select(m => $"{m.VarietyId.Split('/')[^1]} ({m.Object.GridX}, {m.Object.GridY}) life {m.Object.Life}")));
        return monsters;
    }

    static readonly Lazy<IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType>> Poe2ObjectTypes = new(() => Poe2LaterObjectTypes(Poe2Act1ObjectTypes()));

    // A file written before server_objects.py named each NPC's option source ("talkFrom") misses the NPCs placed under an
    // Id without an .ot of its own (the Tree of Souls' kneeling Una) and keeps the old variant rule: say so.
    static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Poe2Act1ObjectTypes()
    {
        var types = Poe2ServerObjects.Load();
        if (types.Count > 0 && !Poe2ServerObjects.HasTalkSources([.. types.Values]))
            Console.WriteLine($"[gateway] {Poe2ServerObjects.DefaultPath} has no \"talkFrom\": rerun python scripts/re/poe2/server_objects.py " +
                              "(NPCs placed under an Id without an .ot, the variants' options by NPCs column _10)");
        return types;
    }

    // The NPCs, waypoint and other server objects the area's capture places, of the types in
    // data/poe2/server-objects.json (the session sets their states for the player's quest flags).
    static IReadOnlyList<ServerObjectPoe2> Poe2AreaServerObjects(string remote, ushort hash, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        byte? areaLevel = null, IReadOnlyCollection<(int X, int Y)>? finishedAltars = null)
    {
        string id = Poe2AreaId(hash);
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types;
        // Wave 102: the Act 1 quest objects, only with Game_POE2_QUEST_OBJECTS=1 (Poe2QuestObjects; the Merge leaves out
        // the camp's bench, which Poe2Benches owns). Wave 106: the crafting stations, unless Game_POE2_BENCHES=0.
        try
        {
            types = Poe2QuestObjectsOn ? Poe2QuestObjects.Merge(Poe2ObjectTypes.Value, Poe2QuestObjectTypes.Value, trials: TrialRoutesEnabled) : Poe2ObjectTypes.Value;
            if (Poe2Benches.Enabled) types = Poe2Benches.With(types);
            types = Poe2WithControllerType(types);
        }
        catch (System.Text.Json.JsonException e)
        {
            // An older file (wave 27 changed its talk entries): the area goes without NPCs rather than without a player.
            Console.WriteLine($"[gateway] {remote} {Poe2ServerObjects.DefaultPath} not readable ({e.Message}); no NPCs. " +
                              "Rerun scripts/re/poe2/server_objects.py");
            return [];
        }
        if (types.Count == 0)
        {
            Console.WriteLine($"[gateway] {remote} no {Poe2ServerObjects.DefaultPath}: no NPCs");
            return [];
        }
        var notes = new List<string>();
        // A monster-shaped NPC (Lachlann, Delwyn) is registered at the area's monster level, as the area's monsters are.
        byte level = areaLevel ?? Poe2Areas.ByHash(hash)?.Level ?? 1;
        // 2026-12-04: the fallen Hooded One's controller by him; the quest blockers only when they are on and this server
        // can open them (Program.Poe2QuestObjects.cs).
        if (Poe2MentorController.Enabled && types.ContainsKey(Poe2MentorController.Controller)) objects = Poe2MentorController.WithController(objects);
        objects = Poe2ServedBlockers(remote, id, objects);
        if (!InstanceSessionPoe2.FungalBursts) objects = [.. objects.Where(o => o.Type is not (InstanceSessionPoe2.FungalSpawner or InstanceSessionPoe2.FungalPit))];
        var placed = Poe2ServerObjects.InArea(objects, types, notes, level, Poe2MonsterLevels.Value);
        if (Poe2Benches.Enabled) placed = Poe2Benches.WithTransitions(placed);
        placed = Poe2RitualAltars.With(placed, objects, finishedAltars);
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {id}: {note}");
        if (Poe2QuestObjectsOn)
            foreach (var (type, reason) in Poe2QuestObjects.NotCreated(objects.Select(o => o.Type), types))
                Console.WriteLine($"[gateway] ERROR {remote} {id}: QUEST OBJECT NOT CREATED {type}: {reason}. Its quest cannot go on");
        Console.WriteLine($"[gateway] {remote} {id}: {placed.Count} server objects " +
            string.Join(", ", placed.Select(o => $"{o.TypePath.Split('/')[^1]} ({o.GridX}, {o.GridY}{(o.Height is float z ? $", z {z}" : "")})")));
        return placed;
    }

    // An area this Gateway does not serve (started without Game_POE2_LATER_ACTS or Game_POE2_ENDGAME, say) has no way out,
    // even when its level was generated: to the camp, or every login would end there. So does a login into any area without
    // a level. An area somebody chose (the capture tour's, Game_POE2_START_AREA) needs no way out.
    internal static ushort? Poe2LoginRescue(string remote, ushort hash, ServerLevelsPoe2.AreaData layout, bool login, bool chosen = false)
    {
        ushort camp = Poe2Areas.ById("G1_town")!.Hash;
        bool unserved = !chosen && Poe2Areas.ByHash(hash) is null;
        if (hash == camp || !unserved && !(login && layout.Source == "none")) return null;
        Console.WriteLine($"[gateway] {remote} {Poe2AreaId(hash)} {(unserved ? "is not served" : "was not generated")}: sending the player to G1_town");
        return camp;
    }

    // Where the player goes from an area without a level or one that is not served, or null: it stays.
    internal static ushort? Poe2Rescue(string remote, ushort hash, ServerLevelsPoe2.AreaData layout, bool login, bool chosen = false) =>
        Poe2LaterRescue(remote, hash, layout) ?? Poe2EndgameRescue(remote, hash, layout) ?? Poe2LoginRescue(remote, hash, layout, login, chosen);

    // Where the player appears: by the area's waypoint after a waypoint travel, by the exit back to the area the ticket's
    // transfer left, else (a login, or a transfer from an area with no exit back) by the exit to the area's first
    // connection (its entrance1: the way in), else the middle of Clearfell Encampment.
    internal static (int X, int Y) Poe2Spawn(string remote, uint ticket, ushort hash, IReadOnlyList<AreaTransitionObjectPoe2> exits,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, Func<int, int, bool>? walkable,
        IReadOnlyList<GameServer.Data.Terrain.Generation.Poe2RoomPoint>? points = null, string? before = null, (int X, int Y)? mapSpawn = null)
    {
        bool transferred = Poe2Areas.CameFrom.TryRemove(ticket, out var came);
        ushort from = came?.From ?? 0;
        if (Poe2ArrivalOverride is { } test && Poe2AreaId(hash) == test.Area)
        {
            Console.WriteLine($"[gateway] {remote} arrives at ({test.X}, {test.Y}) (Game_POE2_ARRIVE)");
            return (test.X, test.Y);
        }
        if (!transferred && Poe2SpawnOverride is { } at)
        {
            Console.WriteLine($"[gateway] {remote} logs in at ({at.X}, {at.Y}) (Game_POE2_SPAWN)");
            return at;
        }
        // The Riverbank's only connection is at the far end, beyond the Miller.
        if (!transferred && Poe2AreaId(hash) == "G1_1")
        {
            foreach (var point in (points ?? []).Where(p => p.Room.EndsWith("/entrance_intro.arm", StringComparison.OrdinalIgnoreCase)
                         && p.Name is "default1" or "default2").OrderBy(p => p.Name, StringComparer.Ordinal))
                if (walkable is null || walkable(point.X, point.Y)) return (point.X, point.Y);

            // Captures without named points still have the introduction's visit trigger.
            var marker = objects.FirstOrDefault(o => o.Type.EndsWith("/1_1/Objects/VisitedQuestFlag", StringComparison.Ordinal));
            if (marker is not null && (walkable is null || walkable(marker.X, marker.Y))) return (marker.X, marker.Y);
            Console.WriteLine($"[gateway] {remote} missing Riverbank entrance, using seed-1 default1");
            return (1095, 307);
        }
        if (came is { ByPortal: true } && Poe2PortalArrival(remote, came, objects, walkable) is { } byPortal) return byPortal;
        if (mapSpawn is { } entryCell) return entryCell;
        // However a character comes to the refuge for the first time (not back from a map), it is before the door.
        if (before is not null) came = (came ?? new(0)) with { ByWaypoint = false, Landing = before };
        if (came is { ByWaypoint: true } && Poe2Areas.WaypointArrival(objects, walkable) is { } byWaypoint)
        {
            Console.WriteLine($"[gateway] {remote} arrives at ({byWaypoint.X}, {byWaypoint.Y}), by the waypoint");
            return byWaypoint;
        }
        // A way that ends at a point of its own (the lift out of the Temple of Kopec, by the time portal).
        if (came?.Landing is { } landing && points?.FirstOrDefault(p => p.Name == landing && (walkable is null || walkable(p.X, p.Y))) is { } land)
        {
            Console.WriteLine($"[gateway] {remote} arrives at ({land.X}, {land.Y}), {landing}");
            return (land.X, land.Y);
        }
        // The town's lumbermill transition is outside the walk grid. The room names
        // the inbound landing by connection index, independently of the exit object.
        if (came is { ByWaypoint: false, ByPortal: false } && Poe2AreaId(hash) == "G1_town" &&
            from == Poe2Areas.ById("G1_1")!.Hash)
        {
            var entry = points?.FirstOrDefault(p => p.Name == "entrance1" && (walkable is null || walkable(p.X, p.Y)));
            if (entry is not null)
            {
                Console.WriteLine($"[gateway] {remote} G1_town from Riverbank at entrance1 ({entry.X}, {entry.Y})");
                return (entry.X, entry.Y);
            }
            // Older captures can lack named points. Never fall back to the blocked gate.
            return Poe2Areas.WaypointArrival(objects, walkable) ?? InstanceSessionPoe2.G1TownSpawn;
        }
        if (!transferred && Poe2Areas.ByHash(hash) is { Town: false, Connections: [var first, ..] } && Poe2Areas.ById(first) is { } way)
            from = way.Hash;
        var named = points?.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)).ToList();
        if (from != 0 && Poe2Areas.Arrival(from, exits, objects, walkable, named) is { } arrival)
        {
            // The return gate to G4_town can sit offshore, beyond the walkable edge.
            // The wharf's boat waypoint marks the landing on the entrance side.
            if (Poe2AreaId(hash) == "G5_1" && walkable is not null && !walkable(arrival.X, arrival.Y)
                && Poe2LaterArrival(remote, hash, exits, objects, walkable) is { } dock && walkable(dock.X, dock.Y))
                return dock;
            Console.WriteLine($"[gateway] {remote} arrives at ({arrival.X}, {arrival.Y}), by the exit to {Poe2AreaId(from)}");
            return arrival;
        }
        // A transfer from an area this one has no exit to (G1_1 to G1_2): the way in, as at a
        // login. It fell through to the camp's spawn cell, which is outside Clearfell's walkable ground (live 2026-12-09).
        if (transferred && Poe2Areas.ByHash(hash) is { Town: false, Connections: [var entrance, ..] } && Poe2Areas.ById(entrance) is { } wayIn
            && Poe2Areas.Arrival(wayIn.Hash, exits, objects, walkable, named) is { } atEntrance)
        {
            Console.WriteLine($"[gateway] {remote} arrives at ({atEntrance.X}, {atEntrance.Y}), by the exit to {wayIn.Id} (no exit back to {Poe2AreaId(from)})");
            return atEntrance;
        }
        if (Poe2LaterArrival(remote, hash, exits, objects, walkable) is { } later) return later;
        // The camp's middle is no place in another area: by its waypoint, when it has one.
        return (Poe2Areas.ByHash(hash) is { Town: false } ? Poe2Areas.WaypointArrival(objects, walkable) : null) ?? InstanceSessionPoe2.G1TownSpawn;
    }

    // Every entry into one area, logins and transfers alike, at a cell from env Game_POE2_ARRIVE ("G1_2:1138,1306": next
    // to Clearfell's Rotting Guards), to test a fight without the walk there. A test aid, not a game rule.
    static readonly (string Area, int X, int Y)? Poe2ArrivalOverride =
        Environment.GetEnvironmentVariable("Game_POE2_ARRIVE")?.Split(':', ',') is [var area, var ax, var ay]
            && int.TryParse(ax, out int arriveX) && int.TryParse(ay, out int arriveY) ? (area, arriveX, arriveY) : null;

    // A login's cell from env Game_POE2_SPAWN ("x,y"), for testing far from an area's entrance; transfers still arrive
    // by their exit.
    static readonly (int X, int Y)? Poe2SpawnOverride =
        Environment.GetEnvironmentVariable("Game_POE2_SPAWN")?.Split(',') is [var sx, var sy]
            && int.TryParse(sx, out int x) && int.TryParse(sy, out int y) ? (x, y) : null;

    // How long the Gateway waits for the client's C→S 0x355 after a change area before it transfers anyway.
    static readonly TimeSpan Poe2LeaveTimeout = TimeSpan.FromSeconds(2);

    /// <summary>What the read loop waits for beside the client's next message: that the player leaves, or, <paramref name="gone"/> seconds after
    /// she did, the end of <see cref="Poe2LeaveTimeout"/>.</summary>
    internal static Task Poe2LeaveWait(Task leaving, double? gone, CancellationToken stop) => gone is not { } since ? leaving
        : Task.Delay((int)Math.Ceiling(Math.Max(0, Poe2LeaveTimeout.TotalMilliseconds - since * 1000)), stop);

    // A destination without a level is replaced before the 0x29, unless Game_POE2_RESCUE_FIRST=0. Without it the rescue after the client's
    // 0x9a needs a client that can build the level itself. That the client bears the wait for up to nine generations before
    // the 0x29, and a 0x29 to another area than its 0x2f1 named, has not been seen.
    static bool Poe2RescueFirst = Environment.GetEnvironmentVariable("Game_POE2_RESCUE_FIRST") != "0";

    /// <summary>The transfer <paramref name="r"/>, or when its area has no level one to the first of its rescue towns that has
    /// (Poe2Travel.RescueTowns); the last one Auth moved the character to when none has.</summary>
    internal static async Task<ControlResponse> Poe2AreaWithLevel(string remote, ControlResponse r, ServerLevelsPoe2 levels, Func<ushort, Task<ControlResponse>> transfer)
    {
        if (Poe2Areas.ByHash(r.Area) is not { } area || await levels.HasLevel(area.Id, r.Seed)) return r;
        foreach (var town in Poe2Travel.RescueTowns(area))
        {
            // Auth moves the character with each answer: the last one asked for counts, with a level or without.
            var next = await transfer(town.Hash);
            if (!next.Ok) { Console.WriteLine($"[gateway] {remote} transfer to {town.Id} failed: {next.Error}"); continue; }
            r = next;
            if (!await levels.HasLevel(town.Id, r.Seed)) continue;
            Console.WriteLine($"[gateway] {remote} {area.Id} has no level: to {town.Id} instead");
            break;
        }
        return r;
    }

    // Auth moves the character to the destination and issues its ticket; 0x29 sends the client there (it reconnects
    // to this Gateway with that ticket).
    // A seed (the capture tour) asks for a new instance with that seed: the destination's 0x1e carries it.
    // False: Auth refused or did not answer, and the client was sent nowhere.
    static async Task<bool> TransferPoe2(string remote, uint ticket, ushort from, ushort area, bool byWaypoint, InstanceKeyring keyring,
        Func<byte[], string?, Task> send, uint seed = 0, ulong instance = 0, InstanceSessionPoe2.PortalTravel? portal = null,
        Poe2Endgame.OpenMap? map = null, string? atlasKey = null, string? landing = null)
    {
        var r = map is not null && atlasKey is not null
            ? await TransferPoe2Map(atlasKey, ticket, map, request => InstanceControl.CallAsync(request))
            : await InstanceControl.CallAsync(new ControlRequest { Op = "transfer", Ticket = ticket, Area = area, New = seed != 0 && instance == 0,
                Seed = instance == 0 ? seed : 0, Instance = instance });
        // The portal's instance is gone (its lifetime after the last player left): a new one of the area. Only when Auth says so: after
        // any other failure (no answer in time) the one left may still be there. An open map's is TransferPoe2Map's.
        if (r.InstanceGone && instance != 0 && map is null && portal is not null)
        {
            Console.WriteLine($"[gateway] {remote} portal's instance {instance} of 0x{area:x4} is gone ({r.Error}): a new one");
            r = await InstanceControl.CallAsync(Poe2AfterExpiry(ticket, area, 0));
            portal = portal with { ArriveAt = null };
        }
        if (!r.Ok)
        {
            Console.WriteLine($"[gateway] {remote} transfer to 0x{area:x4} failed: {r.Error}");
            return false;
        }
        // An open map's level was made before its waystone was taken (PreparePoe2Map); the tour keeps its seed.
        if (Poe2RescueFirst && map is null && Poe2TourState.Value is null
            && await Poe2AreaWithLevel(remote, r, ServerLevelsPoe2.Shared, to => InstanceControl.CallAsync(new ControlRequest { Op = "transfer", Ticket = ticket, Area = to })) is var served && served != r)
            (r, from, byWaypoint, portal, landing) = (served, area, false, null, null);   // as if it came out of the area without a level
        // The destination's level is made while the client reconnects: its entry waits for it (ServerLevelsPoe2.PlayableSeed).
        _ = ServerLevelsPoe2.Shared.PlayableSeed(Poe2AreaId(r.Area), r.Seed);
        Poe2Areas.CameFrom[r.Ticket] = new(from, byWaypoint, ByPortal: portal is not null, At: portal?.ArriveAt, Landing: landing);
        string host = Environment.GetEnvironmentVariable("Game_GATEWAY_HOST") ?? "127.0.0.1";
        ushort port = ushort.TryParse(Environment.GetEnvironmentVariable("Game_GATEWAY_PORT"), out var gp) ? gp : (ushort)6112;
        _ = Poe2OldConnections.End(r.Ticket, send);
        await send(InstanceProtocolPoe2.ConnectInstance(host, port, r.Ticket, r.Area, keyring.Key(r.Ticket)),
            $"0x29 connect to instance {r.Instance} of area 0x{r.Area:x4} (seed {r.Seed}) at {host}:{port}, ticket 0x{r.Ticket:x8}");
        return true;
    }

    /// <summary>The transfer once the instance asked for has expired. An open map (<paramref name="mapSeed"/>), also through its town
    /// portal: the same level again, as a new instance; else (a town portal of any other area) a new one of the area.</summary>
    internal static ControlRequest Poe2AfterExpiry(uint ticket, ushort area, uint mapSeed) =>
        new() { Op = "transfer", Ticket = ticket, Area = area, New = mapSeed != 0, Seed = mapSeed };

    // Ends a server frame every 33 ms until the connection closes (the length went with the player, 0x2f5), after the
    // session's work for that frame.
    static async Task RunPoe2Frames(Func<byte[], string?, Task> send, Func<IReadOnlyList<byte[]>> tick, CancellationToken stop)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(InstanceSessionPoe2.FrameMs));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                // A session bug in one frame must not stop the frames: the client would freeze with no close and
                // nothing in the log. Log it and keep ticking; a dead socket still ends the loop below.
                try
                {
                    foreach (var message in tick()) await send(message, DescribePoe2(message));
                    await send(InstanceProtocolPoe2.FrameEnd(), null);
                }
                catch (Exception e) when (e is not (IOException or ObjectDisposedException or OperationCanceledException or SocketException))
                {
                    Console.WriteLine($"[gateway] frame tick: {e.GetType().Name}: {e.Message}");
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or SocketException) { }
    }

    static string DescribePoe2(byte[] message) => (message[0] << 8 | message[1]) switch
    {
        InstanceProtocolPoe2.LocalPlayerId => "0x24 local player",
        InstanceProtocolPoe2.CreateObjectId => $"0x2f7 object 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} ({message.Length} B)",
        InstanceInventoriesPoe2.AddInventoryId => $"0xdf × {InstanceInventoriesPoe2.CountAddInventories(message)} inventories",
        InstanceProtocolPoe2.EnterAreaId => "0x23 enter area",
        InstanceProtocolPoe2.ChangeAreaId => $"0x2f1 change area to 0x{message[3] << 8 | message[4]:x4}",
        InstanceProtocolPoe2.FrameLengthId => $"0x2f5 frame length {message[2]} ms, then 0x2f4 every frame",
        InstanceMovementPoe2.DirectionMoveEchoId => $"0x64 move echo {Convert.ToHexString(message, 13, message.Length - 13)}" +
            $" object 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x}",
        InstanceSkillsPoe2.ActionStartedId => $"0x1c8 action 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} " +
            Convert.ToHexString(message, 13, message.Length - 13),
        // The object and the cell it is put in: scripts/re/poe2/position_drift.py follows the player's teleports.
        InstanceMovementPoe2.TeleportId when message.Length >= 21 =>
            $"0x1dd teleport 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} " +
            $"{System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(message.AsSpan(13))},{System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(message.AsSpan(17))}",
        // The attacker and the hit's body (flags, kind, sequence, target): scripts/re/poe2/hit_timing_report.py.
        InstanceSkillsPoe2.ActionHitId => $"0x1cd hit 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} " +
            Convert.ToHexString(message, 13, message.Length - 13),
        InstanceProtocolPoe2.RemoveObjectId => $"0x2fa remove object 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x}",
        // The buff messages' bodies (instance, row, source, flags, fields, the implementation list): PORTING-POE2.md
        // "Contagion crash".
        InstanceBuffsPoe2.AddBuffId => $"0x1eb buff 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} " +
            Convert.ToHexString(message, 13, message.Length - 13),
        InstanceBuffsPoe2.RemoveBuffId => $"0x1ec buff off 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} " +
            Convert.ToHexString(message, 13, message.Length - 13),
        InstanceProgressionPoe2.ComponentUpdateId => $"0x2f9 component update ({message.Length} B) {Convert.ToHexString(message.AsSpan(13, Math.Min(message.Length - 13, 120)))}",
        InstanceNpcsPoe2.TalkId => $"0xa3 npc 0x{message[2] << 24 | message[3] << 16 | message[4] << 8 | message[5]:x} mode 0x{message[13]:x2}",
        InstanceNpcsPoe2.ShopWindowId => $"0xaf buy window ({message.Length} B)",
        InstanceCheckpointsPoe2.ListId => $"0x352 checkpoint list (wire 0x382) {Convert.ToHexString(message, 3, message.Length - 3)}",
        InstanceWaypointsPoe2.WaypointsId =>$"0x5a waypoints {Convert.ToHexString(message, 7, InstanceWaypointsPoe2.BitsetLength)}",
        InstanceWaypointsPoe2.OpenUiId => $"0x98 open ui kind {message[3]}" + (message[3] == InstanceStashPoe2.OpenStashUi ? " (stash)"
            : message[3] == InstanceGuildPoe2.OpenGuildStashUi ? " (guild stash)"
            : message[3] == InstanceCheckpointsPoe2.OpenMapUi ? " (area map, checkpoint travel)" : ""),
        InstanceStashPoe2.TabListId => $"0x14e stash tab list kind {message[3]}, {message[4] << 8 | message[5]} tabs",
        InstancePassivesPoe2.CharacterPassivesId => $"0x3a passive tree level {message[9]} class {message[10]} ({message.Length} B)",
        InstanceShopPoe2.BalanceId => $"0x14a shop points {(uint)(message[3] << 24 | message[4] << 16 | message[5] << 8 | message[6])}",
        InstanceShopPoe2.PurchaseResultId => $"0x141 purchase result {message[3] << 8 | message[4]}",
        InstanceShopPoe2.OwnedId => $"0x227 owned list {message[^1]}: {(uint)(message[3] << 24 | message[4] << 16 | message[5] << 8 | message[6])} records",
        InstanceShopPoe2.HideoutsId => "0x228 hideouts (none)",
        InstanceShopPoe2.HideoutUnlocksId => "0x229 hideout unlocks (none)",
        InstanceShopPoe2.WornId => $"0x226 worn cosmetics: {message[3]} records",
        InstanceShopPoe2.ChatLineId => "0x18 chat line",
        InstanceGuildPoe2.PlayerInfoId => "0xc6 the player's own entry in the area's player list",
        InstanceGuildPoe2.JoinedId => $"0x168 guild ({message.Length} B)",
        InstanceGuildPoe2.LeftId => "0x169 left the guild",
        InstanceGuildPoe2.DetailsId => $"0x16c guild details ({message.Length} B)",
        var id => $"0x{id:x}",
    };
}
