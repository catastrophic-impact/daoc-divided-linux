#!/usr/bin/env python3
"""Refills the hashes and window edits in cgf_patch.py after a change to its code or to the layout below.

    regen.py <upstream client-patch.json> <1.130 client folder, set up or stock>

Reads only the stock files (the .orig copies where the folder is set up); writes nothing into the folder.
"""
import base64
import difflib
import hashlib
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE.parents[1] / "tui"))
import cgf_patch as c  # noqa: E402
import client_patch  # noqa: E402

if len(sys.argv) != 3:
    sys.exit(__doc__)
upstream, client = client_patch.load(sys.argv[1]), Path(sys.argv[2])
sha = lambda data: hashlib.sha256(data).hexdigest()


def stock_file(name):
    backup = client / (name + ".orig")
    return (backup if backup.is_file() else client / name).read_bytes()


stock = stock_file(c.XML)
assert sha(stock).startswith("fe5fa664"), "not the stock window layout"

t = stock.decode('latin-1'); nl = '\r\n' if '\r\n' in t else '\n'
def block(src, tag, marker):
    i = src.rindex('<'+tag+'>', 0, src.index(marker)); return i, src.index('</'+tag+'>', i) + len(tag) + 3
def box(src, cid): return block(src, 'CheckBoxDef', f'<ControlId>{cid}</ControlId>')
i,j = box(t, 1004); tank = t[i:j].replace('1004','1008').replace('>Healer<','>Tank<')
new = t
i,j = box(new, 1003); new = new[:i] + new[j:]                                  # the queue box
i,j = block(new, 'LabelDef', '<Data>Group Settings:</Data>'); new = new[:i] + new[j:]
new = new.replace('<Y>60</Y>', '<Y>15</Y>')                                   # Select your roles:
for old, to in [(80,55),(100,75),(120,95),(140,115)]:
    assert f'<Y>{old}</Y>' in new; new = new.replace(f'<Y>{old}</Y>', f'<Y>{to}</Y>')
i,j = box(new, 1004); new = new[:i] + tank.replace('<Y>80</Y>','<Y>35</Y>') + nl + nl + '        ' + new[i:]
# Top to bottom: Tank, Healer, Buffer (was Utility), Speed (new), Crowd Control, DPS.
def role_box(cid, label, y):
    global new
    i, j = box(new, cid)
    text = re.sub(r'<Y>\d+</Y>', f'<Y>{y}</Y>', new[i:j])
    new = new[:i] + re.sub(r'<Data>[^<]*</Data>', f'<Data>{label}</Data>', text) + new[j:]
role_box(1006, 'Buffer', 75)
role_box(1005, 'Crowd Control', 115)
role_box(1007, 'DPS', 135)
i, j = box(new, 1006)
speed = new[i:j].replace('1006', '1009').replace('>Buffer<', '>Speed<').replace('<Y>75</Y>', '<Y>95</Y>')
new = new[:j] + nl + nl + '        ' + speed + new[j:]
i,j = block(new, 'LabelDef', '<Data>Select your roles:</Data>')
status = new[i:j].replace('<Y>15</Y>','<Y>163</Y>').replace('<Width>150</Width>','<Width>170</Width>').replace('<Data>Select your roles:</Data>','<Data></Data>' + nl + '            <Adapter>cgf_status</Adapter>')
assert 'cgf_status' in status and '<Y>163</Y>' in status
k = new.index('<ButtonDef>'); new = new[:k] + status + nl + nl + '        ' + new[k:]
new = new.replace('<Label>SET</Label>','<Label>SEARCH</Label>').replace('<Label>CANCEL</Label>','<Label>STOP</Label>')
assert 'SEARCH' in new and 'STOP' in new and '1003' not in new
new = new.replace('<Width>200</Width>', '<Width>476</Width>')
# Room for the sixth box: the status line under DPS, Search and Stop under the status line.
assert new.count('<Height>200</Height>') == 2 and new.count('<Y>170</Y>') == 2
new = new.replace('<Height>200</Height>', '<Height>225</Height>').replace('<Y>170</Y>', '<Y>192</Y>')
i,j = block(new, 'LabelDef', '<Adapter>cgf_status</Adapter>'); label = new[i:j]
i,j = block(new, 'ButtonDef', '<ControlId>1001</ControlId>'); button = new[i:j]
rows = ''
def at(text, x, y): return re.sub(r'<Y>\d+</Y>', f'<Y>{y}</Y>', re.sub(r'<X>\d+</X>', f'<X>{x}</X>', text))
rows += at(label.replace('<Adapter>cgf_status</Adapter>','').replace('<Data></Data>','<Data>Group bots:</Data>'), 200, 15) + nl + '        '
for n in range(7):
    rows += at(label.replace('cgf_status', f'cgf_bot{n}').replace('<Width>170</Width>','<Width>205</Width>'), 200, 37 + 22*n) + nl + '        '
    rows += at(button.replace('1001', str(1010+n)).replace('<Label>STOP</Label>','<Label>CHANGE</Label>'), 408, 35 + 22*n) + nl + '        '
