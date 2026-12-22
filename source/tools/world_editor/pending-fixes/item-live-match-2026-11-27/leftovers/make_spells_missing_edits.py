r"""Leftover 1: item spells that were never built, and the `lvgg` / `lvbd` imports made without their abilities.

Part A. Live item spells with no 800000 + id Spell row (the first patch skipped 32 item fixes for this).
  Every such spell the audit names is listed with its live delve. One has both live numbers and a handler that does
  something in the installed server and is built here:
    809638 "Swarm of Insects" (offensive proc): "The target's combat effectiveness is reduced by 25%", 10 s, range 2500.
      Type VampiirEffectivenessDeBuff. (EffectivenessDebuff, the Banelord shout handler, keeps its work in the legacy
      OnEffectStart and gets a plain ECS effect, so it shows an icon and does nothing; the Vampiir handler goes through
      LegacySpellECSEffect and scales GamePlayer.Effectiveness. It affects players and player-class bots only.)
  The others have no numbers on any live source or no working handler; see NOT_BUILT.

Part B. `lvgg` (DAoC.gg-only) and `lvbd` (Buddy-only) rows have no live spell ids. DAoC.gg gives the item's full delve;
  a spell id is taken only when that delve block (every line: function, numbers, target, duration, and the trigger
  line) is identical to the block of exactly one live spell id across the 22,903 official Herald records, and that
  spell has a Spell row. Buddy-only records carry no delve at all, so `lvbd` rows are only listed.
  A use ability with no "Charges / Max" lines is unlimited on live: Charges -1 / MaxCharges -1 with live's reuse timer.

    python -I make_spells_missing_edits.py      -> spells-missing.edits.json, spells-missing.report.json
"""
import collections
import os
import re
import sys
import uuid

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from common import SPELL_COLS, Live, is_custom, merged, pairs, world, write  # noqa: E402

PKG = 'DR item leftovers 2026-11-28'
DATE = '2026-11-28 00:00:00'
NS = uuid.UUID('9b0d3c55-6f1e-4c8a-a2b4-1f7e5d2c9a13')

NOT_BUILT = {
    1: 'Path of Earth (Lady Elisha\'s Vessel): live prints only "Target: Self, Casting time 2.0 sec". No effect to build',
    1985: 'Pendragon\'s Gift: "Reward Bonus" (+3% coin) with haste and stat buffs. No reward-bonus handler',
    3427: 'debuff-resist chance (Bountycraft jerkins: custom rows, not touched here)',
    3430: 'Weariness: -35 to every stat and +5% melee vulnerability for 20 s. No handler does both; no all-stat flat debuff type',
    4014: 'summon turret (Bountycraft vests: custom rows)',
    7670: 'Underhill pet buff (Bountycraft: custom rows)',
    7673: '100% melee reflect with no duration (Bountycraft: custom rows)',
    7682: 'remove stat debuffs (Bountycraft: custom rows)',
    7700: 'speed with no duration (Bountycraft: custom rows)',
    7701: 'melee damage with no duration (Bountycraft: custom rows)',
    7704: 'damage reduction with no duration (Bountycraft: custom rows)',
    7707: 'resist enhancement with no type (Bountycraft: custom rows)',
    8969: 'pet damage (Bountycraft: custom rows)',
    10534: 'speed enhancement with no value (Bountycraft locket: custom row)',
    11441: 'resurrection-sickness cure, no handler (Bountycraft locket: custom row)',
    13604: 'Illusion (Bountycraft caps: custom rows)',
    13606: 'Illusion (Bountycraft mantles: custom rows)',
    7711: 'Arcane Leadership aura (Bountycraft vests: custom rows)',
    7717: 'Illusion (Bountycraft vests: custom rows)',
    7721: 'effective-level debuff (Bountycraft vests: custom rows)',
    7723: 'self "stun" (Bountycraft vests: custom rows)',
    7876: 'Bravado: +25% RP / BP "Reward Bonus" for 60 min. No reward-bonus handler',
    8558: 'Cost Reduction (Bountycraft staff: custom row)',
    8770: 'Protection of the Stars: live text only ("calls down the protection of the stars"), no numbers',
    9568: 'Soul Healing: a worn heal over time (live magic type 4). The item table has no column for a worn spell, and '
          'ProcSpellID1 (the audit\'s fix) would make it a reactive proc instead',
    9609: 'Soothing Wisp: "A soothing wisp will be summoned to follow and heal": no numbers, no pet template',
    9611: 'Dispel Enhancements: "removes shields and stat buffs off of enemy targets": no strength, range or radius',
    9653: 'Celestial Toll: Str/Con/Dex/Qui 60 moved from target to wearer for 30 s. The DexStrConQuiTap handler exists but '
          'keeps its work in the legacy OnEffectStart and gets a plain ECS effect (icon only). Needs code first',
    9722: 'Enter the Storm: lightning storm, live text only, no numbers',
    10577: 'Great Crescendo (Tournament Ring): speed enhancement, 9 s, no value printed',
    10672: 'Curse of the Soul Stone: "pierce enemy defenses in PvE" (Darkspire), text only',
    12833: 'The Blood Stone omni heal (Bountycraft gauntlets: custom rows), no percent on any source',
    13605: 'Illusion (Bountycraft steeples: custom rows)',
    13631: 'Honor of the Realm: +10% RP / BP "Reward Bonus". No reward-bonus handler',
    13780: 'Mordant Strike: "Armor wither", 20 s, range 500, no amount. The ArmorReducingEffectiveness handler exists '
           '(AF + absorb debuff by Value) but live gives no value to put in it',
}


