-- The cases of the PoB comparison; README.md describes the fields. guides.lua (written by pob_parity.py guides) is added.
local cases = dofile(os.getenv("PARITY_DIR") .. "/guides.lua")
local function add(group, name, case)
  case.group, case.name = group, name
  cases[#cases + 1] = case
end

local ED = { "hit", "dot", "seconds", "mana", "time" }
local ED_SHOTS = { "hit", "dot", "seconds", "mana", "time", "projectiles" }
local ED_CHAINS = { "hit", "dot", "seconds", "mana", "time", "chained" }
local CONTAGION = { "dot", "seconds", "mana", "time", "radius" }
-- A curse's cast time is not asked: the server answers every press at once and leaves the cast to the client's animation.
local CURSE = { "seconds", "mana", "radius", "curseDelay" }
local STATS = { "life", "maxMana", "energyShield", "manaRegen", "lifeRegen", "esRecharge", "esDelay", "curseLimit" }
local function ed(...) return { gem = "Essence Drain", level = 20, supports = { ... } } end
local function contagion(...) return { gem = "Contagion", level = 20, supports = { ... } } end
local function curse(gem, ...) return { gem = gem, level = 20, supports = { ... } } end

-- Hexblast sets off a curse on the enemy and does nothing without one, which PoB leaves out: these cases put one there
-- that changes no damage.
local CURSED = { { gem = "Temporal Chains", level = 17 } }

-- ---- each gem alone, by level (above 20 from an item's levels) ----
local ALONE = {
  { "Essence Drain", ED_SHOTS }, { "Contagion", CONTAGION }, { "Soulrend", { "hit", "dot", "seconds" } }, { "Soul Extraction", { "dot", "manaPerSecond" } },
  { "Hexblast", { "hit", "mana", "time" }, CURSED }, { "Chaos Bolt", { "hit", "time" } },
  { "Despair", CURSE }, { "Temporal Chains", { "seconds", "mana", "radius", "curseDelay", "enemySpeed" } },
  { "Enfeeble", { "seconds", "mana", "radius", "curseDelay", "enemyDamage" } },
}
for _, g in ipairs(ALONE) do
  for _, level in ipairs { 1, 10, 17, 18, 20 } do
    add("gem levels", g[1] .. " " .. level, { skill = { gem = g[1], level = level }, want = g[2], with = g[3] })
  end
end
for _, levels in ipairs { 1, 5 } do
  for _, gem in ipairs { "Essence Drain", "Contagion", "Hexblast" } do
    for _, g in ipairs(ALONE) do
      if g[1] == gem then
        add("gem levels", gem .. " 20 +" .. levels, { skill = { gem = gem, level = 20 }, want = g[2], with = g[3],
          gear = { { "+" .. levels .. " to Level of all Chaos Spell Skills", "chaos_spell_skill_gem_level_+", levels } } })
      end
    end
  end
  add("gem levels", "Despair 20 +" .. levels, { skill = curse("Despair"), want = CURSE, gear = { { "+" .. levels .. " to Level of all Skills", "all_skill_gem_level_+", levels } } })
end

-- ---- supports ----
local SUPPORTS = {
  "Considered Casting", "Controlled Destruction", "Decay", "Deliberation", "Swift Affliction I", "Swift Affliction II", "Acrimony", "Derange", "Zenith I", "Zenith II",
  "Chaos Mastery", "Prolonged Duration I", "Prolonged Duration II", "Rapid Casting I", "Rapid Casting II", "Efficiency I", "Efficiency II", "Magnified Area I",
  "Magnified Area II", "Concentrated Area", "Execute I", "Intense Agony", "Unleash", "Burgeon II", "Chaotic Freeze",
}
for _, s in ipairs(SUPPORTS) do
  add("supports", "Essence Drain 20 + " .. s, { skill = ed(s), base = "Essence Drain 20", want = ED })
  add("supports", "Contagion 20 + " .. s, { skill = contagion(s), base = "Contagion 20", want = CONTAGION })
end
for _, s in ipairs { "Multishot I", "Multishot II" } do add("supports", "Essence Drain 20 + " .. s, { skill = ed(s), base = "Essence Drain 20", want = ED_SHOTS }) end
for _, s in ipairs { "Chain I", "Chain II", "Chain III" } do add("supports", "Essence Drain 20 + " .. s, { skill = ed(s), base = "Essence Drain 20", want = ED_CHAINS }) end
for _, gem in ipairs { "Essence Drain", "Hexblast", "Chaos Bolt" } do
  add("critical hits", gem .. " 20, critical hits", { skill = { gem = gem, level = 20 }, want = { "critChance", "critMultiplier" }, with = gem == "Hexblast" and CURSED or nil })
end
for _, z in ipairs { "Zenith I", "Zenith II" } do
  add("supports", "Essence Drain 20 + " .. z .. " (full mana)", { skill = ed(z), base = "Essence Drain 20", want = ED, config = { conditionFullMana = true } })
end
for _, pair in ipairs {
  { "Swift Affliction II", "Considered Casting" }, { "Swift Affliction II", "Prolonged Duration II" }, { "Acrimony", "Derange" }, { "Considered Casting", "Rapid Casting II" },
  { "Chain III", "Swift Affliction II" }, { "Chain III", "Considered Casting", "Swift Affliction II" }, { "Swift Affliction II", "Considered Casting", "Derange", "Acrimony", "Chain III" },
} do
  add("support pairs", "Essence Drain 20 + " .. table.concat(pair, " + "), { skill = ed(unpack(pair)), base = "Essence Drain 20", want = ED_CHAINS })
end
for _, pair in ipairs {
  { "Magnified Area II", "Rapid Casting II" }, { "Acrimony", "Intense Agony" }, { "Swift Affliction II", "Prolonged Duration II" }, { "Magnified Area II", "Unleash", "Rapid Casting II" },
  { "Magnified Area II", "Acrimony", "Swift Affliction II", "Rapid Casting II" },
} do
  add("support pairs", "Contagion 20 + " .. table.concat(pair, " + "), { skill = contagion(unpack(pair)), base = "Contagion 20", want = CONTAGION })
end

-- ---- curses: on their own, and what they do to a damage skill ----
for _, s in ipairs { "Heightened Curse", "Ritualistic Curse", "Focused Curse", "Prolonged Duration II", "Magnified Area II", "Efficiency II", "Decaying Hex", "Cursed Ground", "Rapid Casting II" } do
  add("curse supports", "Despair 20 + " .. s, { skill = curse("Despair", s), base = "Despair 20", want = CURSE })
end
add("curse supports", "Despair 20 + Heightened Curse + Cursed Ground + Decaying Hex", { skill = curse("Despair", "Heightened Curse", "Cursed Ground", "Decaying Hex"), base = "Despair 20", want = CURSE })
add("curse supports", "Temporal Chains 20 + Heightened Curse", { skill = curse("Temporal Chains", "Heightened Curse"), base = "Temporal Chains 20", want = { "seconds", "enemySpeed" } })
add("curse supports", "Enfeeble 20 + Heightened Curse", { skill = curse("Enfeeble", "Heightened Curse"), base = "Enfeeble 20", want = { "seconds", "enemyDamage" } })
for _, level in ipairs { 10, 17, 18, 20 } do
  add("on a cursed enemy", "Essence Drain 20, Despair " .. level, { skill = ed(), with = { { gem = "Despair", level = level } }, base = "Essence Drain 20", want = { "hit", "dot", "seconds" } })
end
add("on a cursed enemy", "Essence Drain 20, Despair 20 + Heightened Curse", { skill = ed(), with = { curse("Despair", "Heightened Curse") }, base = "Essence Drain 20", want = { "hit", "dot" } })
add("on a cursed enemy", "Contagion 20, Despair 17", { skill = contagion(), with = { { gem = "Despair", level = 17 } }, base = "Contagion 20", want = { "dot", "seconds" } })
add("on a cursed enemy", "Essence Drain 20, Temporal Chains 17", { skill = ed(), with = { { gem = "Temporal Chains", level = 17 } }, base = "Essence Drain 20", want = { "dot", "seconds" } })
add("on a cursed enemy", "Hexblast 20, Despair 17", { skill = { gem = "Hexblast", level = 20 }, with = { { gem = "Despair", level = 17 } }, base = "Hexblast 20", want = { "hit" } })

-- ---- persistent skills: the Spirit they take ----
for _, g in ipairs { "Withering Presence", "Convalescence", "Blasphemy" } do
  add("persistent skills", g .. " 20", { skill = { gem = g, level = 20 }, want = { "spirit" } })
end
add("persistent skills", "Dark Effigy 20", { skill = { gem = "Dark Effigy", level = 20 }, want = { "mana" } })
add("persistent skills", "Sigil of Power 20", { skill = { gem = "Sigil of Power", level = 20 }, want = { "cooldown" } })

-- ---- passives: every notable, keystone and Lich node of the guides, one at a time ----
add("character", "character", { skill = ed(), want = STATS })
for _, line in ipairs {
  { "+50 to maximum Life", "base_maximum_life", 50 }, { "10% increased maximum Life", "maximum_life_+%", 10 }, { "+100 to maximum Mana", "base_maximum_mana", 100 },
  { "10% increased maximum Mana", "maximum_mana_+%", 10 }, { "30% increased maximum Energy Shield", "maximum_energy_shield_+%", 30 },
  { "50% increased Mana Regeneration Rate", "mana_regeneration_rate_+%", 50 }, { "Regenerate 600 Life per second", "base_life_regeneration_rate_per_minute", 36000 },
  { "40% increased Energy Shield Recharge Rate", "energy_shield_recharge_rate_+%", 40 }, { "25% faster start of Energy Shield Recharge", "energy_shield_delay_-%", 25 },
} do
  add("gear", line[1], { skill = ed(), base = "character", want = STATS, gear = { line } })
end
for _, line in ipairs {
  { "50% increased Spell Damage", "spell_damage_+%", 50 }, { "50% increased Chaos Damage", "chaos_damage_+%", 50 }, { "50% increased Damage over Time", "damage_over_time_+%", 50 },
  { "50% increased Damage", "damage_+%", 50 }, { "30% increased Cast Speed", "base_cast_speed_+%", 30 }, { "20% increased Skill Effect Duration", "skill_effect_duration_+%", 20 },
  { "25% increased Mana Cost Efficiency", "base_mana_cost_efficiency_+%", 25 }, { "50% increased Projectile Damage", "projectile_damage_+%", 50 },
} do
  add("gear", "Essence Drain 20, " .. line[1], { skill = ed(), base = "Essence Drain 20", want = ED, gear = { line } })
end
add("critical hits", "Essence Drain 20, 100% increased Critical Hit Chance for Spells", { skill = ed(), base = "Essence Drain 20, critical hits", want = { "critChance" },
  gear = { { "100% increased Critical Hit Chance for Spells", "spell_critical_strike_chance_+%", 100 } } })
for _, line in ipairs {
  { "50% increased Spell Damage", "spell_damage_+%", 50 }, { "30% increased Cast Speed", "base_cast_speed_+%", 30 }, { "20% increased Skill Effect Duration", "skill_effect_duration_+%", 20 },
  { "30% increased Area of Effect", "base_skill_area_of_effect_+%", 30 }, { "50% increased Area Damage", "area_damage_+%", 50 },
} do
  add("gear", "Contagion 20, " .. line[1], { skill = contagion(), base = "Contagion 20", want = CONTAGION, gear = { line } })
end
add("gear", "Essence Drain 20 + Swift Affliction II, spell damage and cast speed", { skill = ed("Swift Affliction II"), base = "Essence Drain 20", want = ED,
  gear = { { "50% increased Spell Damage", "spell_damage_+%", 50 }, { "30% increased Cast Speed", "base_cast_speed_+%", 30 } } })

local DAMAGE_PASSIVES = { "Dark Entries", "Efficient Casting", "Eldritch Empowerment", "Lingering Horror", "Mental Alacrity", "Potent Incantation", "Practiced Signs", "Witch's Raw Power",
  "Spiral into Insanity", "Spiral into Mania", "Turn the Clock Back", "Turn the Clock Forward", "Void", "Price of Power", "Crystalline Phylactery", "Hastening Barrier" }
-- Nodes that are another one for the Witch: Raw Power is her Raw Destruction, Rapid Recharge her Living Death.
local BY_ID = { ["Witch's Raw Power"] = 51184, ["Witch's Rapid Recharge"] = 17973 }
for _, p in ipairs(DAMAGE_PASSIVES) do
  add("passives", "Essence Drain 20, " .. p, { skill = ed(), base = "Essence Drain 20", want = ED, passives = { BY_ID[p] or p } })
  add("passives", "Contagion 20, " .. p, { skill = contagion(), base = "Contagion 20", want = CONTAGION, passives = { BY_ID[p] or p } })
end
-- Small nodes by graph id: Chaos Damage and Duration, Spell Damage and Cast Speed, Mana Cost Efficiency.
for _, node in ipairs { { 39987, "Chaos Damage and Duration" }, { 25829, "Spell Damage and Cast Speed" }, { 2732, "Mana Cost Efficiency" } } do
  add("passives", "Essence Drain 20, " .. node[2], { skill = ed(), base = "Essence Drain 20", want = ED, passives = { node[1] } })
end
for _, p in ipairs { "Fated End", "Lingering Whispers", "Master of Hexes", "Zone of Control", "Void", "Whispers of Doom", "Incessant Cacophony" } do
  add("curse passives", "Despair 17, " .. p, { skill = { gem = "Despair", level = 17 }, base = "Despair 17", want = CURSE, passives = { p } })
  add("curse passives", "Essence Drain 20, Despair 17, " .. p, { skill = ed(), with = { { gem = "Despair", level = 17 } }, base = "Essence Drain 20, Despair 17", want = { "hit", "dot" }, passives = { p } })
end
for _, p in ipairs {
  "Chaos Inoculation", "Eldritch Battery", "Mind Over Matter", "Whispers of Doom", "Incessant Cacophony", "Crystalline Phylactery", "Eldritch Empowerment", "Eternal Life", "Soulless Form",
  "Rupture the Soul", "Necromantic Conduit", "Blackened Heart", "Convalescence", "Dampening Shield", "Dependable Ward", "Efficient Killing", "Eldritch Will", "Enhanced Barrier",
  "Essence Infusion", "Heavy Buffer", "Insightfulness", "Mana Blessing", "Melding", "Mental Alacrity", "Open Mind", "Patient Barrier", "Pure Energy", "Witch's Rapid Recharge", "Spiral into Depression", "Spiral into Insanity", "Infused Flesh",
} do
  add("character", p, { skill = ed(), base = "character", want = STATS, passives = { BY_ID[p] or p } })
end

-- ---- several of them at once ----
local HOLD = { "dot", "manaPerSecond" }
local function hold(...) return { gem = "Soul Extraction", level = 20, supports = { ... } } end
for _, z in ipairs { "Zenith II", "Efficiency II" } do
  add("mixed", "Essence Drain 20 + " .. z .. ", Eldritch Battery (full mana)", { skill = ed(z), base = "Essence Drain 20", want = ED, passives = { "Eldritch Battery" }, config = { conditionFullMana = true } })
  add("mixed", "Soul Extraction 20 + " .. z .. ", Eldritch Battery (full mana)", { skill = hold(z), base = "Soul Extraction 20", want = HOLD, passives = { "Eldritch Battery" }, config = { conditionFullMana = true } })
end
add("mixed", "Soul Extraction 20 + Acrimony, 25% increased Mana Cost Efficiency", { skill = hold("Acrimony"), base = "Soul Extraction 20", want = HOLD,
  gear = { { "25% increased Mana Cost Efficiency", "base_mana_cost_efficiency_+%", 25 } } })
add("mixed", "Essence Drain 20 + Chain II + Zenith II, Chaos and Spell Damage", { skill = ed("Chain II", "Zenith II"), base = "Essence Drain 20", want = ED_CHAINS,
  gear = { { "50% increased Chaos Damage", "chaos_damage_+%", 50 }, { "50% increased Spell Damage", "spell_damage_+%", 50 } } })
add("critical hits", "Essence Drain 20 + Controlled Destruction, critical hits", { skill = ed("Controlled Destruction"), base = "Essence Drain 20, critical hits", want = { "critChance" } })
for _, support in ipairs { "Supercritical", "Pinpoint Critical" } do
  add("critical hits", "Essence Drain 20 + " .. support .. ", critical hits", { skill = ed(support), base = "Essence Drain 20, critical hits", want = { "critChance", "critMultiplier" } })
end
add("critical hits", "Essence Drain 20 + Supercritical, chance and damage bonus", { skill = ed("Supercritical"), base = "Essence Drain 20, critical hits", want = { "critChance", "critMultiplier" },
  gear = { { "100% increased Critical Hit Chance for Spells", "spell_critical_strike_chance_+%", 100 }, { "50% increased Critical Damage Bonus", "base_critical_strike_multiplier_+", 50 } } })
add("gear", "Contagion 20 + Magnified Area II, 30% increased Area of Effect", { skill = contagion("Magnified Area II"), base = "Contagion 20", want = CONTAGION,
  gear = { { "30% increased Area of Effect", "base_skill_area_of_effect_+%", 30 } } })
add("on a cursed enemy", "Contagion 20, Temporal Chains 20", { skill = contagion(), with = { { gem = "Temporal Chains", level = 20 } }, base = "Contagion 20", want = { "dot", "seconds" } })
add("on a cursed enemy", "Essence Drain 20, Temporal Chains 20 + Heightened Curse", { skill = ed(), with = { curse("Temporal Chains", "Heightened Curse") }, base = "Essence Drain 20", want = { "dot", "seconds" } })
return cases