k = new.index('<ButtonDef>'); new = new[:k] + rows + new[k:]
assert new.count('CHANGE') == 7 and 'cgf_bot6' in new
out = new.encode('latin-1')


def diff(before, after):
    return [dict(At=i1, Remove=i2 - i1, Insert=base64.b64encode(after[j1:j2]).decode())
            for tag, i1, i2, j1, j2 in difflib.SequenceMatcher(None, before, after, autojunk=False).get_opcodes() if tag != "equal"]


edits = diff(stock, out)

# Group Search results: CONTACT -> MSG, INVITE beside it, the note line moves right.
results_stock = stock_file(c.RESULTS_XML)
assert sha(results_stock).startswith("9e60853f"), "not the stock results window"
t = results_stock.decode('latin-1'); nl = '\r\n' if '\r\n' in t else '\n'
i, j = block(t, 'ButtonDef', '<ControlId>1001</ControlId>'); contact = t[i:j]
assert '<Label>CONTACT</Label>' in contact and '<X>25</X>' in contact
invite = contact.replace('CONTACT', 'INVITE').replace('<X>25</X>', '<X>84</X>').replace('1001', str(c.INVITE_CONTROL))
new = t[:i] + contact.replace('CONTACT', 'MSG') + nl + invite + t[j:]
i, j = block(new, 'LabelDef', '<ControlId>1002</ControlId>'); note = new[i:j]
assert '<Width>365</Width>' in note and '<X>84</X>' in note
new = new[:i] + note.replace('<Width>365</Width>', '<Width>303</Width>').replace('<X>84</X>', '<X>146</X>') + new[j:]
results_out = new.encode('latin-1')

entry = next(e for e in upstream["Files"] if e["Path"] == c.DLL)
dll = bytearray(client_patch.apply_entry(stock_file(c.DLL), entry))
assert sha(dll) == c.UPSTREAM_DLL, "the upstream game.dll patch changed: check the hooks"
for at, before, after in c.dll_changes():
    assert before is None or dll[at:at + len(before)] == before, hex(at)
    assert at != c.SECTION_RAW + c.CAVE or not any(dll[at:c.SECTION_RAW + c.SECTION_END]), "the spare space is in use"
    assert at != c.INVITE_CAVE - 0x400000 or not any(dll[at:c.INVITE_CAVE_END - 0x400000]), "the .text tail is in use"
    dll[at:at + len(after)] = after

tool = HERE / "cgf_patch.py"
text = tool.read_text()
for name, value in (("OUTPUT_DLL", sha(dll)), ("XML_STOCK", sha(stock)), ("XML_OUTPUT", sha(out)),
                    ("RESULTS_STOCK", sha(results_stock)), ("RESULTS_OUTPUT", sha(results_out))):
    text = re.sub(name + r" = '[^']*'", f"{name} = '{value}'", text)
for name, size, table, entries in (("XML_SIZE", len(out), "XML_EDITS", edits),
                                   ("RESULTS_SIZE", len(results_out), "RESULTS_EDITS", diff(results_stock, results_out))):
    text = re.sub(rf"^{name} = .*", f"{name} = {size}", text, flags=re.M)
    listing = f"{table} = [\n" + "".join(f"    {e!r},\n" for e in entries) + "]\n"
    text = re.sub(rf"^{table} = \[.*?\n?\]\n", lambda match: listing, text, flags=re.S | re.M)
tool.write_text(text)
print(f"cgf_patch.py refilled: game.dll {sha(dll)[:8]}, window {sha(out)[:8]}, {len(edits)} edits")
