"""DR-625 (2026-12-04): Mob rows whose NPC template replaces what the row says.

What the server does (GameNPC.LoadTemplate, GameMerchant.LoadTemplate/LoadFromDatabase, Region.LoadFromDatabase):
  * template with ReplaceMobValues=1: Name, Suffix, GuildName, Flags, Race, BodyType, Faction, MaxSpeed always come
    from the template; Level / Model / Size from the template when it lists any (random pick); ClassType from the
    template when it names one other than DOL.GS.GameNPC. Several NpcTemplate rows with one TemplateId = a random pick.
  * merchant item list (any template, ReplaceMobValues or not): the row's ItemsListTemplateID wins when it has one;
    a row without a list sells the template's. Before d874409db6 a respawn swapped the row's list back to the
    template's (that is the "list after respawn" count below).
  * keep guards (GameKeepGuard and subclasses) set name, guild, model and level in code: skipped.

Sorting (see templates.md):
  (a) the row is a copy / a later import that wrongly kept a template -> FIXES below (NPCTemplateID -1 or the
      template that carries the row's own name), plus one template-name typo.
  (b) the template is right, the row's own value is stale or a placeholder -> no change.
  (c) unclear -> owner decision. TITLES is the optional fix for the biggest (c) group (merchant titles).

Usage: make_npc_template_overrides_edits.py <world.sqlite3.db> <out-dir>
Writes npc-template-overrides-2026-12-04-b.edits.json (a), npc-template-titles-2026-12-04.edits.json (c, optional)
and npc-template-overrides-2026-12-04.report.json (every mismatch with its group).
"""
import collections
import json
import sqlite3
import sys
from pathlib import Path

DEFAULT_CLASS = 'DOL.GS.GameNPC'
# GameMerchant subclasses in this build (and the keep guard merchants), by short class name.
MERCHANTS = {'GameMerchant', 'GameBountyMerchant', 'GameChampionMerchant', 'GameItemCurrencyMerchant',
             'GameBloodSealsMerchant', 'GameDarknessFallsSealsMerchant', 'GameDiamondSealsMerchant',
             'GameSapphireSealsMerchant', 'GameEmeraldSealsMerchant', 'GameAuruliteMerchant', 'GameAtlanteanGlassMerchant',
             'GameDragonMerchant', 'GameCustomCurrencyMerchant', 'BuffMerchant', 'BuffMerchantEvent', 'GameBoatStableMaster',
             'GameMithrilMerchant', 'GameStableMaster', 'GameHousingHastener', 'PotionMerchant', 'OFMerchant',
             'OFMerchantHome', 'GameGuardMerchant', 'GameItemCurrencyGuardMerchant', 'GuardMerchant'}
KEEP_GUARDS = {'GameKeepGuard', 'FrontierHastener', 'GameGuardMerchant', 'GameItemCurrencyGuardMerchant', 'GateKeeperIn',
               'GateKeeperOut', 'GuardArcher', 'GuardCaster', 'GuardCommander', 'GuardCorpseSummoner', 'GuardFighter',
               'GuardFighterRK', 'GuardHealer', 'GuardLord', 'GuardMerchant', 'GuardStaticArcher', 'GuardStaticCaster',
               'GuardStealther', 'MissionMaster', 'PostArcher', 'PostCommander', 'PostFighter', 'PostLord'}

# Already planned on fix/verifyworld-1204 (npc-template-overrides-2026-12-04.edits.json): not repeated here.
VERIFYWORLD = {'cl15-blood-weapons-alb', 'cl15-blood-weapons-mid', 'cl15-blood-weapons-hib',
               '0499de58-e4c9-4849-8fd5-da0b98739f78'}

