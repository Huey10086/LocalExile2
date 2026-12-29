namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The client messages wave 87 decoded from the live logs (PORTING-POE2.md, wave 87; <see cref="Poe2ClientMessages"/>):
/// the re-aim of a held action onto an object (0x1aa) or a world cell (0x1a9), the client's error reports (0x31e), Exit
/// to Character Selection (0x173), the "sprint continues with move input" option (0x2e8), the stash tabs' order (0xec,
/// InstanceSessionPoe2.StashSettings.cs); the rest of them are framed and dropped on purpose.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether Exit to Character Selection closes the connection (C→S 0x173, as PoE1's 0x153 is answered);
    /// <c>Game_POE2_EXIT_TO_SELECT=0</c> leaves the client waiting as before.</summary>
    public static bool ExitToSelectOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EXIT_TO_SELECT") != "0";

    /// <summary>Set when the client asked to go back to the character selection (C→S 0x173): the Gateway sends
    /// <see cref="InstanceProtocolPoe2.Disconnect"/> and closes the instance connection, and the client, still logged in, asks Auth for its character list again.</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>Set for a character of a Hardcore league (Game_POE2_HARDCORE_DEATHS=1): called once, at its death. It is moved to the parent
    /// league then (ClientStrings: "A character killed in the Hardcore league is moved to the Standard league"), so it does not come
    /// back to life in this instance ("Cannot revive in Hardcore"): the death screen's button leads to the character selection, as
    /// Exit does. That the real server answers the button this way is inferred.</summary>
    public Action? OnHardcoreDeath { get; set; }
    private bool _hardcoreDead;

    /// <summary>Set by the Gateway (Poe2LiveSessions.IsOnline) to check whether an invited character is
    /// currently online in the world (PARTY-02).</summary>
    public Func<string, bool>? IsCharacterOnline { get; set; }

    /// <summary>Called with each error the client reports (C→S 0x31e, "Buffer Underflow" when a server message ran short).
    /// The Gateway logs them; a report says some S→C message the client just read does not match its reader.</summary>
    public Action<string>? ClientErrorLog { get; set; }

    private readonly List<string> _clientErrors = [];

    /// <summary>The errors the client reported in this session, oldest first.</summary>
    public IReadOnlyList<string> ClientErrors { get { lock (_lock) return [.. _clientErrors]; } }

    private bool _sprintContinuesWithMove;

    /// <summary>The client's "sprint continues with move input" option (C→S 0x2e8): on, letting the dodge roll's key
    /// go does not end a sprint while the player keeps walking.</summary>
    public bool SprintContinuesWithMove { get { lock (_lock) return _sprintContinuesWithMove; } }

    private readonly Dictionary<ushort, ushort> _stashTabPositions = [];

    /// <summary>The personal stash tabs' positions the client set (C→S 0xec: tab index → position), in this session.
    /// The client applies them to its own records before sending, so nothing is answered. What the account keeps is in
    /// <see cref="StashTabSettings"/>.</summary>
    public IReadOnlyDictionary<ushort, ushort> StashTabPositions { get { lock (_lock) return new Dictionary<ushort, ushort>(_stashTabPositions); } }

    // The wave 87 messages: the answer (often none), or null for a message that is not one of them.
    private IReadOnlyList<byte[]>? HandleClientMessage(ReadOnlySpan<byte> message, double now)
    {
        if (message.Length < 2) return null;
        if (Poe2ClientMessages.ReadClientError(message) is { } error)
        {
            _clientErrors.Add(error);
            ClientErrorLog?.Invoke(error);
            return [];
        }
        if (Poe2ClientMessages.IsExitToCharacterSelect(message))
        {
            if (ExitToSelectOn) ExitRequested = true;
            return [];
        }
        if (PlayerInputPoe2.ReadDevice(message) is { } device) return ChangeDevice(device);
        if (Poe2ClientMessages.ReadSprintWithMoveSetting(message) is bool sprintWithMove)
        {
            _sprintContinuesWithMove = sprintWithMove;
            return [];
        }
        if (HandleStashSettings(message, now) is { } stashSettings) return stashSettings;
        // The held item dropped (0x2b) or destroyed (/destroy, 0x17): InstanceSessionPoe2.Drop.cs.
        if (HandleDrop(message, now) is { } dropped) return dropped;
        // PartyInvite (0x00b6, wire 0x00c3 on 1.0.1): refuse unknown, offline or own character names without creating a party (PARTY-02).
        if (Poe2ClientMessages.ReadPartyInvite(message) is { } invitee)
        {
            string name = invitee.Trim();
            if (string.IsNullOrEmpty(name)) return [InstanceShopPoe2.ChatLine("Party: no character name given.")];
            if (string.Equals(name, _player.Name, StringComparison.OrdinalIgnoreCase))
                return [InstanceShopPoe2.ChatLine("Party: you cannot invite yourself.")];
            if (IsCharacterOnline?.Invoke(name) != true)
                return [InstanceShopPoe2.ChatLine($"Party: {name} is not online.")];
            return [];
        }
        // The Merchant panel's request (TRADE-08); its Earnings withdrawal (0x2e4) moves nothing: no balance is kept there.
        if (InWorld && InstanceAsyncTradePoe2.IsHistoryRequest(message)) return [SalesHistory()];
        // The others this wave frames (chat channel joins, the input mode, target lock, the tutorial panel, settings, the
        // shop's packages and its event log, friend answers, the other chat commands, the leave report) need nothing from
        // a single-player server.
        return Poe2ClientMessages.CanFrame((ushort)(message[0] << 8 | message[1])) ? [] : null;
    }

    // The dodge roll's key let go while sprinting: with the option on and the player walking, the sprint goes on.
    private bool SprintKeepsOnRelease => _sprintContinuesWithMove && _sprinting && Walk.Walking;
}
