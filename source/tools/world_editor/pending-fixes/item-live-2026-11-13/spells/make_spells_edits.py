"""Item live pass 2026-11-13, spells agent: every Spell row a live 1.130 item uses, as SpellID 800000 + live spell id.

    python -I make_spells_edits.py <opendaoc.sqlite3.db> <reference.sqlite3> <daoc_item_database_combined.zip> <out dir> [online-herald-*.json ...]

Reads only. Writes <out dir>/spells.edits.json, needed-by-items.json, report.json, summary.json.

1. Collects every spell any live item uses (Herald 1.126 export abilities, incl. artifacts and the online Herald
   records; DAoC Buddy abilities; DAoC.gg ability names/delves through the Herald item+ordinal).
2. Builds each one with herald_items.Herald's rules (2026-11-08 passes), plus rules added here (stat enhancement,
   endurance drain/regen, omni-lifedrain, damage shield, bladeturn, stun, crit chance, ...). Where the Herald delve
   block is empty, the DAoC.gg delve of the same ability is parsed instead; Buddy's live text fills numbers.
3. Missing rows are inserted (Item Effects line membership, sub spells, custom values as the earlier passes do).
   Existing rows are compared; fixed only where the live delve proves it: the "shield" function (item AF charge) is
   an AF buff (SpecArmorFactorBuff, as Atlas 31131 "75 AF Buff"), not an absorb shield; health buffers absorb
   physical / magical / both as the live text says (AblativeArmor / MagicAblativeArmor / BothAblativeArmor); cast
   time and PBAE radius from the delve. Every other difference is reported, not changed.
4. Icon and ClientEffect of every spell an item uses (and every row made here) must be a 1.130 client spells.csv id;
   invalid ones get the most used valid pair of a row of the same type.
5. ItemTemplate spell columns that point at no Spell row are reported.
"""
import collections
import json
import os
import re
import sqlite3
import sys
import uuid
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))   # pending-fixes, for herald_items
import herald_items  # noqa: E402
from herald_items import Herald  # noqa: E402

DATE = '2026-11-13'
PKG = 'DR live items 2026-11-13 spells'
NS = uuid.UUID('9b0d3c55-6f1e-4c8a-a2b4-1f7e5d2c9a13')
AF_TYPE = 'SpecArmorFactorBuff'   # live "shield" item charge = the spec AF slot (Atlas 31131 "75 AF Buff")
DAMAGE_TYPES = {'DirectDamage', 'DamageOverTime', 'Bolt', 'Lifedrain', 'OmniLifedrain', 'DamageShield', 'DamageAdd',
                'DirectDamageWithDebuff', 'DamageSpeedDecrease'}
ITEM_COLS = ('SpellID', 'SpellID1', 'ProcSpellID', 'ProcSpellID1', 'PoisonSpellID')
DT = dict(herald_items.DT, Essence=12)   # the world's item rows store Essence damage as Energy (808725 Bolt)
STAT_BUFF = {'strength': 'StrengthBuff', 'dexterity': 'DexterityBuff', 'constitution': 'ConstitutionBuff',
             'quickness': 'QuicknessBuff'}
MT = {0: 'unknown 0', 1: 'offensive proc', 2: 'reactive proc', 3: 'worn', 4: 'worn (instrument/armor)', 6: 'charge',
      7: 'unknown 7'}
# the only existing-row columns this pass changes (everything else is reported)
FIX_COLS = ('Type', 'Damage', 'CastTime', 'Radius', 'DamageType', 'LifeDrainReturn', 'ResurrectMana', 'ResurrectHealth')
COMPARE = ('Type', 'Value', 'Damage', 'Duration', 'Target', 'Range', 'Radius', 'Frequency', 'DamageType', 'CastTime',
           'LifeDrainReturn', 'SubSpellID')


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


def parse_block(blk):
    """The Herald delve-block parser (herald_items.Herald.parse_spell) for a block of text."""
    f, text, sub, sub_text = {}, [], {}, []
    target, target_text = f, text
    for line in blk.replace('\r', '').split('\n'):
        line = line.strip().lstrip('(').rstrip(')').strip()
        if line == 'Sub-spell:':
            target, target_text = sub, sub_text
            continue
        m = re.match(r'^([A-Za-z/ -]+):\s*(.+)$', line)
        if m and m.group(1) not in target:
            target[m.group(1).strip()] = m.group(2).strip()
        elif line and not line.startswith('-'):
            target_text.append(line)
    f['_text'] = ' '.join(text)
    if sub:
        sub['_text'] = ' '.join(sub_text)
        f['_sub'] = sub
    return f


