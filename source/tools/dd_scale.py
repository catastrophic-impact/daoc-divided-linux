"""daoc.gg spell damage scale (DR-031 follow-up, 2026-12-04).

daoc.gg gives a nuke's, bolt's, snare nuke's and archery shot's damage in tenths (Ice Blast (Major) 1795 = 179.5;
Allakhazam shows the /10 figure). Its damage-over-time and heal figures are 1:1. The local-only data files
(source/tools/*_data.py, made by scratch generators) were written at other scales: archery_data.py at x0.178 (the
shots hit 1.78x live), class_lines_data.py at x0.0992 and spell_drift_data.py at DD_SCALE 0.0994 (the median of the
stock rows, which are live/10 cut to whole numbers, so 0.8% low). to_tenths() turns such a number back into live/10.
A data file regenerated at the right scale should say so with SCALE / DD_SCALE = 0.1; then nothing changes.
"""
LIVE = 0.1
# Spell types whose Damage the generators scaled with the direct-damage factor (lifedrains, damage shields and damage
# adds were already written in tenths, damage over time 1:1).
DD_TYPES = frozenset({'DirectDamage', 'DirectDamageWithDebuff', 'DamageSpeedDecrease', 'Bolt', 'ChainDirectDamage'})


def to_tenths(damage, scale):
    """A Damage written at `scale` x live's figure, rewritten at live / 10 (live's figure rounded to a whole number)."""
    if not damage or abs(scale - LIVE) < 1e-9:
        return damage
    return round(round(damage / scale) * LIVE, 1)
