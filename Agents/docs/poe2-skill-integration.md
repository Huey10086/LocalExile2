# Supported skills integration check

This fork branch records a merge rehearsal on `ee070019`. Use the [standalone changes](https://github.com/Huey10086/LocalExile2/tree/feat/poe2-supported-skills) for review against upstream main. This combined tree contains other contributors' pending work, including draft changes. It is a reference for conflict resolution and testing, not a release. Do not replace an installation or open an irreplaceable save with it.

## Merge decisions

- Combine equipped level, active support level and Minion Mastery once. Apply gear cast speed and temporary effects to the resulting combat row. The saved item retains its original level.
- Keep one combo requirement, one counter per finisher and one payment gate. Report the counter to the panel. Clear spent or expired counts and keep failed payments from consuming a use.
- Keep the raw hand for combat and separate display values for the skill panel. Apply penetration to hits. Retain Contagion spread, fractional damage, exposure, Wither, wound overlap and final-tick ignite triggers.
- Cache the item candidates selected by the new drop rules. Retain the quest reward, resistance and equipment inputs to the character sheet.
- Preserve socket quality and corruption independently from extended levels. Moving an entire gem transfers its embedded socket state. A skill slot and a free support use different item flags. Old writers can still truncate levels over 15 if they re-save the fallback entry.
- Preserve the sprint and held-input changes. No claim about live frame pacing or rubber-banding.
- Keep the per-skill finisher counters when combining #236 with #245. Exclude damage over time from repeat kills. Keep the Tear and Bifurcate cases and one copy of the Essence Harvest death/dismissal test.
- Retain the action and movement records from #235, minion reservation changes from #231 and the class and respec checks from #246.

## Act 5 routes

This revision also includes the [Cradle and Terraces changes](https://github.com/Huey10086/LocalExile2/commit/bf841c6c9760860740a0d7d9386704016420ce3f). The arena uses in-area travel. Noble Terraces uses the campaign seed selection at ticket creation. See the [terrain checks and limits](re/011-level-generation.md#act-5-arena-and-terraces).

## Offline checks

Follow [GettingStarted](../GettingStarted.md). Rebuild local gem data following [the skill notes](poe2-supported-skills.md). Run the unfiltered Release suites for both profiles. In the combined checkout each profile passed 4,389 tests with 23 skipped and zero failures. The Python suites passed 138 tests in total. Private Gateway checks and live client behaviour remain unverified.

## Included upstream pull request heads

| Pull request | Revision |
|---|---|
| [#201](https://github.com/Ehco/LocalExile2/pull/201) | [1eb138fb8](https://github.com/Ehco/LocalExile2/commit/1eb138fb8a04e79a56222bd08331fcac05874668) |
| [#203](https://github.com/Ehco/LocalExile2/pull/203) | [ec48b86e6](https://github.com/Ehco/LocalExile2/commit/ec48b86e6bcbfbabfba7e8151960759fcf54b344) |
| [#205](https://github.com/Ehco/LocalExile2/pull/205) | [54b6ba076](https://github.com/Ehco/LocalExile2/commit/54b6ba076a1d0b620d016432be8363ec232e9786) |
| [#207](https://github.com/Ehco/LocalExile2/pull/207) | [8204cdb97](https://github.com/Ehco/LocalExile2/commit/8204cdb9763458449d37e5765e6ee27d54e6efcd) |
| [#211](https://github.com/Ehco/LocalExile2/pull/211) | [b7621c3ba](https://github.com/Ehco/LocalExile2/commit/b7621c3bae9e1019ba78b809b5b61233b4bb1835) |
| [#212](https://github.com/Ehco/LocalExile2/pull/212) | [0c747647b](https://github.com/Ehco/LocalExile2/commit/0c747647bb83963145866ea226d937806fb23bb4) |
| [#225](https://github.com/Ehco/LocalExile2/pull/225) | [d9af9461a](https://github.com/Ehco/LocalExile2/commit/d9af9461ae46f05b4b4373e5df2295c23b8fe392) |
| [#231](https://github.com/Ehco/LocalExile2/pull/231) | [97331173e](https://github.com/Ehco/LocalExile2/commit/97331173e3ade2504c649ec3b85d5fec83ba9f9e) |
| [#232](https://github.com/Ehco/LocalExile2/pull/232) | [25a6aafe9](https://github.com/Ehco/LocalExile2/commit/25a6aafe9b1a87572cc17ea5ccccee0b2f83235f) |
| [#233](https://github.com/Ehco/LocalExile2/pull/233) | [857545c0f](https://github.com/Ehco/LocalExile2/commit/857545c0fe9246bdf87980a6a1a03f94163ec548) |
| [#234](https://github.com/Ehco/LocalExile2/pull/234) | [6a18df7ab](https://github.com/Ehco/LocalExile2/commit/6a18df7ab4a48d94100421650ddf41cebc79461a) |
| [#235](https://github.com/Ehco/LocalExile2/pull/235) | [04b30cc3b](https://github.com/Ehco/LocalExile2/commit/04b30cc3be46a734c0b4532aa60f9bf6059f24c3) |
| [#236](https://github.com/Ehco/LocalExile2/pull/236) | [8f6f78ff1](https://github.com/Ehco/LocalExile2/commit/8f6f78ff18b48e1f73197c078d7c456b0c8d2790) |
| [#237](https://github.com/Ehco/LocalExile2/pull/237) | [1040e544e](https://github.com/Ehco/LocalExile2/commit/1040e544e678be9094666d643024581b69df7b3b) |
| [#238](https://github.com/Ehco/LocalExile2/pull/238) | [d46e42543](https://github.com/Ehco/LocalExile2/commit/d46e425430b5024eb2da22324e721ce461ac2a98) |
| [#239](https://github.com/Ehco/LocalExile2/pull/239) | [a4c4a4087](https://github.com/Ehco/LocalExile2/commit/a4c4a4087b72637c70c671be23c31aab5de17626) |
| [#240](https://github.com/Ehco/LocalExile2/pull/240) | [eb875783d](https://github.com/Ehco/LocalExile2/commit/eb875783dcaac9c11599a2701da04a8cf50952c3) |
| [#241](https://github.com/Ehco/LocalExile2/pull/241) | [5d9314b4e](https://github.com/Ehco/LocalExile2/commit/5d9314b4e6b40a87f4a121bbfa3ee4058a957e81) |
| [#242](https://github.com/Ehco/LocalExile2/pull/242) | [30b0ef9bb](https://github.com/Ehco/LocalExile2/commit/30b0ef9bb0811e84df189abbd79d351cdd802b1a) |
| [#243](https://github.com/Ehco/LocalExile2/pull/243) | [cdca6729a](https://github.com/Ehco/LocalExile2/commit/cdca6729af72291eb88b781e5af7b6c6f3a4fb37) |
| [#244](https://github.com/Ehco/LocalExile2/pull/244) | [610f06507](https://github.com/Ehco/LocalExile2/commit/610f0650770b1d6e2dff89f0a3999b3495fcba91) |
| [#245](https://github.com/Ehco/LocalExile2/pull/245) | [45ff20190](https://github.com/Ehco/LocalExile2/commit/45ff20190bd27a753a3867873530bfb23b942973) |
| [#246](https://github.com/Ehco/LocalExile2/pull/246) | [e79f3b51b](https://github.com/Ehco/LocalExile2/commit/e79f3b51b4facfbe911a2ac0e8ff289bb4192f99) |
