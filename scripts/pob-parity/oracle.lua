-- Runs inside headless Path of Building (pob_parity.py): works every case of PARITY_CASES out and writes the wanted values
-- to PARITY_OUT as JSON. The case format is described in README.md.
local json = require("dkjson")
local cases = dofile(os.getenv("PARITY_CASES"))
local COMMON = dofile(os.getenv("PARITY_DIR") .. "/common.lua")

local TYPES = { "Physical", "Fire", "Cold", "Lightning", "Chaos" }
local problems = {}

-- PoB's search by name leaves out the skills that weapons grant too; those are named with their skill id.
local GRANTED = {}
for id, skill in pairs(data.skills) do
  if skill.fromItem and not skill.hidden and skill.baseTypeName and data.gemForSkill[skill] then GRANTED[skill.baseTypeName] = id end
end

local function paste(skill)
  local id = GRANTED[skill.gem]
  local lines = { string.format("%s%s %d/0  1", id and "skillId:" .. id .. " " or "", skill.gem, skill.level) }
  for _, s in ipairs(skill.supports or {}) do lines[#lines + 1] = s .. " 1/0  1" end
  build.skillsTab:PasteSocketGroup(table.concat(lines, "\n") .. "\n")
end

-- A stat line PoB does not (fully) understand would silently give a wrong expected value.
local function checkLine(case, line)
  local mods, extra = modLib.parseMod(line)
  if not mods or extra then problems[#problems + 1] = case.name .. ": PoB does not understand '" .. line .. "'" end
end

local function setInput(case, gear)
  local input = build.configTab.input
  for k in pairs(input) do input[k] = nil end
  input.enemyIsBoss = "None"
  for _, t in ipairs { "Chaos", "Fire", "Cold", "Lightning" } do input["enemy" .. t .. "Resist"] = 0 end
  for k, v in pairs(COMMON.config) do input[k] = v end
  for k, v in pairs(case.config or {}) do input[k] = v end
  local lines = {}
  for _, g in ipairs(gear) do checkLine(case, g[1]); lines[#lines + 1] = g[1] end
  input.customMods = table.concat(lines, "\n")
  build.configTab:BuildModList()
end

-- The passives by name (a notable, a keystone) or graph id; a guide's attribute nodes and jewel sockets are left out on
-- both sides (PoB gives an attribute node nothing without its choice, and the items are not compared).
local function allocate(case)
  local ids = {}
  for _, want in ipairs(case.passives or {}) do
    local found
    if type(want) == "number" then found = build.spec.nodes[want]
    else
      for _, node in pairs(build.spec.nodes) do
        if node.dn == want and node.type ~= "Mastery" and (not found or node.id < found.id) then found = node end
      end
    end
    if not found then problems[#problems + 1] = case.name .. ": no passive " .. tostring(want) .. " in PoB's tree"
    elseif found.type ~= "Socket" and found.type ~= "ClassStart" and found.type ~= "AscendClassStart"
      and not (found.isAttribute and type(want) == "number") then
      found.alloc = true
      build.spec.allocNodes[found.id] = found
      ids[#ids + 1] = found.id
    end
  end
  table.sort(ids)
  return ids
end

local function calculate(set)
  local group = build.skillsTab.socketGroupList[1]
  if group and set then
    local gem = group.gemList[1]
    local id = gem.gemData and gem.gemData.grantedEffect.id or gem.skillId
    gem.statSet, gem.statSetCalcs = { [id] = set }, { [id] = set }
  end
  build.buildFlag = true
  runCallback("OnFrame")
  return build.calcsTab.mainOutput, build.calcsTab.mainEnv
end

local function idOf(gem) return gem.gemData and gem.gemData.grantedEffect.id or gem.skillId end

-- One reading per quantity: from the skill's hit set, its damage over time set, or the player's own values.
local function hitOf(o)
  local sum = 0
  for _, t in ipairs(TYPES) do sum = sum + (o[t .. "HitAverage"] or 0) end
  return sum
end

local function read(case, sets)
  local r = {}
  local want = {}
  for _, q in ipairs(case.want) do want[q] = true end
  local hitSet, dotSet
  for _, s in ipairs(sets) do
    if not hitSet and hitOf(s.o) > 0 then hitSet = s end
    if not dotSet and (s.o.TotalDotInstance or 0) > 0 then dotSet = s end
  end
  local first = sets[1].o
  local enemy = sets[1].env.enemyDB
  local all = {
    hit = hitSet and hitOf(hitSet.o),
    critChance = hitSet and hitSet.o.CritChance,
    critMultiplier = hitSet and hitSet.o.CritMultiplier,
    dot = dotSet and dotSet.o.TotalDotInstance,
    seconds = dotSet and dotSet.o.Duration or first.Duration,
    mana = first.ManaCost, manaPerSecond = first.ManaPerSecondCost, time = first.Time, cooldown = first.Cooldown,
    radius = (dotSet and dotSet.o.AreaOfEffectRadius) or first.AreaOfEffectRadius,
    projectiles = first.ProjectileCount, chained = 1 + (first.ChainMax or 0),
    curseDelay = first.CurseDelay, curseLimit = first.EnemyCurseLimit,
    enemyDamage = enemy:Sum("INC", nil, "Damage") and (1 + enemy:Sum("INC", nil, "Damage") / 100) * enemy:More(nil, "Damage"),
    enemySpeed = 1 + (enemy:Sum("INC", nil, "TemporalChainsActionSpeed") + enemy:Sum("INC", nil, "ActionSpeed")) / 100,
    life = first.Life, maxMana = first.Mana, energyShield = first.EnergyShield, manaRegen = first.ManaRegenRecovery,
    lifeRegen = first.LifeRegenRecovery, esRecharge = first.EnergyShieldRecharge, esDelay = first.EnergyShieldRechargeDelay,
    -- Not SpiritReserved: PoB caps that at the maximum Spirit, and no case has any.
    spirit = first.Spirit - first.SpiritUnreserved,
  }
  r.hits = hitSet and true or nil
  -- Without energy shield there is nothing to recharge; PoB keeps showing the delay.
  if want.esDelay and first.EnergyShield == 0 then want.esDelay = nil end
  for q in pairs(want) do
    if all[q] == nil then problems[#problems + 1] = case.name .. ": PoB has no value for " .. q end
    r[q] = all[q]
  end
  return r
end

local function run(case)
  newBuild()
  build.characterLevel = COMMON.level
  build.characterLevelAutoMode = false
  for id, class in pairs(build.spec.tree.classes) do if class.name == COMMON.class then build.spec:SelectClass(id) end end
  local gear = {}
  for _, g in ipairs(COMMON.gear) do gear[#gear + 1] = g end
  for _, g in ipairs(case.gear or {}) do gear[#gear + 1] = g end
  local skills = { case.skill }
  for _, w in ipairs(case.with or {}) do skills[#skills + 1] = w end
  for _, s in ipairs(skills) do paste(s) end
  runCallback("OnFrame")
  setInput(case, gear)
  local nodes = allocate(case)
  local group = build.skillsTab.socketGroupList[1]
  local n = 1
  if group and group.gemList[1] and group.gemList[1].gemData then n = #group.gemList[1].gemData.grantedEffect.statSets end
  local sets = {}
  for i = 1, n do
    local o, env = calculate(i)
    local copy = {}
    for k, v in pairs(o) do copy[k] = v end
    sets[i] = { o = copy, env = env }
  end
  local want = read(case, sets)
  local hits = want.hits
  want.hits = nil
  local out = { name = case.name, group = case.group, base = case.base, fullMana = case.config and case.config.conditionFullMana, cast = want.curseDelay and sets[1].o.Time, hits = hits, nodes = nodes, skills = {}, gear = {}, want = want }
  for i, s in ipairs(skills) do
    local g = build.skillsTab.socketGroupList[i]
    local supports = {}
    if not g or not g.gemList[1] or not idOf(g.gemList[1]) then problems[#problems + 1] = case.name .. ": PoB does not know the gem " .. s.gem
    else
      for k = 2, #g.gemList do
        local id = idOf(g.gemList[k])
        if not id then problems[#problems + 1] = case.name .. ": PoB does not know the support " .. s.supports[k - 1] else supports[#supports + 1] = id end
      end
      out.skills[i] = { id = idOf(g.gemList[1]), level = s.level, supports = supports }
    end
  end
  for i, g in ipairs(gear) do out.gear[i] = { stat = g[2], value = g[3] } end
  return out
end

local out = { level = COMMON.level, class = COMMON.class, cases = {} }
local names = {}
-- Several processes share the cases: this one takes every PARITY_JOBS-th from PARITY_JOB on.
local job, jobs = tonumber(os.getenv("PARITY_JOB")), tonumber(os.getenv("PARITY_JOBS"))
for i, case in ipairs(cases) do
  if names[case.name] and job == 1 then problems[#problems + 1] = "two cases named " .. case.name end
  names[case.name] = true
  if (i - job) % jobs == 0 then
    local ok, result = pcall(run, case)
    if ok then
      result.order = i
      out.cases[#out.cases + 1] = result
    else problems[#problems + 1] = case.name .. ": " .. tostring(result) end
  end
end
out.problems = problems
local f = assert(io.open(os.getenv("PARITY_OUT"), "w"))
f:write(json.encode(out))
f:close()