# (a) Mob_ID -> (NPCTemplateID it has now, changes, why). A row is only changed while it still has that template.
FIXES = {
    'veil-rift-warden': (60165451, {'NPCTemplateID': -1},
                         'our copy of a Royal Guard (catacombs-way-out 11-09): showed as "Royal Guard", a throne-room porter'),
    '1a791aea-a8ad-4fc4-a851-ad5abe462c33': (60266077, {'NPCTemplateID': -1},
                         'Fiorion (L37, Underground Forest) spawned as a second Duke Satori, the L67-75 Darkness Falls epic'),
    'a6c92985-9bf7-461a-aede-a79da5d1e7d6': (60160293, {'NPCTemplateID': -1},
                         'Tir na Nog armor merchant Eachann spawned as the Mentalist Trainer Eachann (other NPC, same name)'),
    '9facc80e-fa90-4975-87d3-6845a3efd4be': (60159637, {'NPCTemplateID': -1, 'Guild': 'Spellcrafters Master'},
                         'Hib housing Spellcrafters Master (EoD: no template) became Midgard sword merchant Dalla'),
    'f32f3717-f645-4868-8c41-6c769a3c071b': (60162389, {'NPCTemplateID': -1, 'Guild': 'Spellcrafters Master'},
                         'Mid housing Spellcrafters Master (EoD: no template) became Warlock Trainer Idotan'),
    'a5e2b120-3af8-4415-9f08-30423cb9f1dc': (60161488, {'NPCTemplateID': -1},
                         'Alb housing Spellcrafters Master (EoD: no template) became Hibernian armor merchant Gorawen'),
    '21217ad3-06b6-4f7a-813b-32921d1a7dae': (60160857, {'NPCTemplateID': -1},
                         'Hib housing Vault Banker (EoD: no template) lost its title to the Finian template'),
    '5a67bbbf-c145-4fc5-b1c7-1c8c28bde8da': (60162785, {'NPCTemplateID': -1},
                         'Hib housing Vault Banker (EoD: no template) became the Healer Keagan'),
    'b1bd7b1f-9cfb-49c2-a07a-a33f54d53128': (770005, {'NPCTemplateID': 13207},
                         'Brannoc spawned as a "granite giant gatherer"; EoD gives this row his own template 13207'),
}
# (a) every row with this name on the first template moves to the second (a template that carries the row's name).
RENAME_MOVES = {
    ('seithkona', 60165739): (22005, 'spawned as level-5 "seithkona initiate"; 22005 is seithkona 14-16 (rows 14-17)'),
    ('bone-eater oracle', 60158618): (60158623, 'spawned as "bone-eater eviscerater"; 60158623 is the oracle template'),
    ('miserable zombie', 60166983): (60164095, 'spawned as "thawing corpse"; 60164095 is the zombie template 40 others use'),
}
# (a) template name typo: every Mob on it is named the live spelling (Allakhazam: gemclicker horder).
TEMPLATE_NAMES = {60161244: ('gemklicker horder', 'gemclicker horder')}

# (c) not changed, listed for the owner in templates.md.
UNCLEAR = {
    ('small walking boulder', 60166254): 'all 29 rows say boulder L15-22; template is "small walking rock" L2-3 (EoD same)',
    ('Viking Jarl', 60157473): '17 NF rows (11-15 import) show as "Viking Huscarl" L255; unused template 60167666 Viking Jarl L99',
}


def short(ct):
    return (ct or '').split('.')[-1]


def csv(v):
    return [x.strip() for x in str(v or '').split(',') if x.strip()]


def survey(con):
    con.row_factory = sqlite3.Row
    tpl = collections.defaultdict(list)
    for t in con.execute('select * from NpcTemplate'):
        tpl[t['TemplateId']].append(dict(t))
    mobs = [dict(m) for m in con.execute('select * from Mob where NPCTemplateID not in (-1, 0)')]
    users = collections.Counter(m['NPCTemplateID'] for m in mobs)
    out = []
    for m in mobs:
        variants = tpl.get(m['NPCTemplateID'], [])
        if not variants:
            continue
        rmv = [t for t in variants if t['ReplaceMobValues']]

        def eff_class(t):
            if t['ReplaceMobValues'] and t['ClassType'] and t['ClassType'] != DEFAULT_CLASS:
                return t['ClassType']
            return m['ClassType']

        keep_guard = short(m['ClassType']) in KEEP_GUARDS or any(short(eff_class(t)) in KEEP_GUARDS for t in variants)
        d = {}
        if rmv and not keep_guard:
            names = {t['Name'] or '' for t in rmv}
            if all(n.lower() != (m['Name'] or '').lower() for n in names):
                d['name'] = sorted(names)
            elif (m['Name'] or '') not in names:
                d['name_case'] = sorted(names)
            guilds = {t['GuildName'] or '' for t in rmv}
            if (m['Guild'] or '') not in guilds:
                d['guild'] = sorted(guilds)
            classes = {t['ClassType'] for t in rmv if t['ClassType'] and t['ClassType'] != DEFAULT_CLASS}
            if classes and (m['ClassType'] or '') not in classes:
                d['class_from_template' if (m['ClassType'] or DEFAULT_CLASS) == DEFAULT_CLASS else 'class'] = sorted(classes)
            models = [t for t in rmv if csv(t['Model'])]
            if models and all(str(m['Model']) not in csv(t['Model']) for t in models):
                d['model'] = sorted({t['Model'] for t in models})
        for t in variants:
            tl, ml = t['ItemsListTemplateID'] or '', m['ItemsListTemplateID'] or ''
            if tl and short(eff_class(t)) in MERCHANTS | {s for s in [short(eff_class(t))] if 'Merchant' in s}:
                if not ml:
                    d['list'] = tl
                elif ml.lower() != tl.lower():
                    d['list_after_respawn'] = tl
        if d:
            out.append({'mob': m['Mob_ID'], 'name': m['Name'], 'guild': m['Guild'], 'class': short(m['ClassType']),
                        'list': m['ItemsListTemplateID'], 'region': m['Region'], 'realm': m['Realm'],
                        'template': m['NPCTemplateID'], 'template_name': variants[0]['Name'],
                        'template_guild': variants[0]['GuildName'], 'template_users': users[m['NPCTemplateID']],
                        'variants': len(variants), 'differs': d})
    return out, tpl, mobs


