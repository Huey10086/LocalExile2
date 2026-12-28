"""Self-check of monster_hit_types.py on hand-made tables (no game files needed).

    python scripts/re/poe2/test_monster_hit_types.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import json
import os
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import monster_hit_types as mht  # noqa: E402

STATS = ["spell_minimum_base_physical_damage", "spell_maximum_base_physical_damage", "spell_minimum_base_fire_damage",
         "active_skill_base_physical_damage_%_to_convert_to_cold", "active_skill_base_fire_damage_%_to_convert_to_chaos",
         "non_skill_base_physical_damage_%_to_convert_to_chaos", "non_skill_base_physical_damage_%_to_convert_to_lightning",
         "global_poison_on_hit"]
# Skill: (its base damage, its constant stats, whether it is an attack)
SKILLS = {"Storm": ({0: 0.8, 1: 1.2}, {3: 40}, False), "FireStorm": ({2: 0.5}, {4: 60}, False), "Orb": ({0: 0.8, 1: 1.2}, {5: 60}, False),
          "Swing": ({}, {}, True), "ColdSwing": ({}, {3: 80}, True)}


def tables():
    ids = list(SKILLS)
    return {
        "Stats": [{"Id": s} for s in STATS],
        "GrantedEffects": [{"Id": s, "StatSet": i, "ActiveSkill": 0 if SKILLS[s][2] else 1} for i, s in enumerate(ids)],
        "GrantedEffectStatSets": [{"ConstantStats": list(c), "ConstantStatsValues": list(c.values())} for _, c, _ in SKILLS.values()],
        "GrantedEffectStatSetsPerLevel": [{"StatSet": i, "GemLevel": 1, "FloatStats": list(SKILLS[s][0]),
                                           "FloatStatsValues": list(SKILLS[s][0].values()), "SpellCritChance": 700 if s == "Storm" else 0} for i, s in enumerate(ids)],
        "ActiveSkills": [{"Id": "melee", "ActiveSkillTypes": [0]}, {"Id": "spell", "ActiveSkillTypes": [1]}],
        "ActiveSkillType": [{"Id": "Attack"}, {"Id": "Spell"}],
        "Mods": [{"Stat1": 6, "Stat1Value": [50, 50], "Stat2": 7, "Stat2Value": [1, 1]}],
        "MonsterVarieties": [{"AttackCrit": 0.05}, {"Mods": [0], "AttackCrit": 0.065}],
        "DefaultMonsterStats": [{"PoiseThreshold": 40, "AilmentThreshold": 20}],
    }


def generate():
    """The file's contents for a variety without mods and one with a conversion mod, each with every hit in turn."""
    ids = list(SKILLS)
    varieties = [{"id": f"{who} {s}", "row": row, "attackEffect": i, "attackLevels": [[1, 0, i]], "ranged": {"effect": i, "levels": [[1, 0, i]]}}
                 for row, who in enumerate(("Plain", "Modded")) for i, s in enumerate(ids)]
    with tempfile.TemporaryDirectory() as tmp:
        out = os.path.join(tmp, "monster-hit-types.json")
        with open(os.path.join(tmp, "monster-varieties.json"), "w", encoding="utf-8") as f:
            json.dump(varieties, f)
        with patch.object(mht, "DATA", tmp), patch.object(mht, "OUT", out), patch.object(mht.dat, "table", tables().get):
            mht.main()
        with open(out, encoding="utf-8") as f:
            return json.load(f)


class HitTypes(unittest.TestCase):
    def test_a_skills_base_damage_is_converted(self):
        made = generate()
        for skill, types in {"Storm": {"physical": 60, "cold": 40}, "FireStorm": {"fire": 40, "chaos": 60}, "Orb": {"physical": 40, "chaos": 60},
                             "Swing": {"physical": 100}, "ColdSwing": {"physical": 20, "cold": 80}}.items():
            self.assertEqual(types, made["effects"][skill]["types"], skill)
            for hit in ("melee", "ranged"):
                self.assertEqual(types, made["varieties"][f"Plain {skill}"][hit]["types"], skill)

    def test_a_varietys_mod_converts_what_the_skill_left(self):
        made = generate()["varieties"]
        for hit in ("melee", "ranged"):
            self.assertEqual({"physical": 50, "lightning": 50}, made["Modded Swing"][hit]["types"])
            self.assertEqual({"physical": 10, "cold": 80, "lightning": 10}, made["Modded ColdSwing"][hit]["types"])
            self.assertEqual({"fire": 40, "chaos": 60}, made["Modded FireStorm"][hit]["types"])
            self.assertEqual({"global_poison_on_hit": 1}, made["Modded Swing"][hit]["stats"])

    def test_an_attack_takes_the_varietys_critical_chance_and_a_spell_its_own(self):
        made = generate()
        self.assertEqual((500, 650), (made["varieties"]["Plain Swing"]["critical"], made["varieties"]["Modded Swing"]["critical"]))
        for hit in (made["effects"]["Swing"], made["varieties"]["Plain Swing"]["melee"]):
            self.assertEqual((True, None), (hit.get("attack"), hit.get("critical")))
        for hit in (made["effects"]["Storm"], made["varieties"]["Plain Storm"]["ranged"]):
            self.assertEqual((None, 700), (hit.get("attack"), hit.get("critical")))
        self.assertEqual((None, None), (made["effects"]["Orb"].get("attack"), made["effects"]["Orb"].get("critical")))

    def test_conversions_of_more_than_all_are_scaled_down(self):
        both = {"active_skill_base_physical_damage_%_to_convert_to_cold": 150, "active_skill_base_physical_damage_%_to_convert_to_fire": 50}
        self.assertEqual({"fire": 25, "cold": 75}, mht.hit_types({}, both))

    def test_a_roll_avoids_strikes_projectiles_and_what_is_flagged(self):
        flag, never = "base_skill_can_be_avoided_by_dodge_roll", "base_skill_cannot_be_avoided_by_dodge_roll_or_blocked"
        for stats, types, avoided in (({flag}, {"Attack"}, True), (set(), {"Strike"}, True), ({"base_is_projectile"}, set(), True),
                                      ({"base_is_projectile", "is_not_projectile_override"}, set(), False), (set(), {"Attack", "Projectile"}, False),
                                      ({flag, never}, {"Strike"}, False), ({"is_area_damage"}, {"Attack"}, False)):
            self.assertEqual(avoided, mht.roll_avoids(stats, types), (stats, types))

    def test_the_percentages_sum_to_100(self):
        self.assertEqual({"fire": 34, "cold": 33, "lightning": 33}, mht.hit_types({"fire": 1, "cold": 1, "lightning": 1}, {}))


if __name__ == "__main__":
    unittest.main()
