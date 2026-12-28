"""The projectile an action takes by its skill's art variation, and a skill's ActiveSkillTypes, read alike for the
ordinary monsters' skills (monster_skills.py) and the bosses' (bosses.py)."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dat  # noqa: E402


def types_of(e, active, skill_types):
    """The ActiveSkillTypes Ids of a GrantedEffects row: its ActiveSkill's with the effect's added and without its
    excluded ones."""
    if e["ActiveSkill"] is None:
        return []
    ts = [t for t in (active[e["ActiveSkill"]]["ActiveSkillTypes"] or []) + (e["AddedActiveSkillTypes"] or [])
          if t not in (e["ExcludedActiveSkillTypes"] or [])]
    return [skill_types[t] for t in sorted(set(ts))]


def resolver(stat_ids):
    """art_projectile over the client's tables."""
    projectiles = dat.table("Projectiles")
    art_variations = dat.table("ProjectilesArtVariations")
    art_by_variant = {(r["Id"], r["Variant"]): r for r in art_variations}
    art_rows = {}
    for r in dat.table("SkillArtVariations"):
        if r["ProjectileArt"]:
            for k in r["ActiveSkill"] or []:
                art_rows.setdefault(k, r)

    def art_projectile(e, constants):
        """The Projectiles row an action takes through the client's "GetProjectileArtVariation" (0x14198c3c0 ->
        0x141f24500, index 0): the SkillArtVariations row that lists the skill's ActiveSkills row, its first
        ProjectileArt (a ProjectilesArtVariations row, variant 0), and of that row's Id the one whose Variant is the
        value of the SkillArtVariations row's Stat in the skill's stats (0 when it has none; skill_art_variation is
        GrantedEffects +0x9f, record_variations). The first Projectiles row of it, or None.

        Used for the action classes checked to take their type this way (their vtable +0x880 returns no Projectiles
        Id of their own, 0x1401085f0): MonsterSoulrend (vtable 0x14330ba30, +0x888 = 0x1415435e0) and the projectile
        class of ActionTypes Melee with a bow in the main hand (vtable 0x1431fc388, +0x888 = 0x141972710)."""
        r = art_rows.get(e["ActiveSkill"])
        if r is None:
            return None
        stat = stat_ids[r["Stat"]] if r["Stat"] is not None else None
        variant = (e["_22"] or 0) if stat == "skill_art_variation" else constants.get(stat, 0)
        row = art_by_variant.get((art_variations[r["ProjectileArt"][0]]["Id"], variant))
        if row is None or not row["Projectiles"]:
            return None
        p = projectiles[row["Projectiles"][0]]
        return {"id": p["Id"], "speed": p["ProjectileSpeed"], "radius": p["CollisionRadius"],
                "useTarget": bool(p["UseTargetLocation"])}
    return art_projectile