def uid(*parts):
    return str(uuid.uuid5(NS, '|'.join(str(p) for p in parts)))


def main():
    con, live, records = world(), Live(), merged()
    rows = {r['Id_nb'].lower(): r for r in con.execute('select * from ItemTemplate')}
    spells = {r['SpellID']: dict(r) for r in con.execute('select * from Spell')}
    lined = {r[0] for r in con.execute("select SpellID from LineXSpell where LineName = 'Item Effects'")}
    artifacts = {r[0].lower() for r in con.execute('select ItemID from ArtifactXItem')}
    edits, report = [], {}

    # ------------------------------------------------------------------ Part A
    built = {}
    if 809638 not in spells:
        donor = spells[69042]          # a VampiirEffectivenessDeBuff row, for the client effect and icon only
        holder = next(i for i in live.h.items if any(a['spell'] == 9638 for a in i.get('abilities') or []))
        block = live.h.ability_block(holder, 9638)
        text = live.h.META['abilities']['spell']['9638']
        assert 'Function: Effectiveness debuff' in block and 'Range: 2500' in block and 'Duration: 10 sec' in block
        assert "combat effectiveness is reduced by 25%" in text
        row = {k: v for k, v in donor.items() if k != 'LastTimeRowUpdated'}
        row.update({'SpellID': 809638, 'Name': 'Swarm of Insects', 'Description': text, 'Target': 'Enemy', 'Range': 2500,
                    'Power': 0, 'CastTime': 0.0, 'Damage': 0.0, 'DamageType': 12, 'Duration': 10, 'Frequency': 0, 'Pulse': 0,
                    'PulsePower': 0, 'RecastDelay': 0, 'Value': 25.0, 'Uninterruptible': 0, 'SharedTimerGroup': 0,
                    'Message1': 'Your combat effectiveness is reduced!', 'Message2': '', 'Message3': 'Your combat effectiveness returns to normal.',
                    'Message4': '', 'PackageID': PKG, 'TooltipId': 0, 'Spell_ID': 'dr-live-item-809638',
                    'LastTimeRowUpdated': DATE})
        edits.append({'table': 'Spell', 'insert': row})
        edits.append({'table': 'LineXSpell', 'insert': {'LineXSpell_ID': uid('lxs', 809638), 'LineName': 'Item Effects',
                                                         'SpellID': 809638, 'Level': 1}})
        spells[809638] = row
        lined.add(809638)
        built[809638] = {'row': row, 'live_delve': block, 'live_text': text}

    # item columns that want a spell with no row (official records, through herald_items.ability_set)
    item_sets = collections.defaultdict(dict)      # Id_nb -> {column: value}
    part_a, waiting = [], collections.defaultdict(list)
    for key, lives in sorted(pairs(con, records).items()):
        row = rows[key]
        official = [live.items[i] for i in lives if i in live.items]
        if not official or len(official) != len(lives):
            continue
        want = {tuple(sorted(live.h.ability_set(i)[0].items())) for i in official}
        if len(want) != 1:
            continue
        want = dict(want.pop())
        for col in SPELL_COLS:
            sid = want[col]
            if not sid or row[col] == sid:
                continue
            info = {'Id_nb': row['Id_nb'], 'name': row['Name'], 'package': row['PackageID'], 'column': col, 'ours': row[col],
                    'live_spell': sid - 800000, 'live': sorted(lives), 'matched_by': sorted(set(lives.values()))}
            if sid in built:
                if row[col] or key in artifacts or is_custom(row) or row['PackageID'] == 'DR_ChampionWeapons':
                    info['why'] = 'row has another spell there, or is custom'
                    waiting[sid - 800000].append(info)
                elif any('closest' in h for h in lives.values()):
                    info['why'] = 'matched to the closest of several live versions'
                    waiting[sid - 800000].append(info)
                else:
                    item_sets[row['Id_nb']][col] = sid
                    part_a.append(info)
            elif sid not in spells:
                waiting[sid - 800000].append(info)
    report['A_built'] = built
    report['A_item_columns_set'] = part_a
    report['A_not_built'] = {str(s): {'why': NOT_BUILT.get(s, 'not looked at'), 'rows_waiting': v}
                             for s, v in sorted(waiting.items()) if 800000 + s not in built}
    report['A_built_but_row_left'] = {str(s): v for s, v in waiting.items() if 800000 + s in built}

    # ------------------------------------------------------------------ Part B
    index = collections.defaultdict(set)           # (trigger, delve block text) -> live spell ids
    names = collections.defaultdict(set)           # live spell id -> DAoC.gg ability names
    for i, item in live.items.items():
        ab = item.get('abilities') or []
        blocks = live.blocks(item.get('delve_text') or '')
        for b in blocks:
            same = [a for a in ab if a.get('position', 1) == b['position']]
            if len(same) == 1 and len([x for x in blocks if x['position'] == b['position']]) == 1 and b['lines']:
                index[(b['trigger'], '\n'.join(b['lines']))].add(same[0]['spell'])
        for k, a in enumerate(ab):
            g = live.gg_abilities.get(i, [])
            if k < len(g) and g[k]['name']:
                names[a['spell']].add(g[k]['name'])

    part_b, b_left = [], collections.defaultdict(list)
    for key, row in sorted(rows.items()):
        m = re.match(r'^lv(gg|bd)(\d+)$', key)
        if not m or key in artifacts:
            continue
        iid = int(m.group(2))
        if m.group(1) == 'bd':
            n = live.ref.execute('select count(*) from src_buddy_abilities where item_id = ?', (iid,)).fetchone()[0]
            missing = n - sum(1 for c in SPELL_COLS if row[c])
            if missing > 0:
                b_left['lvbd row: Buddy gives ability text only, no delve and no spell id'].append(
                    {'Id_nb': row['Id_nb'], 'name': row['Name'], 'live_abilities': n, 'ours': sum(1 for c in SPELL_COLS if row[c]),
                     'texts': [r[0] for r in live.ref.execute('select spell_text from src_buddy_abilities where item_id = ?', (iid,))]})
            continue
        delve = live.gg_delve.get(iid, '')
        gg_names = [a['name'] for a in live.gg_abilities.get(iid, [])]
        reuse = live.use_seconds(delve)
        for n, b in enumerate(live.blocks(delve)):
            info = {'Id_nb': row['Id_nb'], 'name': row['Name'], 'position': b['position'], 'trigger': b['trigger'],
                    'delve': ' | '.join(b['lines'])[:300]}
            if b['trigger'] not in ('use', 'proc', 'reactive'):
                if b['trigger'] == 'worn':
                    continue            # worn abilities are leftover 3
                b_left['delve block has no trigger line'].append(info)
                continue
            col = {('use', 1): 'SpellID', ('use', 2): 'SpellID1'}.get((b['trigger'], b['position'])) or \
                ('ProcSpellID' if b['position'] == 1 else 'ProcSpellID1')
            if row[col]:
                continue
            ids = index.get((b['trigger'], '\n'.join(b['lines'])), set())
            info['candidates'] = sorted(ids)
            if not ids:
                b_left['no official record has this delve block'].append(info)
            elif len(ids) > 1:
                b_left['the same delve block belongs to several live spell ids'].append(info)
            else:
                sid = next(iter(ids))
                name = gg_names[n] if n < len(gg_names) else None
                info.update({'live_spell': sid, 'gg_name': name, 'official_names': sorted(names.get(sid, []))})
                real_name = name and names.get(sid) and not re.search(r'\d', name) and len(name) < 40
                if real_name and name not in names[sid]:
                    b_left['delve block matches, but DAoC.gg names the ability differently'].append(info)
                elif 800000 + sid not in spells:
                    info['why'] = NOT_BUILT.get(sid, 'no Spell row')
                    b_left['live spell found, but it has no Spell row'].append(info)
                elif is_custom(row):
                    b_left['custom row'].append(info)
                elif b['trigger'] == 'use' and b['max'] is None and not reuse:
                    b_left['unlimited use with no reuse timer printed'].append(info)
                else:
                    change = {col: 800000 + sid}
                    if b['trigger'] == 'use':
                        n1 = '' if col == 'SpellID' else '1'
                        change['Charges' + n1] = change['MaxCharges' + n1] = b['max'] if b['max'] is not None else -1
                        if reuse and row['CanUseEvery'] != reuse:
                            change['CanUseEvery'] = reuse
                    item_sets[row['Id_nb']].update(change)
                    part_b.append(dict(info, set=change, spell_row=f"{spells[800000 + sid]['Name']} / {spells[800000 + sid]['Type']}"))
    report['B_item_columns_set'] = part_b
    report['B_left'] = {k: len(v) for k, v in b_left.items()}
    report['B_left_rows'] = b_left

    for id_nb, change in sorted(item_sets.items()):
        edits.append({'table': 'ItemTemplate', 'key': id_nb, 'set': change})
    for e in edits:                                   # every spell an edit points at must exist and be on the item line
        for col in SPELL_COLS:
            sid = e.get('set', {}).get(col)
            assert not sid or (sid in spells and sid in lined), (e, col)
    report = dict({'edits': len(edits), 'spell_rows_built': sorted(built), 'item_rows_changed': len(item_sets),
                   'item_rows_part_A': len({x['Id_nb'] for x in part_a}), 'item_rows_part_B': len({x['Id_nb'] for x in part_b})},
                  **report)
    write('spells-missing', edits, report)
    print({k: report[k] for k in ('edits', 'spell_rows_built', 'item_rows_changed', 'item_rows_part_A', 'item_rows_part_B', 'B_left')})
    for s, v in report['A_not_built'].items():
        print('  not built', s, len(v['rows_waiting']), 'rows -', v['why'][:80])


if __name__ == '__main__':
    main()
