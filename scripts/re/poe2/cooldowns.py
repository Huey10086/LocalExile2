"""The cooldown a skill shares with others (GrantedEffectsPerLevel CooldownGroup).

A use whose skill has a group other than 66 starts its cooldown on every cooldown record of the actor with the same group,
unless the skill has virtual_ignore_shared_cooldowns (client 27491293: 0x1422a13f0, the walk 0x1422a1890 over the records'
+0x44). Read for the client's own manager; that a monster on the server does the same is inferred.
"""

NOT_SHARED = 66


def group_of(level_row):
    """The group of a GrantedEffectsPerLevel row, 0 when its cooldown is its own or there is none."""
    if not level_row or not level_row["Cooldown"] or level_row["CooldownGroup"] is None:
        return 0
    return 0 if level_row["CooldownGroup"] == NOT_SHARED else level_row["CooldownGroup"]
