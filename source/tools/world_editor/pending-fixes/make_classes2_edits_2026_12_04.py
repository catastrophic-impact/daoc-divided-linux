"""Agent classes2, 2026-12-04: world plans for DR-555 (icons / cast effects), DR-621 (daoc.gg values)
and DR-561 (damage types). Writes the edits files next to this script; plan each with
    python source/tools/world_editor/cli.py --profile modern plan <edits.json> --out <name>.patch.json

Rule for DR-555 (same as the 11-27 and classes-1204 passes): use the stock 1.130 client spells.csv row that
has the spell's own name. A row is only listed when the picture (icons) or the effect columns
(Anim / Effect / CasterFX) of the row we use differ from that own-name row, so nothing here is a no-op.
"""
import json
from pathlib import Path

HERE = Path(__file__).parent


def spell(sid, **cols):
    return {"table": "Spell", "where": {"SpellID": sid}, "set": cols}


def write(name, edits):
    (HERE / f"{name}.edits.json").write_text(json.dumps(edits, indent=1) + "\n", encoding="utf8")
    print(name, len(edits))


# ---- DR-555: own-name client rows, all realms (rows the 11-27 recheck and classes-1204 did not cover)
icons = [
    # Midgard Valkyrie Spirit Empowerment procs: cast effect was Hinder Prey's; own buff rows carry the cast animation
    spell(2893, ClientEffect=2890),            # Snaring Blow
    spell(2894, ClientEffect=2891),            # Hunter's Trap
    # Hibernia Bard and Warden Regrowth spec heals (the Albion Friar copy 75051 is in classes-1204's plan)
    spell(75146, ClientEffect=4861), spell(75414, ClientEffect=4861),   # Greater Revival (was Minor Revival)
    spell(75147, ClientEffect=4862), spell(75415, ClientEffect=4862),   # Greater Regeneration (was Minor Regeneration)
    spell(75149, ClientEffect=4864), spell(75417, ClientEffect=4864),   # Greater Restoration (was Group Purification)
    spell(75150, ClientEffect=4865), spell(75418, ClientEffect=4865),   # Greater Resuscitation (was Resuscitation)
    # Hibernia Druid Nature 23: the series is 5219 Ivy, 5220 Tendrils, 5221 Creepers, 5222 Tangleweed, 5223 Thornweed
    spell(75072, Icon=5221, ClientEffect=5221),                          # Grasping Creepers (was Holding Vines)
    # Mauler style procs (all three realms share these rows): Snare aura / Front Kick borrowed
    spell(79614, Icon=2135, ClientEffect=2135),   # Hindered (Uppercut), like every other Hindered row
    spell(79615, Icon=2135, ClientEffect=2135),   # Hindered (Wind Taker)
    spell(79630, Icon=2135, ClientEffect=2135),   # Hindered (Eagle Strike)
    spell(79631, Icon=10717, ClientEffect=10717), # Cross
    spell(79700, Icon=10719, ClientEffect=10719), # Phoenix Strike
    spell(79802, Icon=10716, ClientEffect=10716), # Gut Shot
    spell(79400, Icon=10702, ClientEffect=10702), # Jolting Staff (was icon 0, effect Ice Blast)
    # Skald Grand Finale style proc (Hammer): Hammer of Grace borrowed; client has its own Grand Finale row
    spell(20707, Icon=15348, ClientEffect=15348),
    # Albion style proc Slowed (Diamond Slash, Lambast, ...): icon was Bleeding
    spell(20604, Icon=2140),
    # Valewalker scythe procs: Spray of Needles played Frigid Mists; Conflagration played Crushing Aura
    spell(20125, ClientEffect=11265),
    spell(79603, ClientEffect=358),
]
write("class-icons-effects-2-2026-12-04", icons)

# Option (owner call): Warlock Cursing roots. daoc.gg names them like the Midgard Suppression roots
# (Lessen Movement ...), whose client rows are 2671-2678; ours use the 'Cursed ... Root' rows 12085-12091.
warlock_roots = [(66055, 2671), (66056, 2672), (66057, 2673), (66058, 2674), (66059, 2675), (66060, 2676), (66061, 2678)]
write("option-warlock-root-icons-2026-12-04", [spell(s, Icon=c, ClientEffect=c) for s, c in warlock_roots])

# Option (owner call): Midgard Wildblade (Shadowblade 6861, Hunter 6849) has no client row; Wildcat and
# Wildsting use 450 'Wildcat/Wild Sting'. Gives the three realms' 'Wild' sword styles one picture.
write("option-wildblade-icon-2026-12-04", [
    {"table": "Style", "where": {"StyleID": 6861}, "set": {"Icon": 450}},
    {"table": "Style", "where": {"StyleID": 6849}, "set": {"Icon": 450}},
])

# Option (owner call): Valkyrie Spirit Empowerment 45 is named like the 35 rank; client row 2882 is
# 'Indomitable Warrior Spirit'.
write("option-valkyrie-indomitable-name-2026-12-04", [spell(2882, Name="Indomitable Warrior Spirit")])

# ---- DR-621: daoc.gg value gaps not in classes-1204's class-values plan
values = [
    # Bonedancer Punish commands: daoc.gg range 1500 (the Disarm sub-spells are already 1500)
    *[spell(s, Range=1500) for s in (77260, 77262, 77264, 77266, 77268)],
    # Bonedancer Hindering / Grasping Totem and Mentalist Speedwarp: daoc.gg has no instant flag -> 2 s base cast
    spell(77218, CastTime=2), spell(77220, CastTime=2), spell(77751, CastTime=2),
]
write("class-values-2-2026-12-04", values)

# ---- DR-561: damage types to daoc.gg that need an owner call (codes 0 energy, 5 cold, 6 matter, 7 spirit, 8 body)
# Warlock Cursing baseline DDs and bolts: daoc.gg spirit (code 7); ours matter from the 1.127 note
# ("baseline direct damage spells ... changed from Spirit to Matter"). daoc.gg keeps 66030 and 66040 matter.
curses = list(range(66031, 66040)) + list(range(66045, 66054))
write("option-warlock-curses-spirit-2026-12-04", [spell(s, DamageType=15) for s in curses])

# Non-damage spells where daoc.gg's damage_type differs (decides only which resist shortens the duration).
cc = [
    *[spell(s, DamageType=12) for s in (1171, 1172, 1173, 1174, 1175, 1191, 1195, 1196)],   # Minstrel mezzes -> energy
    spell(1185, DamageType=10), spell(77734, DamageType=10),                                # Cant of Perplexity, Confounding Cast -> body
    *[spell(s, DamageType=14) for s in (75255, 75256, 75257)],                              # Wizard Magma heat debuffs -> matter
    *[spell(s, DamageType=12) for s in (75281, 75282, 75283, 75284)],                       # Sorcerer Leg Lock snares -> energy
    *[spell(s, DamageType=11) for s in (75286, 75287, 877, 878, 879, 880, 881, 882, 883, 884)],  # Cabalist resist debuffs -> cold
    *[spell(s, DamageType=11) for s in (68097, 68098, 68099)],                              # Bainshee Reverberating -> cold
]
write("option-cc-debuff-damage-types-2026-12-04", cc)