def title_fixes(rows, tpl, mobs, skip):
    """(c) optional: single-NPC templates whose title is older than the row's (the row's list already sells the
    row's goods, the title says something else). Only templates whose every user has the same row Guild."""
    by_tpl = collections.defaultdict(list)
    for m in mobs:
        by_tpl[m['NPCTemplateID']].append(m)
    edits, notes = [], []
    done = set()
    for r in rows:
        if 'guild' not in r['differs'] or r['mob'] in skip or r['template'] in done:
            continue
        guild = r['guild'] or ''
        tguild = r['template_guild'] or ''
        users = by_tpl[r['template']]
        variants = tpl[r['template']]
        merchant = r['class'] in MERCHANTS or 'Merchant' in r['class']
        why = None
        if not guild:
            why = 'row has no title; the template title is the one players see (b)'
        elif guild.startswith('Part of ') or 'Quest' in guild:
            why = 'row title is a DOL quest marker, not a live title (b)'
        elif len(variants) > 1 or {u['Guild'] or '' for u in users} != {guild}:
            why = 'template shared by rows with other titles (c)'
        elif guild.endswith('Merchant') and not merchant:
            why = 'row is titled a merchant but is not one (c)'
        elif merchant and not (r['list'] or ''):
            why = 'merchant row without its own list (c)'
        elif guild == 'Merchant' and tguild:
            why = 'template title is more specific than "Merchant" (b)'
        if why:
            notes.append({'template': r['template'], 'name': r['name'], 'row': guild, 'template_title': tguild, 'why': why})
            continue
        done.add(r['template'])
        for v in variants:
            edits.append({'table': 'NpcTemplate', 'key': v['NpcTemplate_ID'], 'set': {'GuildName': guild}})
        notes.append({'template': r['template'], 'name': r['name'], 'row': guild, 'template_title': tguild,
                      'why': 'planned: template title -> row title'})
    return edits, notes


def main(db, outdir):
    con = sqlite3.connect(f'file:{db}?mode=ro', uri=True)
    rows, tpl, mobs = survey(con)
    by_id = {m['Mob_ID']: m for m in mobs}
    edits, fixed = [], {}
    for mid, (tid, changes, why) in FIXES.items():
        m = by_id.get(mid)
        if m and m['NPCTemplateID'] == tid:
            edits.append({'table': 'Mob', 'key': mid, 'set': changes})
            fixed[mid] = why
    for (name, tid), (new, why) in RENAME_MOVES.items():
        for m in mobs:
            if m['Name'] == name and m['NPCTemplateID'] == tid:
                edits.append({'table': 'Mob', 'key': m['Mob_ID'], 'set': {'NPCTemplateID': new}})
                fixed[m['Mob_ID']] = why
    for tid, (old, new) in TEMPLATE_NAMES.items():
        for v in tpl.get(tid, []):
            if v['Name'] == old:
                edits.append({'table': 'NpcTemplate', 'key': v['NpcTemplate_ID'], 'set': {'Name': new}})
                for m in mobs:
                    if m['NPCTemplateID'] == tid and m['Name'] == new:
                        fixed[m['Mob_ID']] = f'template {tid} name typo "{old}" -> "{new}"'
    titles, title_notes = title_fixes(rows, tpl, mobs, set(fixed) | VERIFYWORLD)
    for r in rows:
        if r['mob'] in VERIFYWORLD:
            r['group'] = 'a (planned on fix/verifyworld-1204)'
        elif r['mob'] in fixed:
            r['group'], r['why'] = 'a', fixed[r['mob']]
        elif any(r['name'] == n and r['template'] == t for (n, t) in UNCLEAR):
            r['group'] = 'c'
            r['why'] = next(w for (n, t), w in UNCLEAR.items() if r['name'] == n and r['template'] == t)
        else:
            r['group'] = 'b/c, see report counts'
    out = Path(outdir)
    (out / 'npc-template-overrides-2026-12-04-b.edits.json').write_text(json.dumps(edits, indent=1), encoding='utf-8')
    (out / 'npc-template-titles-2026-12-04.edits.json').write_text(json.dumps(titles, indent=1), encoding='utf-8')
    counts = collections.Counter(k for r in rows for k in r['differs'])
    (out / 'npc-template-overrides-2026-12-04.report.json').write_text(json.dumps(
        {'counts': counts, 'fixed_a': len(fixed), 'title_fixes': len(titles), 'title_notes': title_notes,
         'rows': [r for r in rows if set(r['differs']) - {'name_case', 'class_from_template', 'model'}]},
        indent=1, default=str), encoding='utf-8')
    print('mismatch kinds:', dict(counts))
    print(f'(a) edits: {len(edits)} ({len(fixed)} mobs); (c) title edits: {len(titles)}')


if __name__ == '__main__':
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    main(sys.argv[1], sys.argv[2])