class LiveHerald(Herald):
    """Herald with artifacts, DAoC.gg delves where the export has none, Buddy text, and the extra rules below."""

    def __init__(self, zip_path, extra, spells, gg, buddy):
        super().__init__(zip_path, spells=spells, package=PKG, date=DATE, extra=extra)
        z = zipfile.ZipFile(zip_path)
        arts = [i for i in json.loads(z.read('static_objects.json').decode('utf8', 'replace'))['items'] if i.get('artifact')]
        self.items = self.items + [a for a in arts if a['id'] not in {i['id'] for i in self.items}]
        self.OFF = self.items
        self.gg, self.buddy = gg, buddy
        self.sid = None
        self.estimated = {}

    def parse_spell(self, sid):
        f, desc = super().parse_spell(sid)
        if not [k for k in f if not k.startswith('_')] and self.gg.get(sid, {}).get('description'):
            f = parse_block(self.gg[sid]['description'])
            desc = desc or f['_text']
        return f, desc

    def build_spell(self, sid):
        self.sid = sid
        return super().build_spell(sid)

    def rules_item_spells(self, fn, f, desc, row, num):
        typ = super().rules_item_spells(fn, f, desc, row, num)
        if typ:
            return typ
        bt = ' '.join(self.buddy.get(self.sid, []))
        text = ' '.join((desc, f.get('_text', ''), bt))
        fnl = fn.lower()
        found = lambda pat: re.search(pat, text, re.I)
        enemy = lambda: row.update({'Target': 'Enemy', 'Range': int(num('Range')) or 1500})
        dur = lambda default=0: row.update({'Duration': row['Duration'] or default})
        dtype = lambda word: DT.get((word or '').strip().title(), 0)

        if fnl == 'stat enhancement':
            m = found(r'Increases (?:your|the target\'s) (strength|dexterity|constitution|quickness) by (\d+)')
            if not m:
                return None
            row.update({'Value': float(m.group(2))})
            if f.get('Target', '').strip() == 'Controlled':
                row.update({'Target': 'Pet', 'Range': int(num('Range')) or 1500})
            return STAT_BUFF[m.group(1).lower()]
        if fnl == 'endurance drain':
            m = found(r'(\d+)% endurance is stolen') or found(r'loses (\d+) endurance')
            if not m:
                return None
            enemy()
            row.update({'Damage': float(m.group(1)), 'Value': float(m.group(1)), 'Radius': int(num('Radius'))})
            return 'EnduranceDrain'
        if fnl == 'endurance regen' and num('Value'):
            row.update({'Value': num('Value'), 'Target': 'Self', 'Range': 0})
            return 'EnduranceRegenBuff'
        if fnl == 'omni-lifedrain':
            m = found(r'Does ([\d.]+) (\w+) to the target.*?health \((\d+)%\), power \((\d+)%\) and endurance \((\d+)%\)')
            if not m:
                return None
            enemy()
            hp, pw, en = int(m.group(3)), int(m.group(4)), int(m.group(5))
            # OmniLifedrainSpellHandler: health = LifeDrainReturn %, power and endurance = ResurrectMana / ResurrectHealth
            # % of that share
            row.update({'Damage': float(m.group(1)), 'DamageType': dtype(m.group(2)), 'LifeDrainReturn': hp,
                        'ResurrectMana': round(100 * pw / hp) if hp else 0, 'ResurrectHealth': round(100 * en / hp) if hp else 0})
            return 'OmniLifedrain'
        m = found(r"attack speed reduced by (\d+)% for (\d+) sec")
        if m:
            enemy()
            row.update({'Value': float(m.group(1)), 'Duration': int(m.group(2))})
            return 'CombatSpeedDebuff'
        m = found(r'moves (\d+)% slower for (\d+) sec')
        if m:
            enemy()
            row.update({'Value': float(m.group(1)), 'Duration': int(m.group(2))})
            return 'SpeedDecrease'
        m = found(r"armor becomes (\d+)% less effective for (\d+) sec")
        if m:
            enemy()
            row.update({'Value': float(m.group(1)), 'Duration': int(m.group(2))})
            return 'ArmorAbsorptionDebuff'
        if fnl == 'damage shield':
            m = found(r'deals ([\d.]+) (\w+) damage to enemies')
            if not m:
                return None
            row.update({'Damage': float(m.group(1)), 'DamageType': dtype(m.group(2)), 'Target': 'Self', 'Range': 0})
            return 'DamageShield'
        if fnl == 'bladeturn' and row['Duration']:
            row.update({'Target': 'Self', 'Range': 0})
            return 'Bladeturn'
        if fnl == 'dmg w/resist decrease':
            m = found(r'Does ([\d.]+) (\w+) damage and decreases .*? by (\d+)%')
            if not m:
                return None
            enemy()
            row.update({'Damage': float(m.group(1)), 'DamageType': dtype(m.group(2)), 'Value': float(m.group(3))})
            return 'DirectDamageWithDebuff'
        if fnl == 'buff shear':
            enemy()
            row['Value'] = num('Maximum strength of buffs removed')
            return 'RandomBuffShear'
        if fnl == 'stun' and row['Duration']:
            if f.get('Target', '').strip() == 'Self':
                return None      # 7723 "stun" on the wearer: a live quirk with no sense on our handler
            enemy()
            return 'Stun'
        if fnl == 'increase melee critical damage chance' and num('Value') and row['Duration']:
            row.update({'Value': num('Value'), 'Target': 'Self', 'Range': 0})
            return 'MeleeCritBuff'
        if fnl == 'water breathing':
            row.update({'Value': num('Value') or 100, 'Target': 'Self', 'Range': 0})
            return 'WaterBreathing'
        if fnl == 'cure poison':
            if f.get('Target', '').strip() == 'Group':
                row.update({'Target': 'Group', 'Range': int(num('Range')) or 1500})
            else:
                row.update({'Target': 'Self', 'Range': 0})
            return 'CurePoison'
        if fnl.startswith('cure nearsight'):
            row.update({'Target': 'Realm', 'Range': int(num('Range')) or 2000})
            return 'CureNearsight'      # the silence half has no cure handler
        if fnl == 'heal hits over time':
            m = found(r'regenerate (\d+) health every ([\d.]+) sec')
            if not m or not row['Duration']:
                return None
            # Frequency in tenths of a second, as the DoT rule ("every 1.999 sec" -> 20)
            row.update({'Value': float(m.group(1)), 'Frequency': int(round(float(m.group(2)) * 10)), 'Target': 'Self', 'Range': 0})
            return 'HealOverTime'
        if fnl == 'effectiveness debuff':
            m = found(r'effectiveness is reduced by (\d+)%')
            if not m:
                return None
            enemy()
            row['Value'] = float(m.group(1))
            return 'EffectivenessDebuff'
        if fnl == 'bolt':
            m = found(r'for ([\d.]+) (\w+) damage')
            if not m:
                return None
            enemy()
            row.update({'Damage': float(m.group(1)), 'DamageType': dtype(m.group(2)), 'Radius': 0})
            return 'Bolt'
        if fnl == 'damage/speed decrease':
            m = found(r'slowed by (\d+)%\. Does ([\d.]+) (\w+) damage')
            if not m:
                return None
            enemy()
            row.update({'Value': float(m.group(1)), 'Damage': float(m.group(2)), 'DamageType': dtype(m.group(3)),
                        'Radius': int(num('Radius'))})
            return 'DamageSpeedDecrease'
        if fnl == 'increase fumble chance':
            m = found(r'fumble chance by (\d+)%')
            if not m:
                return None
            enemy()
            dur(10)
            row['Value'] = float(m.group(1))
            return 'FumbleChanceDebuff'
        if fnl == 'power transfer':
            m = found(r'Transfers (\d+) power')
            if not m:
                return None
            row.update({'Value': float(m.group(1)), 'Target': 'Realm', 'Range': int(num('Range')) or 1500})
            return 'PowerTransfer'
        if fnl == 'skill buff' and f.get('Skill raised', '').strip() == 'Critical Strike':
            row.update({'Value': num('Bonus') or 10, 'Target': 'Self', 'Range': 0,
                        'Message1': 'Your critical strike skill improves!', 'Message2': '{0} looks more skilled.',
                        'Message3': 'Your critical strike skill returns to normal.', 'Message4': "{0}'s skill returns to normal."})
            row['_params'] = [('BuffProperty', herald_items.SKILL['Critical Strike'])]
            return 'SpecSkillBuff'
        if f.get('Effect') == 'Disarmed' and row['Duration']:
            enemy()
            row['Range'] = int(num('Range')) or 250
            return 'Disarm'
        if fnl == 'shield/damage return' and num('Value') and row['Duration']:
            row.update({'Value': num('Value'), 'Target': 'Self', 'Range': 0})
            return 'DamageReflection'    # 810341 Shield/Damage Return
        m = found(r'Reduces (?:all )?damage taken by (\d+)% for (\d+) seconds')
        if m:
            row.update({'Value': float(m.group(1)), 'Duration': int(m.group(2)), 'Target': 'Self', 'Range': 0})
            return 'DamageReduction'
        if found(r'Resets your quick cast timer'):
            row.update({'Target': 'Self', 'Range': 0, 'Duration': 0})
            return 'ResetQuickcast'
        if fnl == 'speed decrease' and num('Value') and row['Duration']:
            # 7691 Frozen Bulwark: the live delve roots the wearer (99%, 1 s, Self); built as written
            row.update({'Value': num('Value'), 'Target': 'Self', 'Range': 0})
            return 'SpeedDecrease'
        if fnl == 'speed enhancement' and num('Value') and row['Duration']:
            row.update({'Value': 100 + num('Value') if num('Value') < 100 else num('Value'), 'Target': 'Self', 'Range': 0})
            return 'SpeedEnhancement'
        if found(r'All disease effects are removed'):
            row.update({'Target': 'Self', 'Range': 0, 'Duration': 0})
            return 'CureDisease'
        m = found(r'speed is increased to (\d+)% of normal')
        if m and row['Duration']:
            row.update({'Value': float(m.group(1)), 'Target': 'Self', 'Range': 0})
            return 'SpeedEnhancement'
        if fnl == 'summon elemental' and row['Duration'] and self.spells.get(805887, {}).get('Type') == 'SummonElemental':
            # SummonElemental (CommonAstralSpells.cs) summons NpcTemplate LifeDrainReturn. Live gives range, duration and
            # cast time only; the elemental itself is the world's 805887 Loyal Elemental template (12837).
            enemy()
            row['LifeDrainReturn'] = self.spells[805887]['LifeDrainReturn']
            self.estimated[self.sid] = f"elemental = NpcTemplate {row['LifeDrainReturn']} from 805887 (live names no template)"
            return 'SummonElemental'
        if fnl == 'defensive proc' and f.get('_sub', {}).get('Function', '').lower() == 'disease':
            sf = f['_sub']
            snum = lambda k: float(re.match(r'[\d.]+', sf[k]).group(0)) if k in sf and re.match(r'[\d.]+', sf[k]) else 0
            chance = float(found(r'with a (\d+)% chance').group(1)) if found(r'with a (\d+)% chance') else 10
            row.update({'Frequency': int(chance * 100), 'Range': 0})
            if f.get('Target', '').strip() == 'Group':
                row.update({'Target': 'Group', 'Range': int(num('Range')) or 1500})
            else:
                row['Target'] = 'Self'
            row['_subs'] = [('Disease', {'Duration': self.seconds(sf.get('Duration', '')), 'CastTime': 0.0, 'Target': 'Enemy',
                                         'Range': int(snum('Range')) or 350, 'DamageType': dtype(sf.get('Damage'))})]
            row['_proc'] = True
            return 'DefensiveProc'
        if found(r'cause[s]? the enemy to fumble their attacks while increasing your chance to hit'):
            # 12933-12935 Confound: no numbers on any live source; the world's own row of the same function (811075:
            # fumble 5% for 15 s, range 150) is copied. The to-hit half is left out.
            src = self.spells.get(811075)
            if not src:
                return None
            row.update({'Value': src['Value'], 'Duration': src['Duration'], 'Target': 'Enemy', 'Range': src['Range']})
            self.estimated[self.sid] = 'numbers copied from 811075 (same live function, no numbers on live sources)'
            return 'FumbleChanceDebuff'
        return None


