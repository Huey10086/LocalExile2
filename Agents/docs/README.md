# PoE2 technical notes

Everybody works on [client 1.0.1, Steam build 27643583](../ClientBuild.md). Use the [setup and verification guide](poe2-1.0.md) and the [feature roadmap](../Roadmap.md) to choose work. Historical observations from other PoE2 builds can help identify where to start. Verify them on the target build before relying on specific values.

- [Instance messages](poe2-client-messages.md) of build 26744644
- [Sailing to the Act 4 islands](poe2-island-travel.md)
- [Server mods](modding.md)
- [What a game update changed](poe2-update-check.md): the steps for update day
- [Map generation and seed checks](re/011-level-generation.md)
- [Monster effectiveness in maps](poe2-monster-effectiveness.md)
- [A rare monster's Hinder aura](poe2-hinder-aura.md)
- [NPCs and dialogue](poe2-npcs.md)
- [Skill gem requirements](poe2-gem-requirements.md)
- [Quest state and rewards](poe2-quests.md), [Act 1 and 2 steps](poe2-quests-act1-2.md), [Act 3, Act 4 and interlude steps](poe2-quests-act3-4.md) and [Act 4 and 5 quest chests](poe2-quest-landmarks.md)
- [What opens the endgame hub](poe2-endgame-unlock.md)
- [Act 1 bosses](poe2-act1-bosses.md), [tormented spirits](poe2-tormented-spirits.md) and [monster skills](poe2-monster-skill-delivery.md)
- [Late bosses: from record to place](poe2-late-bosses.md)
- Boss facts the client does not hold: [thresholds and chained moves](poe2-boss-fights-web.md) and the [ability lists](poe2-boss-abilities-web.md) they come from; [from how far they start](poe2-boss-start-distance.md)
- [Gem mechanics](poe2-gem-mechanics.md)
- [Passive tree](poe2-passive-tree.md)
- [Local Sekhemas and Chaos trials](poe2-trials-local.md) and [ascendancy progression checks](poe2-progression-checks.md)
- Generated and kept local, not in Git: which gem, passive node, keystone, currency, item stat and unique is proven by which test (`scripts/re/poe2/ledgers.py`)
- [Offence formulas](poe2-offence-calc.md) read from the client's stat calculators
- [The order of a hit's damage](poe2-damage-order.md): what adds, what multiplies, with a worked example
- [Items and crafting rules](poe2-items-crafting.md), each with its source
- [Hit timing on build 26744644](poe2-hit-latency.md)
- The server's numbers against Path of Building's: `python scripts/pob-parity/pob_parity.py report` ([how](../../scripts/pob-parity/README.md)). A difference is
  decided from the game data and the client; Path of Building's own go into `known.json` with the reason.
- Skill gems without a path of their own: `dotnet run --project scripts/dev/skill-routes` lists every skill of the local `data/poe2/gems.json` by the code its use reaches (`SkillDispatchPoe2`). Keep its output out of the repository.
- To check support stat mappings, run `dotnet run --project scripts/dev/skill-routes -- --supports` with matching local `gems.json` and `supports.json`. Supply the gems path after `--` for another extract. Each non-support row (including spirit and placeholder rows) is paired with one support at a time. Rows missing skill data or a support level are skipped. `--level N` requests the support level (default 1). `--json` includes each effective level and the sorted union of `SkillModifiers.Unapplied` per support. Each accepted pair counts at most once toward the gap total. An empty list does not verify combat behaviour. Keep all reports local.
- [PoE2 implementation history](../../PORTING-POE2.md) and [historical switch reference](../../HANDOFF-POE2.md)
- To compare the damage, durations, costs and pools of some skills with Path of Building's: [`scripts/pob-parity`](../../scripts/pob-parity/README.md). A second opinion, not a source of rules
- [Dodge roll distance](poe2-dodge-roll-distance.md)
