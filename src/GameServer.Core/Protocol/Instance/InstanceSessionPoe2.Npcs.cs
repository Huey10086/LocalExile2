using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The area's NPCs and other server objects (PORTING-POE2.md, wave 27): a click on an NPC walks the player
/// into range (InstanceSessionPoe2.WalkUps.cs), then opens its dialogue (S→C 0xa3); its options set quest flags and play
/// their talks (C→S 0xa1, 0xa4); a click on the waypoint walks there, activates it (S→C 0x5a), then opens the World
/// panel (S→C 0x98 kind 0).</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Cells from an NPC or another object that are always within its interaction's range.</summary>
    public const int TalkReach = 6;

    internal sealed record PendingTalk(uint Npc, GroundWay Way);

    internal PendingTalk? _talk;

    // The NPC whose dialogue window is open (0 = none), whether one of its talks plays in it, and the flag that talk sets
    // once heard (Continue).
    private uint _talkingTo;
    private bool _inNpcTalk;

    // The open dialogue is a posting's or a glyph's text, started without the option list (DirectTalk): its end ends it.
    private bool _directTalk;
    private IReadOnlyList<string>? _finishFlag;

    // A voiced option whose script ends the chat (NpcTalk.TalksBeforeFinishing): its finish runs at the end of its talk.
    private (NpcTalk Talk, int Npc)? _finishAfterTalk;

    // A quest option's start flags, set only when its talk is accepted (0xa4 at the talk's end): set at the choice, the
    // quest was received at once and the client skipped its accept prompt (live 2026-11-29, Renly's Devourer quest).
    private IReadOnlyList<string> _acceptFlags = [];

    /// <summary>The NPC whose dialogue window is open (its entity id), 0 for none.</summary>
    public uint TalkingTo { get { lock (_lock) return _talkingTo; } }

    private int? ServerObjectIndex(uint objectId)
    {
        long i = (long)objectId - ServerObjectId(0);
        return i >= 0 && i < _objects.Length ? (int)i : null;
    }

    private bool IsNpc(uint objectId) => ServerObjectIndex(objectId) is int i && _objects[i].IsNpc;

    // The objects a click walks to and uses: NPCs (not one the client keeps a player from clicking, Poe2NpcTargets), the
    // waypoint, the checkpoints, the stash (wave 47), the healing well and the crafting benches.
    private bool IsUsable(uint objectId) => ServerObjectIndex(objectId) is int i && _objects[i].Present(_questFlags) && !Poe2WoundedMan.IsDead(_objects[i]) &&
        (_objects[i].IsNpc && Poe2NpcTargets.Clickable(_objects[i]) != false
            || _objects[i].IsWaypoint || _objects[i].IsCheckpoint || _objects[i].IsStash || _objects[i].IsHealingWell
            || _objects[i].IsGuildStash && GuildStashUsable || IsBench(i) && BenchUnlocked(i)
            || IsTrialDevice(i) || RitualAltarReady(i) || Poe2QuestObjects.IsUseObject(_objects[i].TypePath) || Poe2EssencePrisons.IsPrison(_objects[i].TypePath) || _objects[i].Shrine is { Used: false } || CanDetonate(i));

    // The object's interaction_distance_override: the data's (15 where it says none), and for the Water Goddess on her altar at least the known one.
    private static int InteractionDistanceOf(ServerObjectPoe2 o) =>
        Math.Max(o.InteractionDistance, Poe2LaterQuests.Reach(o.TypePath) ?? 0);

    private IReadOnlyList<byte[]> BeginTalk(uint id, UseSkillPoe2 use, double now)
    {
        CancelAttack(now);
        EndObjectWalks(now);
        var npc = _objects[ServerObjectIndex(id)!.Value];
        var from = Walk.Cell(now);
        // The wounded man's InteractionAction asks for its exact position, in front of him.
        _talk = new(id, Poe2WoundedMan.Is(npc) && Poe2WoundedMan.InteractionCell(npc) is var exact
            ? WayInto(from, exact, cell => cell == exact, now)
            : WayInto(from, (npc.GridX, npc.GridY), cell => InInteractionRange(cell, (npc.GridX, npc.GridY), npc.InteractionSize, InteractionDistanceOf(npc)), now));
        return [StartPlayerAction(from.X, from.Y, npc.GridX, npc.GridY, use.SkillId, use.Flags, id)];
    }

    // A move drops the talk, the walk estimate where the approach has brought the player by now.
    private void CancelTalk(double now)
    {
        if (_talk is not { } t || now >= t.Way.Arrive) return;
        PlaceOn(t.Way, now);
        _talk = null;
    }

    private IEnumerable<byte[]> TalkTick(double now)
    {
        if (_talk is not { } t) yield break;
        PlaceOn(t.Way, now);
        if (now < t.Way.Arrive) yield break;
        (_talk, _shipPanelAt) = (null, null);
        var used = _objects[ServerObjectIndex(t.Npc)!.Value];
        if (ServerObjectIndex(t.Npc) is int device && IsTrialDevice(device))
        {
            foreach (var m in UseTrialDevice(device, now)) yield return m;
            yield break;
        }
        if (!Poe2WoundedMan.Is(used) && !Reached(t.Way, (used.GridX, used.GridY), used.InteractionSize, InteractionDistanceOf(used))) yield break;
        if (_objects[ServerObjectIndex(t.Npc)!.Value].IsWaypoint)
        {
            // As PoE1's server: the click activates the waypoint (the client plays it) before the panel opens.
            foreach (var m in ActivateWaypoint()) yield return m;
            yield return InstanceWaypointsPoe2.OpenUi(InstanceWaypointsPoe2.WorldPanelUi, t.Npc);
            yield break;
        }
        if (_objects[ServerObjectIndex(t.Npc)!.Value].IsCheckpoint)
        {
            // A click walks up, activates it and opens the area map for travel (InstanceSessionPoe2.Checkpoints.cs).
            int k = Array.IndexOf(_checkpoints, ServerObjectIndex(t.Npc)!.Value);
            if (k >= 0) foreach (var m in UseCheckpoint(k)) yield return m;
            yield break;
        }
        if (_objects[ServerObjectIndex(t.Npc)!.Value].IsHealingWell)
        {
            foreach (var m in UseHealingWell()) yield return m;   // InstanceSessionPoe2.Wells.cs
            yield break;
        }
        if (_objects[ServerObjectIndex(t.Npc)!.Value].IsStash)
        {
            yield return OpenStash(t.Npc);
            yield break;
        }
        if (_objects[ServerObjectIndex(t.Npc)!.Value].IsGuildStash)
        {
            foreach (var m in OpenGuildStash(t.Npc)) yield return m;   // wave 60
            yield break;
        }
        if (IsBench(ServerObjectIndex(t.Npc)!.Value))
        {
            if (OpenBench(t.Npc) is not { } bench) yield break;
            yield return bench;   // wave 106
            // No client file says what "use" is: its window opening is our choice.
            if (_benchUi == InstanceBenchesPoe2.WellOfSoulsUi) foreach (var m in SetQuestFlags([Poe2Benches.WellUsed])) yield return m;
            yield break;
        }
        if (Poe2RitualAltars.Is(used.TypePath))
        {
            foreach (var m in UseRitualAltar(ServerObjectIndex(t.Npc)!.Value, now)) yield return m;
            yield break;
        }
        if (used.Shrine is not null)
        {
            foreach (var m in UseShrine(ServerObjectIndex(t.Npc)!.Value, now)) yield return m;
            yield break;
        }
        if (PrisonOf(_objects[ServerObjectIndex(t.Npc)!.Value]) is { } prison)
        {
            foreach (var m in CrackPrison(ServerObjectIndex(t.Npc)!.Value, prison, now)) yield return m;
            yield break;
        }
        if (Poe2QuestObjects.IsUseObject(_objects[ServerObjectIndex(t.Npc)!.Value].TypePath) || CanDetonate(ServerObjectIndex(t.Npc)!.Value))
        {
            foreach (var m in UseQuestObject(ServerObjectIndex(t.Npc)!.Value, now)) yield return m;   // wave 102
            yield break;
        }
        if (LaterActsTravel && string.Equals(used.TypePath, Poe2Travel.MapTable, StringComparison.OrdinalIgnoreCase))
        {
            // Its first NPCTalk row is the introduction: no text, its own flag to start and to finish.
            if (!_questFlags.Contains(Poe2Travel.MapTableSeen))
                foreach (var m in SetQuestFlags([Poe2Travel.MapTableSeen])) yield return m;
            yield return InstanceWaypointsPoe2.OpenUi(InstanceWaypointsPoe2.WorldPanelUi, t.Npc, InstanceWaypointsPoe2.CaravanMode);
            yield break;
        }
        // 2026-12-05 (Poe2QuestMarkers.OnInteract, Game_POE2_QUEST_MARKERS): the step a click on the NPC itself is
        // (Leitis freed), set before her options show.
        if (Poe2QuestMarkers.Enabled
            && Poe2QuestMarkers.InteractFlags(_objects[ServerObjectIndex(t.Npc)!.Value].TypePath, _questFlags) is { Count: > 0 } freed)
            foreach (var m in SetQuestFlags(freed)) yield return m;
        // A lore object with nothing this character may read (the Hunting Grounds' signpost, whose one text needs NEVER_SET;
        // the Abandoned Rhoa once read): an empty dialogue would open.
        if (_objects[ServerObjectIndex(t.Npc)!.Value].Talks.Values is var texts && Poe2LoreObjects.IsLore(texts) && !texts.Any(x => x.Available(_questFlags, _area?.Id)))
            yield break;
        (_talkingTo, _inNpcTalk, _finishFlag, _finishAfterTalk, _directTalk) = (t.Npc, false, null, null, false);
        // The NPC's own "interaction start" client Function (S→C 0x2ba): Lachlann's bitterguy_interaction_start and
        // Shambrin's shambrin_interaction_start turn them to the player (talking 1, ControlZone 15) until the player
        // walks off (their ControlZone's on_exit). Poe2ClientFunctions.InteractionStart.
        if (Poe2ClientFunctions.InteractionStartOn && Poe2ClientFunctions.InteractionStart(_objects[ServerObjectIndex(t.Npc)!.Value].TypePath) is { } start)
            foreach (var m in CallClientFunction(t.Npc, start)) yield return m;
        if (_objects[ServerObjectIndex(t.Npc)!.Value].Talks.Values.FirstOrDefault(r => r.RunsAtOnce && r.Available(_questFlags, _area?.Id)) is { } own)
        {
            foreach (var m in ChooseTalk((byte)own.Index, now)) yield return m;
            yield break;
        }
        byte? first = DirectTalk(ServerObjectIndex(t.Npc)!.Value);
        if (UnseenReward(ServerObjectIndex(t.Npc)!.Value) is { } reward && RewardComesFirst(ServerObjectIndex(t.Npc)!.Value, reward, first))
        {
            // The dialogue first: only 0xa3 tells the client whose it is (+0x84cc), and the reward window reads the NPC there.
            yield return InstanceNpcsPoe2.Talk(t.Npc);
            foreach (var m in ChooseTalk((byte)reward.Index, now)) yield return m;
            yield break;
        }
        if (first is byte text)
        {
            _directTalk = _objects[ServerObjectIndex(t.Npc)!.Value].Talks[text].Category == "Glyph";
            foreach (var m in ChooseTalk(text, now)) yield return m;
            yield break;
        }
        yield return InstanceNpcsPoe2.Talk(t.Npc);
        foreach (var m in IslandReward(_objects[ServerObjectIndex(t.Npc)!.Value])) yield return m;
    }

    private bool CanChoose(NpcTalk talk)
    {
        if (!talk.Available(_questFlags, _area?.Id)) return false;
        // The held flag alone cannot hand in a hammer that is no longer in the bag.
        if (talk.Finish != "TreasureVaultHamerDelivered") return true;
        return _itemTypes.TryGetValue(Poe2LaterQuests.HandedOver[talk.Finish], out var hammer) &&
            _mainInventory.Items.Any(e => e.Item.TypeHash == hammer.Hash);
    }

    // The talk a click starts at once, without the option list first (the client's dialogue 0x1424ff590 takes an option's
    // index with none open): the first voiced one still to be heard, i.e. with a QuestFlags1 flag the player lacks
    // (NpcTalk.Unheard). The client's search for it is 0x142207490 (build 1.0.1), and its "has a quest" marker
    // (0x1418ed0f0) is the same rule, so an NPC's Introduction left in the list kept the marker after its quest was
    // taken (live 2026-12-25, Una). After it the options are listed; a glyph's end ends the dialogue. One whose script
    // ends the chat (Finn leaves after his) comes after the others. Null for none, and for a glyph with several texts.
    private byte? DirectTalk(int i)
    {
        var unheard = _objects[i].Talks.Values.Where(t => t.Voiced && CanChoose(t) && t.Unheard(_questFlags))
            .OrderBy(t => t.FinishesChat).ThenBy(t => t.Index).ToList();
        return unheard.Count == 0 || unheard.Count > 1 && unheard[0].Category == "Glyph" ? null : (byte)unheard[0].Index;
    }

    // The quest reward the NPC offers by itself: the first QuestReward option the player may take whose QuestFlags1 flag
    // ("...RewardSeen") is not set, so each is offered once; closed without a pick, it stays in the list. The client's
    // search 0x142207490 (build 1.0.1) skips only the category AtlasTalk, so a reward row is found as a talk is. PoE1's
    // official server does it: its Tarkleigh says his introduction and Continue brings the reward window, without an option
    // sent (LocalExile, Agents/docs/protocol/17-npcs.md, capture 20261105-222849). Null for none.
    private NpcTalk? UnseenReward(int i)
    {
        NpcTalk? first = null;
        foreach (var t in _objects[i].Talks.Values)
        {
            if (t.Category != "QuestReward" || first is not null && first.Index < t.Index || !t.Available(_questFlags, _area?.Id)) continue;
            if (_quests.Offer(t.Offer) is not { Rewards.Count: > 0 } offer || offer.Taken is { } taken && _questFlags.Contains(taken)) continue;
            // Without the reward window the first item of the offer is given: only for the option the player picks himself.
            if (!RewardWindow && !offer.Direct) continue;
            foreach (string flag in t.Start ?? [])
                if (flag != NpcTalk.NeverSet && !_questFlags.Contains(flag)) first = t;
        }
        return first;
    }

    // Whether a click offers the reward before the talk it would start: the earlier row goes first, as in the client's
    // search, and a talk whose script ends the chat last (DirectTalk).
    private bool RewardComesFirst(int i, NpcTalk reward, byte? talk) =>
        talk is not byte index || reward.Index < index || _objects[i].Talks[index].FinishesChat;

    // C→S 0xa1: an option of the open dialogue, an NPCTalk row the client offered for the player's flags. As PoE1's
    // server answers 0x82: the option's start flags are set (0x2f9; the NPCs whose states they change are created again),
    // then BuyItems opens the buy window on the NPC's stock (0xdf, 0xde, 0xaf; InstanceSessionPoe2.Shops.cs), SellItems the
    // sell window (0xdf, 0xd9; InstanceSessionPoe2.Sale.cs), a FinishNPCChat script ends the dialogue (0xa3, object 0)
    // with the finish flag set too (a voiced one after its talk), and any other option plays its talk in the window (0xa3
    // with the index).
    /// <summary>Whether "Buy or Sell items" also opens the NPC sale (0xd9); off: it brought up the Disenchant panel.</summary>
    public bool SaleWithShop { get; set; }

    private IReadOnlyList<byte[]> ChooseTalk(byte option, double now)
    {
        if (_talkingTo == 0 || ServerObjectIndex(_talkingTo) is not int i) return [];
        var sent = new List<byte[]>();
        if (_objects[i].Talks.GetValueOrDefault(option) is not { } talk)
        {
            // An option the table does not know (no server-objects.json): play it anyway.
            (_inNpcTalk, _finishFlag) = (true, null);
            sent.Add(InstanceNpcsPoe2.Talk(_talkingTo, option));
            return sent;
        }
        if (!CanChoose(talk)) return [];
        _finishAfterTalk = null;
        _lastTalk = option;
        if (EndgameWay(talk) is { } way) return [.. EndDialogue(), .. SetQuestFlags(talk.FinishFlags), .. TakeExit(way, now) ?? []];
        // A QuestReward option gives its offer's quest item first (InstanceSessionPoe2.QuestItems.cs), then plays as any.
        // An offer opens the reward window instead (TakenInWindow).
        var rewardWindow = talk.Category == "QuestReward" ? OpenRewardWindow(talk) : null;
        // Until the item is in the backpack (the window is open, or no room for a direct one) the start flags that would close
        // the option wait: A6BeastQuest's is the book's held flag, a loot cache's the offer's "taken" flag.
        bool waits = rewardWindow is { Count: > 0 };
        if (talk.Category == "QuestReward" && rewardWindow is null) sent.AddRange(GiveQuestReward(talk, out waits));
        bool quest = talk.Category == "Quests" && (!talk.FinishesChat || talk.TalksBeforeFinishing);
        _acceptFlags = quest ? [.. talk.StartFlags] : [];
        _acceptDelayed = quest ? DelaysOf(talk) : [];
        if (!quest)
        {
            if (!TalkGoesOn || !waits || rewardWindow is null)   // the window's own are set when it ends (SeenFlags)
                sent.AddRange(SetQuestFlags(waits ? talk.StartFlags.Except(talk.Excludes ?? []) : talk.StartFlags));
            DelayFlags(DelaysOf(talk), now);
        }
        if (rewardWindow is not null)
        {
            (_inNpcTalk, _finishFlag) = (false, null);
            sent.AddRange(rewardWindow);
            // No window (taken already, or no item of it known): the options, for the client waits for an answer.
            if (rewardWindow.Count == 0) sent.Add(InstanceNpcsPoe2.Talk(_talkingTo));
            return sent;
        }
        if (talk.Category == "BuyItems")
        {
            // "Buy or Sell items": PoE2's one vendor window. The NPC sale (0xd9) with it showed the Disenchant panel over
            // it (live 2026-11-29, with and without the NPC's NPCs row), so it is left out unless SaleWithShop; how the
            // vendor window's own sell side is answered is still to capture.
            (_inNpcTalk, _finishFlag) = (false, null);
            sent.AddRange(OpenShop(i));
            if (SaleWithShop) sent.AddRange(OpenSale(i));
        }
        else if (talk.Category == "SellItems")
        {
            // "Disenchant Items" (NPCTalk's text for PoE2's SellItems; the client shows its Disenchant panel on 0xd9): the
            // sale paid in shards (ItemDisenchantValues, wave 71).
            (_inNpcTalk, _finishFlag) = (false, null);
            sent.AddRange(OpenSale(i, disenchant: true));
        }
        else if (talk.IdentifiesItems)
        {
            // "Identify Items" (the Hooded One; NPCTalkCategory IdentifyItems): its Script is triggerer.IdentifyItems()
            // and no FinishNPCChat, and the row has no NPCTextAudio, so there is no talk to play: the items are
            // identified and the window shows the options again, as PoE1's server answers the same row (0x84 0xff,
            // Agents/docs/protocol/17-npcs.md §3). The script's SendSoundEffect(IdentifyAll) is not sent (its PoE2
            // message is not known).
            (_inNpcTalk, _finishFlag) = (false, null);
            sent.AddRange(IdentifyItems());
            sent.Add(InstanceNpcsPoe2.Talk(_talkingTo));
            return sent;
        }
        else if (talk.TalksBeforeFinishing)
        {
            // A voiced option whose script ends the chat (Finn's "Ominous Altars", NPCTextAudio 7638): its talk plays
            // first; Continue at its end (0xa4) sets its flags and runs the script (FinishAfterTalk).
            (_inNpcTalk, _finishFlag, _finishAfterTalk) = (true, null, (talk, i));
            sent.Add(InstanceNpcsPoe2.Talk(_talkingTo, option));
            return sent;
        }
        else if (talk.FinishesChat || TravelsToHub(talk))
        {
            sent.AddRange(FinishChat(talk, i, now));
            return sent;
        }
        else if (talk.Category == "QuestReward" && !talk.Voiced)
        {
            // A quest item handed over (Una's book, the Runed Spikes): the row has no text to play (the client logs "NPCTalk
            // resulted in 0-step empty conversation" for one), so the options are listed again.
            (_inNpcTalk, _finishFlag) = (false, null);
            sent.AddRange(SetQuestFlags(talk.FinishFlags));
            sent.AddRange(RunTalkScript(talk, i));
            sent.AddRange(OpenScreen(talk, i));
            sent.Add(InstanceNpcsPoe2.Talk(_talkingTo));
            return sent;
        }
        else
        {
            (_inNpcTalk, _finishFlag) = (true, talk.FinishFlags);
            sent.Add(InstanceNpcsPoe2.Talk(_talkingTo, option));
        }
        sent.AddRange(RunTalkScript(talk, i));
        sent.AddRange(OpenScreen(talk, i));   // a window without the end of the chat: Elder Madox's Instilling
        return sent;
    }

    // triggerer.IdentifyItems(): every unidentified item of the main inventory that a Scroll of Wisdom would identify
    // (magic, rare or unique; Poe2Currency.Identify) becomes identified, each as a replacement (0xde); nothing is charged
    // (the script names no cost). The number identified is the script's items_ided.
    private List<byte[]> IdentifyItems()
    {
        var sent = new List<byte[]>();
        foreach (var entry in _mainInventory.Items.ToList())
            if (Poe2Currency.Identify(entry.Item) is { } identified && _mainInventory.Replace(entry.Id, identified) is { } change)
                sent.Add(change);
        if (sent.Count == 0) return sent;
        ItemsChanged();
        // ClientStrings rows 7073 and 7074, IdentifyItemsChatMessage(Single). The client does not make this line itself: its
        // code has neither their Ids nor their numbers (row + 1), as it has 7072's for the option without anything to
        // identify (0x1421fa3f4). A line without a sender, as PoE1's server sent it.
        sent.Add(InstanceShopPoe2.ChatLine(sent.Count == 1 ? "1 Item identified" : $"{sent.Count} Items identified"));
        return sent;
    }

    // C→S 0xa4: Goodbye, Esc or Continue at the end of a talk. As PoE1's server answers 0x85: after a talk, its finish
    // flag is set and the NPC offers the quest's reward (UnseenReward) or the window goes back to the option list;
    // otherwise the dialogue ends (object id 0).
    private IReadOnlyList<byte[]> CloseTalk(double now)
    {
        if (TalkGoesOn && _talkingTo != 0 && _rewardOffer is not null) return LeaveRewardWindow();
        if (_talkingTo == 0 || !_inNpcTalk) return [.. EndDialogue()];
        var sent = new List<byte[]>();
        _inNpcTalk = false;
        if (_acceptFlags.Count > 0) sent.AddRange(SetQuestFlags(_acceptFlags));
        DelayFlags(_acceptDelayed, now);
        (_acceptFlags, _acceptDelayed) = ([], []);
        if (_finishAfterTalk is var (after, npc))
        {
            _finishAfterTalk = null;
            sent.AddRange(FinishChat(after, npc, now));
            return sent;
        }
        if (_finishFlag is { } finish) sent.AddRange(SetQuestFlags(finish));
        _finishFlag = null;
        if (_directTalk) sent.AddRange(EndDialogue());
        else if (TalkGoesOn) sent.AddRange(NextTalk(now));
        // The finishing speech's flag (Renly's "Devourer Slain": MudBurrowerQuestCompleted) opens the reward: offered at
        // once. The client's reward window hides the dialogue itself (0x14115da10) and keeps its NPC.
        else if (ServerObjectIndex(_talkingTo) is int i && UnseenReward(i) is { } reward) sent.AddRange(ChooseTalk((byte)reward.Index, now));
        else sent.Add(InstanceNpcsPoe2.Talk(_talkingTo));
        return sent;
    }

    /// <summary>What follows in an open dialogue, as recorded on the official server (28 Dec, 1.0.1): after a talk or a picked reward the
    /// next reward or unheard talk starts by itself (Una's Introduction, then "Secrets in the Dark"; Renly's gem, then "The Devourer"),
    /// a picked reward does not end the dialogue (5 of 5), and one left lists the options (1 of 1). <c>Game_POE2_TALK_GOES_ON=0</c>
    /// lists the options after every talk and ends the dialogue with a pick.</summary>
    public static bool TalkGoesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TALK_GOES_ON") != "0";

    private byte? _lastTalk;   // not started by itself a second time

    // The next reward or unheard talk of the NPC in dialogue, in the order a click on it takes them, else its options.
    private IReadOnlyList<byte[]> NextTalk(double now)
    {
        _inNpcTalk = false;
        if (ServerObjectIndex(_talkingTo) is not int i) return [InstanceNpcsPoe2.Talk(_talkingTo)];
        byte? talk = DirectTalk(i);
        if (talk == _lastTalk) talk = null;
        if (UnseenReward(i) is { } reward && (byte)reward.Index != _lastTalk && RewardComesFirst(i, reward, talk)) return ChooseTalk((byte)reward.Index, now);
        return talk is byte next ? ChooseTalk(next, now) : [InstanceNpcsPoe2.Talk(_talkingTo)];
    }

    // An option's triggerer.FinishNPCChat(): the dialogue ends (0xa3, object 0), its finish flags are set and the rest of
    // its script runs (the NPC's own SetStateTo: Finn's depart 1; EnableWaypoint, AreaTransitionTo, ForceInteractWithNPC,
    // SendOpenScreen).
    private List<byte[]> FinishChat(NpcTalk talk, int npc, double now)
    {
        var sent = new List<byte[]>(EndDialogue());
        sent.AddRange(SetQuestFlags(talk.FinishFlags));
        sent.AddRange(RunTalkScript(talk, npc));     // wave 97: EnableWaypoint, AreaTransitionTo
        sent.AddRange(ForceInteract(talk));          // wave 97: ForceInteractWithNPC
        sent.AddRange(OpenScreen(talk, npc));             // wave 102: SendOpenScreen
        sent.AddRange(ActivateLift(talk, npc, now));
        if (LeavingTo is null && _playerLife > 0 && Poe2QuestTriggers.RulesetEvent(talk.Script) is { } row && RowBoatWays.TryGetValue(row, out var ashore))
            sent.AddRange(TakeInAreaTransition(ashore, now));
        TriggerInteraction(talk, now);
        return sent;
    }

    // Ends the dialogue (0xa3 with object id 0), with the buy window and an open sell window (its offer back in the
    // inventory, 0xda); the NPC talked to is then created again if its states changed meanwhile.
    private IEnumerable<byte[]> EndDialogue()
    {
        uint npc = _talkingTo;
        (_talkingTo, _inNpcTalk, _finishFlag, _acceptFlags, _finishAfterTalk, _directTalk) = (0, false, null, [], null, false);
        _acceptDelayed = [];
        CloseShop();
        CloseRewardWindow();
        foreach (var m in CloseSale()) yield return m;
        yield return InstanceNpcsPoe2.Talk(0);
        // The NPC's "met" flag once its dialogue is closed (wave 97): Renly's moves him to the forge, so it waits for
        // the window to be gone.
        foreach (var m in MetNpc(npc)) yield return m;
        foreach (var m in RefreshStaleObjects()) yield return m;
    }
}