def main(db_path, ref_path, zip_path, out_dir, *extra):
    con = sqlite3.connect(f'file:{db_path}?mode=ro', uri=True)
    con.row_factory = sqlite3.Row
    ref = sqlite3.connect(f'file:{ref_path}?mode=ro', uri=True)
    spells = {r['SpellID']: dict(r) for r in con.execute('SELECT * FROM Spell')}
    spell_ids_text = {r['Spell_ID'] for r in spells.values()}
    line_x = {r[0] for r in con.execute("SELECT SpellID FROM LineXSpell WHERE LineName = 'Item Effects'")}
    custom = {(r[0], r[1]) for r in con.execute("SELECT SpellID, Value FROM SpellXCustomValues WHERE KeyName = 'MultipleSubSpells'")}
    params = {(r[0], r[1]) for r in con.execute("SELECT SpellID, KeyName FROM SpellXCustomValues WHERE KeyName <> 'MultipleSubSpells'")}
    next_param = (con.execute('SELECT max(CustomParamID) FROM SpellXCustomValues').fetchone()[0] or 0) + 1
    client = {int(r[0]): (r[1], r[2]) for r in ref.execute('SELECT ID, Name, Icon FROM src_client_spells') if str(r[0]).strip().isdigit()}
    client_by_name = collections.defaultdict(list)
    for cid, (name, _) in client.items():
        client_by_name[(name or '').strip().lower()].append(cid)

    # ---- live sources ----
    herald_item = {}
    by_pos = {}
    for iid, name, realm, cat, art, ab in ref.execute('SELECT id, name, realm, category, artifact, abilities FROM src_herald_items'):
        herald_item[iid] = (name, realm, cat, art)
        for k, a in enumerate(json.loads(ab or '[]')):
            by_pos[(iid, k)] = a
    gg, gg_names = {}, collections.defaultdict(collections.Counter)
    for iid, o, name, kind, d in ref.execute('SELECT item_id, ordinal, name, kind, description FROM src_gg_abilities'):
        a = by_pos.get((iid, o))
        if a:
            gg_names[a['spell']][name] += 1
            if d and (a['spell'] not in gg or len(d) > len(gg[a['spell']]['description'])):
                gg[a['spell']] = {'name': name, 'kind': kind, 'description': d}
    buddy, buddy_items = collections.defaultdict(list), collections.defaultdict(set)
    for iid, sid, t, m in ref.execute('SELECT item_id, spell_id, spell_text, magic_type FROM src_buddy_abilities'):
        if str(sid or '').isdigit():
            buddy_items[int(sid)].add((iid, m))
            if t and t not in buddy[int(sid)]:
                buddy[int(sid)].append(t)

    h = LiveHerald(zip_path, list(extra), spells, gg, buddy)
    holders = collections.defaultdict(list)
    for i in h.items:
        for a in i.get('abilities') or []:
            holders[a['spell']].append({'live_item': i['id'], 'name': i['name'], 'realm': i.get('realm'), 'artifact': bool(i.get('artifact')),
                                        'magic_type': MT.get(a.get('magic_type'), a.get('magic_type')), 'position': a.get('position', 1)})
    for sid, its in buddy_items.items():
        known = {x['live_item'] for x in holders[sid]}
        for iid, m in its:
            if iid not in known:
                nm = herald_item.get(iid, ('?',))[0]
                holders[sid].append({'live_item': iid, 'name': nm, 'realm': None, 'artifact': False, 'magic_type': m, 'position': None,
                                     'source': 'buddy'})
    live_ids = sorted(holders)

    world_refs = collections.defaultdict(list)
    for r in con.execute(f'SELECT Id_nb, Name, {", ".join(ITEM_COLS)} FROM ItemTemplate'):
        for col in ITEM_COLS:
            if r[col]:
                world_refs[r[col]].append((r['Id_nb'], r['Name'], col))

    edits, report = [], collections.defaultdict(list)

    def valid_pair(typ):
        pairs = collections.Counter((s['Icon'], s['ClientEffect']) for s in spells.values()
                                    if s['Type'] == typ and s['Icon'] in client and s['ClientEffect'] in client)
        return pairs.most_common(1)[0][0] if pairs else None

    def art_fix(row, is_new, name_hint=None):
        """Icon and ClientEffect must be client spells.csv ids. Returns the columns to set."""
        out = {}
        if is_new and name_hint:
            hit = client_by_name.get(name_hint.strip().lower(), [])
            if len(hit) == 1:
                out.update({'Icon': hit[0], 'ClientEffect': hit[0]})
                return out
        # 0 = no icon / no visual (instant procs): the client draws nothing, which is what live does for them
        icon_ok = not row.get('Icon') or row.get('Icon') in client
        eff_ok = not row.get('ClientEffect') or row.get('ClientEffect') in client
        if icon_ok and eff_ok:
            return out
        pair = valid_pair(row['Type'])
        if not pair:
            return None
        if not icon_ok:
            out['Icon'] = pair[0]
        if not eff_ok:
            out['ClientEffect'] = pair[1]
        return out

    def live_name(sid, fallback):
        c = gg_names.get(sid)
        return c.most_common(1)[0][0] if c else fallback

    def add_row(row):
        nonlocal next_param
        sid = row['SpellID']
        if row['Spell_ID'] in spell_ids_text:
            row['Spell_ID'] = f'dr-live-item-{sid}'
        spell_ids_text.add(row['Spell_ID'])
        edits.append({'table': 'Spell', 'insert': row})
        spells[sid] = row
        if sid not in line_x:
            edits.append({'table': 'LineXSpell', 'insert': {'LineXSpell_ID': uid('lxs', sid), 'LineName': 'Item Effects',
                                                             'SpellID': sid, 'Level': 1}})
            line_x.add(sid)

    status = {}
    for sid in live_ids:
        ours = 800000 + sid
        new, why = h.build_spell(sid)
        f, desc = h.parse_spell(sid)
        fn = f.get('Function', '').lower()
        if new is not None:
            # corrections to the shared Herald rules, from the live delve
            if fn == 'shield' and new['Type'] == 'BaseArmorFactorBuff':
                new['Type'], new['Damage'] = AF_TYPE, 0.0
            if new['Type'] == 'AblativeArmor':
                t = ' '.join((desc, f.get('_text', ''), *buddy.get(sid, [])))
                if 'physical and magical' in t:
                    new['Type'] = 'BothAblativeArmor'
                elif re.search(r'absorbs \d+% of the magical damage', t):
                    new['Type'] = 'MagicAblativeArmor'
            if fn == 'boon of kings' and 'Bonus' in f and re.match(r'\d', f['Bonus']):
                new['Value'] = -float(re.match(r'[\d.]+', f['Bonus']).group(0))     # the item delve, not the generic text
            if fn == 'endurance heal' and '%' in f.get('Value', ''):
                new['Value'] = -abs(new['Value'])
            radius = re.match(r'\d+', f.get('Radius', ''))
            if radius and not new.get('Radius') and new['Type'] not in ('Bolt',):
                new['Radius'] = int(radius.group(0))
            if not new.get('DamageType') and new['Type'] in DAMAGE_TYPES:
                # "Damage: Spirit" after "Damage: 33" (the parser keeps the first key), or "... Essence damage"
                t = ' '.join((f.get('_text', ''), desc, *buddy.get(sid, [])))
                m = re.search(r'Damage: (Body|Cold|Energy|Heat|Matter|Spirit|Essence)\b', gg.get(sid, {}).get('description', '') + ' ' + t) \
                    or re.search(r'(Body|Cold|Energy|Heat|Matter|Spirit|Essence) (?:damage|to the target)', t)
                if m:
                    new['DamageType'] = DT[m.group(1)]
            if f.get('Target', '').strip() == 'Point-Blank Area' and new['Target'] == 'Enemy':
                new['Range'] = 0
        if ours not in spells:
            if new is None:
                status[ours] = {'status': 'not built', 'why': why}
                report['not built'].append((ours, live_name(sid, ''), why, len(holders[sid]),
                                            all(x['artifact'] for x in holders[sid])))
                continue
            new['Name'] = live_name(sid, new['Name'])
            new['Spell_ID'] = f'dr-live-item-{ours}'
            fix = art_fix(new, True, new['Name'])
            if fix is None:
                report['no valid client art for type'].append((ours, new['Type']))
            else:
                new.update(fix)
            subs = h.extra_rows.get(ours, {})
            add_row(new)
            for sub in subs.get('spells', []):
                if sub['SpellID'] not in spells:
                    sub = dict(sub, PackageID=PKG)
                    sub.update(art_fix(sub, False) or {})
                    add_row(sub)
            for sub_id in subs.get('custom', []):
                if (ours, str(sub_id)) not in custom:
                    edits.append({'table': 'SpellXCustomValues', 'insert': {'CustomParamID': next_param, 'SpellID': ours,
                                                                             'KeyName': 'MultipleSubSpells', 'Value': str(sub_id)}})
                    custom.add((ours, str(sub_id)))
                    next_param += 1
            for key, value in subs.get('params', []):
                if (ours, key) not in params:
                    edits.append({'table': 'SpellXCustomValues', 'insert': {'CustomParamID': next_param, 'SpellID': ours,
                                                                             'KeyName': key, 'Value': str(value)}})
                    params.add((ours, key))
                    next_param += 1
            status[ours] = {'status': 'created', 'type': new['Type']}
            if sid in h.estimated:
                status[ours]['estimated'] = h.estimated[sid]
            report['created'].append((ours, new['Name'], new['Type'], new.get('Value'), new.get('Damage'), new.get('Duration'),
                                      (new['Description'] or '')[:90]))
            continue
        old = spells[ours]
        if new is None:
            status[ours] = {'status': 'exists, no live rule to check', 'type': old['Type']}
            report['exists, not checkable'].append((ours, old['Name'], old['Type'], why))
            continue
        diff = {k: (old.get(k), new.get(k)) for k in COMPARE if (old.get(k) or 0) != (new.get(k) or 0)}
        fix = {}
        af_family = {'BaseArmorFactorBuff', AF_TYPE, 'AblativeArmor'}
        abl_family = {'AblativeArmor', 'MagicAblativeArmor', 'BothAblativeArmor'}
        if 'Type' in diff and ((fn == 'shield' and old['Type'] in af_family) or (old['Type'] in abl_family and new['Type'] in abl_family)):
            fix['Type'] = new['Type']
            if fn == 'shield':
                fix['Damage'] = 0.0
        if 'CastTime' in diff and 'Casting time' in f:
            fix['CastTime'] = new['CastTime']
        if 'Radius' in diff and not old.get('Radius') and new.get('Radius'):
            fix['Radius'] = new['Radius']
        if 'DamageType' in diff and not old.get('DamageType') and new.get('DamageType') and old['Type'] in DAMAGE_TYPES:
            fix['DamageType'] = new['DamageType']     # 0 = Natural (unresisted); the live delve names the element
        if old['Type'] == new['Type'] == 'OmniLifedrain':
            # live: "health (20%), power (20%) and endurance (20%)"; the handler reads health = LifeDrainReturn %, power /
            # endurance = ResurrectMana / ResurrectHealth % of that. The old rows returned 100% health and nothing else.
            want = {k: new.get(k) for k in ('LifeDrainReturn', 'ResurrectMana', 'ResurrectHealth')}
            if any((old.get(k) or 0) != (v or 0) for k, v in want.items()):
                fix.update(want)
        rest = {k: v for k, v in diff.items() if k not in fix}
        if fix:
            edits.append({'table': 'Spell', 'where': {'SpellID': ours}, 'set': fix})
            report['fixed'].append((ours, old['Name'], old['PackageID'], {k: (old.get(k), v) for k, v in fix.items()}))
            status[ours] = {'status': 'fixed', 'type': fix.get('Type', old['Type']), 'set': fix}
        else:
            status[ours] = {'status': 'exists, matches' if not rest else 'exists, differs (reported)', 'type': old['Type']}
        if rest:
            report['differs, not changed'].append((ours, old['Name'], old['PackageID'], rest))

    # ---- alchemy draughts for the "other" agent's recipe products (other/spells-needed.json) ----
    # Potions have no live spell id; the world's convention is SpellID = the client spells.csv effect id (Elixir of
    # Strength 8090 ...), and the client names 8108-8116 "Draught of ...". Each copies the matching Elixir row
    # (EffectGroup, cast time, 1200 s) with the patch-note value; the three combined draughts are the first part
    # plus MultipleSubSpells of the others. Celerity: 1.12x notes "15% Celerity buff for 10 minutes".
    draughts = [(8111, 'Draught of Strength', 8090, 38), (8112, 'Draught of Fortitude', 8091, 38),
                (8113, 'Draught of Dexterity', 8092, 38), (8114, 'Draught of Enlightenment', 8093, 50),
                (8115, 'Draught of Might', 8094, 57), (8116, 'Draught of Deftness', 8095, 57)]
    combos = [(8108, 'Draught of Courage', [8111, 8112, 8113]), (8109, 'Draught of Superior Courage', [8114, 8115, 8116]),
              (8110, 'Draught of Heroism', [8111, 8112, 8113, 8114, 8115, 8116])]

    def add_potion(sid, name, base, set_):
        nonlocal next_param
        if sid in spells:
            report['potions'].append((sid, name, 'exists, left as it is'))
            return False
        row = {k: v for k, v in spells[base].items() if k != 'LastTimeRowUpdated'}
        row.update({'SpellID': sid, 'Name': name, 'ClientEffect': sid, 'Icon': sid, 'PackageID': PKG,
                    'Spell_ID': f'dr-live-potion-{sid}', 'TooltipId': 0, 'LastTimeRowUpdated': f'{DATE} 00:00:00'}, **set_)
        if row['ClientEffect'] not in client:
            row['ClientEffect'] = spells[base]['ClientEffect']
        if row['Icon'] not in client:
            row['Icon'] = spells[base]['Icon']
        add_row(row)
        if (sid, 'Potions') not in potion_lines:
            edits.append({'table': 'LineXSpell', 'insert': {'LineXSpell_ID': uid('lxs-potions', sid), 'LineName': 'Potions',
                                                             'SpellID': sid, 'Level': 1}})
        status[sid] = {'status': 'created', 'type': row['Type']}
        report['potions'].append((sid, name, row['Type'], row['Value'], row['Duration']))
        return True

    potion_lines = {(r[0], r[1]) for r in con.execute("SELECT SpellID, LineName FROM LineXSpell WHERE LineName = 'Potions'")}
    for sid, name, base, value in draughts:
        add_potion(sid, name, base, {'Value': float(value), 'Description': f"{spells[base]['Description'] or ''}".replace(
            str(int(spells[base]['Value'])), str(value)) or name})
    for sid, name, parts in combos:
        first = spells[parts[0]]
        if add_potion(sid, name, parts[0], {'Description': name + ': ' + ', '.join(spells[p]['Name'] for p in parts) + '.',
                                            'EffectGroup': first['EffectGroup'], 'ClientEffect': sid, 'Icon': sid}):
            for p in parts[1:]:
                edits.append({'table': 'SpellXCustomValues', 'insert': {'CustomParamID': next_param, 'SpellID': sid,
                                                                         'KeyName': 'MultipleSubSpells', 'Value': str(p)}})
                next_param += 1
    add_potion(870005, 'Draught of Celerity', 8090, {'Type': 'CombatSpeedBuff', 'Value': 15.0, 'Duration': 600, 'EffectGroup': 0,
                                                     'ClientEffect': 8071, 'Icon': 8071,
                                                     'Description': 'Increases your attack speed by 15% for 10 minutes.'})
    for sid, name, why in [(870001, 'Draught of Supremacy', 'no numbers on any source (patch notes name it only)'),
                           (870002, 'Draught of Omni-Healing', 'no numbers on any source'),
                           (870003, 'Draught of Omni-Regen', 'no numbers on any source'),
                           (870004, 'Draught of Tenacity', 'no numbers on any source'),
                           (870006, 'Draught of Restoration', 'cure resurrection sickness: no handler (YouthIllness has none)')]:
        status[sid] = {'status': 'not built', 'why': why}
        report['potions'].append((sid, name, 'not built: ' + why))

    # ---- client art of every spell an item uses, plus the 800000+ item range ----
    used = {sid for sid in world_refs if sid in spells} | {s for s in spells if 800000 <= s < 900000}
    for e in edits:
        if e['table'] == 'Spell' and 'insert' in e:
            used.discard(e['insert']['SpellID'])
    for sid in sorted(used):
        s = spells[sid]
        fix = art_fix(s, False)
        if fix is None:
            report['invalid art, no fix'].append((sid, s['Name'], s['Type'], s['Icon'], s['ClientEffect']))
        elif fix:
            pending = next((e for e in edits if e['table'] == 'Spell' and e.get('where') == {'SpellID': sid}), None)
            if pending:
                pending['set'].update(fix)
            else:
                edits.append({'table': 'Spell', 'where': {'SpellID': sid}, 'set': fix})
            report['art fixed'].append((sid, s['Name'], s['Type'], {k: (s[k], v) for k, v in fix.items()}, len(world_refs.get(sid, []))))

    # ---- dangling item references ----
    eod = {r[0]: r for r in ref.execute('SELECT CAST(SpellID AS INT), Name, Type FROM src_eodb_Spell')}
    dol = {r[0]: r for r in ref.execute('SELECT CAST(SpellID AS INT), Name, Type FROM src_dolpub_spell')}
    for sid, its in sorted(world_refs.items()):
        if sid not in spells:
            live = (sid - 800000) in holders if sid >= 800000 else False
            report['dangling'].append({'spell': sid, 'items': its[:20], 'item_count': len(its), 'made by this pass': live,
                                       'eod db-public': eod.get(sid), 'dolpubdb': dol.get(sid)})

    # ---- outputs ----
    needed = {}
    for sid in live_ids:
        ours = 800000 + sid
        hs = holders[sid]
        needed[str(ours)] = {'live_spell': sid, 'name': live_name(sid, spells.get(ours, {}).get('Name', '')),
                             'artifact_only': all(x['artifact'] for x in hs), 'uses': dict(collections.Counter(x['magic_type'] for x in hs)),
                             **status.get(ours, {}), 'live_items': [[x['live_item'], x['name'], x['realm'], x['magic_type']] for x in hs],
                             'world_items': [[i, n, c] for i, n, c in world_refs.get(ours, [])]}
    for sid in [8108, 8109, 8110, 8111, 8112, 8113, 8114, 8115, 8116, 870001, 870002, 870003, 870004, 870005, 870006]:
        needed[str(sid)] = {'live_spell': None, 'name': next((p[1] for p in report['potions'] if p[0] == sid), ''),
                            'potion': 'alchemy draught for the other agent (no live spell id)', **status.get(sid, {}),
                            'world_items': [[i, n, c] for i, n, c in world_refs.get(sid, [])]}
    os.makedirs(out_dir, exist_ok=True)
    json.dump(edits, open(os.path.join(out_dir, 'spells.edits.json'), 'w', encoding='utf-8'), indent=1)
    json.dump(needed, open(os.path.join(out_dir, 'needed-by-items.json'), 'w', encoding='utf-8'), indent=1)
    json.dump(report, open(os.path.join(out_dir, 'report.json'), 'w', encoding='utf-8'), indent=1, default=str)
    st = collections.Counter(v.get('status') for v in needed.values())
    summary = {'live spells used by items': len(live_ids), 'by status': st,
               'not built, non-artifact': sum(1 for r in report['not built'] if not r[4]),
               'not built, artifact only': sum(1 for r in report['not built'] if r[4]),
               'created': len(report['created']), 'fixed': len(report['fixed']), 'art fixed': len(report['art fixed']),
               'invalid art, no fix': len(report['invalid art, no fix']), 'differs, not changed': len(report['differs, not changed']),
               'dangling item references': len(report['dangling']),
               'estimated': {800000 + k: v for k, v in h.estimated.items() if status.get(800000 + k, {}).get('status') == 'created'},
               'edits': len(edits), 'by table': collections.Counter(e['table'] for e in edits)}
    json.dump(summary, open(os.path.join(out_dir, 'summary.json'), 'w', encoding='utf-8'), indent=1, default=str)
    print(json.dumps(summary, indent=1, default=str))


if __name__ == '__main__':
    main(*sys.argv[1:])
