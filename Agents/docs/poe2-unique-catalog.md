# PoE2 unique catalog

Build into a separate empty output folder. The inputs are the staged item types,
monster varieties, gem catalog, client table cache and page cache for the same
build. Keep generated files local.

```sh
python -B scripts/re/poe2/unique_catalog.py --data data/poe2 --output artifacts/checked/uniques.json --pages path/to/cache --offline
python -B -m unittest discover -s scripts/re/poe2 -p test_unique_catalog.py
dotnet test tests/GameServer.Core.Tests -c Release --filter "FullyQualifiedName~Unique|FullyQualifiedName~Jewel"
```

Check the sibling audit CSV, including sources and unresolved slots. A mod
requires the complete client roll vector in table order. For a small list of
known omissions the exporter matches visible fields and retains a specific
fixed field on the wire. This does not apply to a missing selectable skill
or a missing random stat. A separate card table must independently account
for all displayed explicit effects of the primary variant. Grant-only rows
also require the local ModGrantedSkills link and expected visible skill level.
Such a row by itself does not make a skill usable.

The optional `fixedSockets` count populates empty sockets on creation and
on restoration of a unique with no saved socket list. A saved list still
owns its contents. [Tabula Rasa](https://www.poe2wiki.net/wiki/Tabula_Rasa)
takes six ordinary non-unique jewels. [Runeseeker’s Call](https://www.poe2wiki.net/wiki/Runeseeker%27s_Call)
accepts runes only. The body armour override uses the same effective host
class during crafting and while reading [Darkness Enthroned](https://www.poe2wiki.net/wiki/Darkness_Enthroned)
and The Bringer of Rain. Crafting data must still authorize use on uniques.

Keep unresolved sources and unimplemented variants out of world and chance
rolls. Manual entries for timeless jewels, Voices, the lightning belt variant
and The Bringer of Rain allow isolated serialization and mechanical checks.
Their presence in the catalog does not implement passive-tree rewrites, extra
tree sockets, the other belt variants or changes to legal equipment sets.
