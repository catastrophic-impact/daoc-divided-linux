"""The help's class list. Jobs follow bots/BotSpecCall.cs, build words bots/specs/BotSpec.cs: keep them in step."""

# class -> words that name a build in "lf <build> <class>"
REALMS = {
    "Albion": {
        "Armsman": "shield, two", "Cabalist": "matter, body, spirit", "Cleric": "rejuv, enhance, smite",
        "Friar": "rejuv, enhance, staff", "Heretic": "enhance, rejuv", "Infiltrator": "", "Mercenary": "dual, shield",
        "Minstrel": "", "Necromancer": "deathsight, painworking, servant", "Paladin": "shield, two",
        "Reaver": "soulrending", "Scout": "", "Sorcerer": "matter, body, mind", "Theurgist": "earth, ice, air",
        "Wizard": "earth, ice, fire", "Mauler": "two, dual", "Death Knight": "deathsight, painworking, servant",
        "Sovereign": "shield, two",
    },
    "Midgard": {
        "Berserker": "", "Bonedancer": "dark, supp, army", "Healer": "mend, aug, pac", "Hunter": "spear",
        "Runemaster": "dark, supp, rune", "Savage": "two, dual", "Shadowblade": "left, two",
        "Shaman": "mend, aug, subt", "Skald": "shield, two", "Spiritmaster": "dark, supp, summ",
        "Thane": "shield, two", "Valkyrie": "shield, two", "Warlock": "cursing, hexing, witchcraft",
        "Warrior": "shield, two", "Mauler": "two, dual", "Stormforged": "shield, two",
    },
    "Hibernia": {
        "Animist": "arboreal, creeping, verdant", "Bainshee": "shriek, wail, guard", "Bard": "regrowth",
        "Blademaster": "dual, shield", "Champion": "shield, two", "Druid": "regrowth, nurture, nature",
        "Eldritch": "light, mana, void", "Enchanter": "light, mana, enchantment", "Hero": "shield, two",
        "Mentalist": "light, mana, menta", "Nightshade": "", "Ranger": "", "Valewalker": "", "Vampiir": "",
        "Warden": "regrowth, nurture, battle", "Mauler": "two, dual", "Sovereign": "shield, two",
    },
}

HEAL = {"Cleric", "Healer", "Druid", "Friar", "Shaman", "Warden", "Bard", "Heretic"}
TANK = {"Armsman", "Paladin", "Reaver", "Warrior", "Thane", "Hero", "Champion", "Stormforged", "Sovereign",
        "Mercenary", "Blademaster", "Berserker", "Savage", "Valewalker",
        "Valkyrie"}
NO_DPS = {"Healer"}


def line(name, builds):
    jobs = [job for job, can in (("heal", name in HEAL), ("tank", name in TANK), ("dps", name not in NO_DPS)) if can]
    calls = [f"lf {name} {word}" if word == "menta" else f"lf {word} {name}" for word in filter(None, builds.split(", "))]
    text = f"{name} - in group: spec {', '.join(jobs)}."
    return text + (f" To call one: {', '.join(calls).lower()}." if calls else "")


def topics():
    pages = {"Classes and Specs": """Two ways to choose what a bot does.

In your group, say <name> spec heal, <name> spec tank or <name> spec dps. The bot changes its build, weapons and job while out of combat.

To call a free bot with a certain build, say lf <build> <class>, such as lf smite cleric or lf supp spiritmaster.

[Albion Classes]
[Midgard Classes]
[Hibernia Classes]"""}
    for realm, classes in REALMS.items():
        pages[f"{realm} Classes"] = "\n".join(line(name, builds) for name, builds in classes.items())
    return pages
