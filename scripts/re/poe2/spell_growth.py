"""What a stat set's spell damage grows by per level (Poe2BossesLate.SpellBase), for monster_skills.py and bosses_late.py."""


def growth(stat_set):
    """{"growth"}: a stat set's IncrementalEffectiveness where it is not the usual 0.1 (with a DamageIncrementalEffectiveness) or 0.055."""
    own, usual = stat_set["IncrementalEffectiveness"], 0.1 if stat_set["DamageIncrementalEffectiveness"] > 0 else 0.055
    return {"growth": round(own, 5)} if abs(own - usual) > 1e-6 else {}
