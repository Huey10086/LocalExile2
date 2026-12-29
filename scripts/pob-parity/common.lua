-- What every case has on both sides: a level 95 Witch with the attributes for any gem and enough life, mana and energy
-- shield to measure their recovery. A gear line is { PoB's text, Stats Id on the server, value }.
return {
  class = "Witch", level = 95,
  -- The server's player of the comparison stands with full life and energy shield (which Eldritch Empowerment spends), and so
  -- does the enemy: its first hit counts.
  config = { conditionFullLife = true, conditionEnemyFullLife = true, conditionHaveEnergyShield = true, eldritchEmpowermentSacrifice = true },
  gear = {
    { "+300 to Intelligence", "additional_intelligence", 300 },
    { "+1000 to maximum Energy Shield", "base_maximum_energy_shield", 1000 },
  },
}
