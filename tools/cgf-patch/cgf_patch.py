#!/usr/bin/env python3
"""Our /cgf (casual group finder) window: six role boxes, Search and Stop buttons and a live status line.
Below them a list of the group's bots, each with a CHANGE button (next build).
Merges into: merges our edits into DividedRealms' client-patch.json.

    cgf_patch.py <upstream client-patch.json> <merged client-patch.json>

game.dll (on top of the class-slot patch, no retail bytes needed to merge):
  * the window object grows from 0xE0 to 0xE8 bytes: +0xE0 holds the Tank checkbox (control 1008), +0xE4 Speed (1009);
  * the stock role lists, its two-role limit and its Utility rule are replaced by a table of the roles each class can
    do (CLASS_ROLES). Settings byte 2 is the ticked roles as a bit mask (every tick is saved), byte 3 is 0;
  * Search (button 1000) and Stop (1001, was Cancel) both send the settings with queue = 1 / 0 and leave the window open;
    the "Queue for PvE Group" box is gone;
  * status line: a label reading the text adapter "cgf_status", registered with the in-game adapters. The server
    reply is 4 settings bytes, then 0xC6 and the text (NUL ended), so the wording needs no client change.
The window layout (ui/atlantis/casual_group_finder_window.xml) gets the checkbox, buttons and label. The merged patch is applied and
restored by tui/client_patch.py and the launcher like any other.

Group Search results window (ui/atlantis/group_results_window.xml): CONTACT is relabelled MSG (it already starts a
/send to the selected name) and gets an INVITE button beside it. A stub in .text's unused tail sends "&invite <name>"
through the client's own command-line sender.
"""
import base64
import json
import struct
import sys

DLL, XML = 'game.dll', 'ui/atlantis/casual_group_finder_window.xml'
UPSTREAM_DLL = 'f6660890b738a6b98a5d88543dfa10ba7a7ebf9ebb7224eea311031038f5f73a'
OUTPUT_DLL = 'c4175ff5f04d84e05303d33580ad9247c3a3d0e60d15a3448303615cc2873cdb'
XML_STOCK = 'fe5fa664d284bb434d35ccfeb2a229c92ce960f09f5be2f30e8499e3637a4f6f'
XML_OUTPUT = '098a3c7afb69b52f9edc38594e110d9e81212edd4fd0e1951bf7baa9ec2b69ec'
XML_SIZE = 15625
XML_EDITS = [
    {'At': 616, 'Remove': 3, 'Insert': 'NDc2'},
    {'At': 646, 'Remove': 2, 'Insert': 'MjU='},
    {'At': 1423, 'Remove': 3, 'Insert': 'NDc2'},
    {'At': 1457, 'Remove': 2, 'Insert': 'MjU='},
    {'At': 1507, 'Remove': 706, 'Insert': ''},
    {'At': 2227, 'Remove': 550, 'Insert': ''},
    {'At': 2910, 'Remove': 2, 'Insert': 'MTU='},
    {'At': 3557, 'Remove': 0, 'Insert': 'ODwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjUwPC9YPg0KICAgICAgICAgICAgICAgIDxZPjM1PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPFRlbXBsYXRlTmFtZT5zaW1wbGVfY2hlY2s8L1RlbXBsYXRlTmFtZT4JCQkNCgkJCTxGb250Pg0KCQkJCTxDb2xvckRpc2FibGVkPg0KCQkJCQk8Uj42NDwvUj4NCgkJCQkJPEc+NjQ8L0c+DQoJCQkJCTxCPjY0PC9CPg0KCQkJCQk8QT4yNTU8L0E+DQoJCQkJPC9Db2xvckRpc2FibGVkPgkJCQ0KCQkJPC9Gb250Pg0KICAgICAgICAgICAgPERhdGE+VGFuazwvRGF0YT4NCiAgICAgICAgICAgIDxMYWJlbFdpZHRoPjEwMDwvTGFiZWxXaWR0aD4NCiAgICAgICAgPC9DaGVja0JveERlZj4NCg0KICAgICAgICA8Q2hlY2tCb3hEZWY+DQogICAgICAgICAgICA8Q29udHJvbElkPjEwMA=='},
    {'At': 3642, 'Remove': 2, 'Insert': 'NTU='},
    {'At': 4192, 'Remove': 2, 'Insert': 'MTU='},
    {'At': 4751, 'Remove': 3, 'Insert': 'NzU='},
    {'At': 5085, 'Remove': 1, 'Insert': 'QnVmZmVyPC9EYXRhPg0KICAgICAgICAgICAgPExhYmVsV2lkdGg+MTAwPC9MYWJlbFdpZHRoPg0KICAgICAgICA8L0NoZWNrQm94RGVmPg0KDQogICAgICAgIDxDaGVja0JveERlZj4NCiAgICAgICAgICAgIDxDb250cm9sSWQ+MTAwOTwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2k='},
    {'At': 5088, 'Remove': 0, 'Insert': 'b24+DQogICAgICAgICAgICAgICAgPFg+NTA8L1g+DQogICAgICAgICAgICAgICAgPFk+OTU8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEE='},
    {'At': 5090, 'Remove': 0, 'Insert': 'Z25tZW4='},
    {'At': 5091, 'Remove': 1, 'Insert': 'Pg0KICAgICAgICAgICAgICAgIDxUb3BMZWZ0PnRydWU8L1RvcExlZnQ+DQogICAgICAgICAgICA8L0FsaWdubWVudD4NCiAgICAgICAgICAgIDxUZW1wbGF0ZU5hbWU+c2ltcGxlX2NoZWNrPC9UZW1wbGF0ZU5hbWU+DQoJCQk8Rm9udD4NCgkJCQk8Q29sb3JEaXNhYmxlZD4NCgkJCQkJPFI+NjQ8L1I+DQoJCQkJCTxHPjY0PC9HPg0KCQkJCQk8Qj42NDwvQj4NCgkJCQkJPEE+MjU1PC9BPg0KCQkJCTwvQ29sb3JEaXNhYmxlZD4JCQkNCgkJCTwvRm9udD4JDQogICAgICAgICAgICA8RGF0YT5TcGVlZA=='},
    {'At': 5308, 'Remove': 2, 'Insert': 'MzU='},
    {'At': 5728, 'Remove': 0, 'Insert': 'TGFiZWxEZWY+DQogICAgICAgICAgICA8Q29udHJvbElkPjwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjIwPC9YPg0KICAgICAgICAgICAgICAgIDxZPjE2MzwvWT4NCiAgICAgICAgICAgIDwvUG9zaXRpb24+DQogICAgICAgICAgICA8QWxpZ25tZW50Pg0KICAgICAgICAgICAgICAgIDxUb3BMZWZ0PnRydWU8L1RvcExlZnQ+DQogICAgICAgICAgICA8L0FsaWdubWVudD4NCiAgICAgICAgICAgIDxGb250TmFtZT5hcmlhbDExPC9Gb250TmFtZT4NCiAgICAgICAgICAgIDxXaWR0aD4xNzA8L1dpZHRoPg0KICAgICAgICAgICAgPEhlaWdodD4xNjwvSGVpZ2h0Pg0KICAgICAgICAgICAgPE1heENoYXJhY3RlcnM+NjQ8L01heENoYXJhY3RlcnM+DQogICAgICAgICAgICA8Q29sb3I+DQogICAgICAgICAgICAgICAgPFI+MTkyPC9SPg0KICAgICAgICAgICAgICAgIDxHPjE5MjwvRz4NCiAgICAgICAgICAgICAgICA8Qj4xOTI8L0I+DQogICAgICAgICAgICAgICAgPEE+MjU1PC9BPg0KICAgICAgICAgICAgPC9Db2xvcj4NCiAgICAgICAgICAgIDxEYXRhPjwvRGF0YT4NCiAgICAgICAgICAgIDxBZGFwdGVyPmNnZl9zdGF0dXM8L0FkYXB0ZXI+DQogICAgICAgICAgICA8RW5kQWxpZ25lZD5mYWxzZTwvRW5kQWxpZ25lZD4NCiAgICAgICAgICAgIDxUZXh0Q2VudGVyZWQ+ZmFsc2U8L1RleHRDZW50ZXJlZD4NCiAgICAgICAgPC9MYWJlbERlZj4NCg0KICAgICAgICA8TGFiZWxEZWY+DQogICAgICAgICAgICA8Q29udHJvbElkPjwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjIwMDwvWD4NCiAgICAgICAgICAgICAgICA8WT4xNTwvWT4NCiAgICAgICAgICAgIDwvUG9zaXRpb24+DQogICAgICAgICAgICA8QWxpZ25tZW50Pg0KICAgICAgICAgICAgICAgIDxUb3BMZWZ0PnRydWU8L1RvcExlZnQ+DQogICAgICAgICAgICA8L0FsaWdubWVudD4NCiAgICAgICAgICAgIDxGb250TmFtZT5hcmlhbDExPC9Gb250TmFtZT4NCiAgICAgICAgICAgIDxXaWR0aD4xNzA8L1dpZHRoPg0KICAgICAgICAgICAgPEhlaWdodD4xNjwvSGVpZ2h0Pg0KICAgICAgICAgICAgPE1heENoYXJhY3RlcnM+NjQ8L01heENoYXJhY3RlcnM+DQogICAgICAgICAgICA8Q29sb3I+DQogICAgICAgICAgICAgICAgPFI+MTkyPC9SPg0KICAgICAgICAgICAgICAgIDxHPjE5MjwvRz4NCiAgICAgICAgICAgICAgICA8Qj4xOTI8L0I+DQogICAgICAgICAgICAgICAgPEE+MjU1PC9BPg0KICAgICAgICAgICAgPC9Db2xvcj4NCiAgICAgICAgICAgIDxEYXRhPkdyb3VwIGJvdHM6PC9EYXRhPg0KICAgICAgICAgICAgDQogICAgICAgICAgICA8RW5kQWxpZ25lZD5mYWxzZTwvRW5kQWxpZ25lZD4NCiAgICAgICAgICAgIDxUZXh0Q2VudGVyZWQ+ZmFsc2U8L1RleHRDZW50ZXJlZD4NCiAgICAgICAgPC9MYWJlbERlZj4NCiAgICAgICAgPExhYmVsRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD48L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD4yMDA8L1g+DQogICAgICAgICAgICAgICAgPFk+Mzc8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8Rm9udE5hbWU+YXJpYWwxMTwvRm9udE5hbWU+DQogICAgICAgICAgICA8V2lkdGg+MjA1PC9XaWR0aD4NCiAgICAgICAgICAgIDxIZWlnaHQ+MTY8L0hlaWdodD4NCiAgICAgICAgICAgIDxNYXhDaGFyYWN0ZXJzPjY0PC9NYXhDaGFyYWN0ZXJzPg0KICAgICAgICAgICAgPENvbG9yPg0KICAgICAgICAgICAgICAgIDxSPjE5MjwvUj4NCiAgICAgICAgICAgICAgICA8Rz4xOTI8L0c+DQogICAgICAgICAgICAgICAgPEI+MTkyPC9CPg0KICAgICAgICAgICAgICAgIDxBPjI1NTwvQT4NCiAgICAgICAgICAgIDwvQ29sb3I+DQogICAgICAgICAgICA8RGF0YT48L0RhdGE+DQogICAgICAgICAgICA8QWRhcHRlcj5jZ2ZfYm90MDwvQWRhcHRlcj4NCiAgICAgICAgICAgIDxFbmRBbGlnbmVkPmZhbHNlPC9FbmRBbGlnbmVkPg0KICAgICAgICAgICAgPFRleHRDZW50ZXJlZD5mYWxzZTwvVGV4dENlbnRlcmVkPg0KICAgICAgICA8L0xhYmVsRGVmPg0KICAgICAgICA8QnV0dG9uRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD4xMDEwPC9Db250cm9sSWQ+DQogICAgICAgICAgICA8UG9zaXRpb24+DQogICAgICAgICAgICAgICAgPFg+NDA4PC9YPg0KICAgICAgICAgICAgICAgIDxZPjM1PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPFRlbXBsYXRlTmFtZT5idXR0b25fbGFyZ2U8L1RlbXBsYXRlTmFtZT4NCiAgICAgICAgICAgIDxMYWJlbD5DSEFOR0U8L0xhYmVsPg0KICAgICAgICA8L0J1dHRvbkRlZj4NCiAgICAgICAgPExhYmVsRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD48L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD4yMDA8L1g+DQogICAgICAgICAgICAgICAgPFk+NTk8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8Rm9udE5hbWU+YXJpYWwxMTwvRm9udE5hbWU+DQogICAgICAgICAgICA8V2lkdGg+MjA1PC9XaWR0aD4NCiAgICAgICAgICAgIDxIZWlnaHQ+MTY8L0hlaWdodD4NCiAgICAgICAgICAgIDxNYXhDaGFyYWN0ZXJzPjY0PC9NYXhDaGFyYWN0ZXJzPg0KICAgICAgICAgICAgPENvbG9yPg0KICAgICAgICAgICAgICAgIDxSPjE5MjwvUj4NCiAgICAgICAgICAgICAgICA8Rz4xOTI8L0c+DQogICAgICAgICAgICAgICAgPEI+MTkyPC9CPg0KICAgICAgICAgICAgICAgIDxBPjI1NTwvQT4NCiAgICAgICAgICAgIDwvQ29sb3I+DQogICAgICAgICAgICA8RGF0YT48L0RhdGE+DQogICAgICAgICAgICA8QWRhcHRlcj5jZ2ZfYm90MTwvQWRhcHRlcj4NCiAgICAgICAgICAgIDxFbmRBbGlnbmVkPmZhbHNlPC9FbmRBbGlnbmVkPg0KICAgICAgICAgICAgPFRleHRDZW50ZXJlZD5mYWxzZTwvVGV4dENlbnRlcmVkPg0KICAgICAgICA8L0xhYmVsRGVmPg0KICAgICAgICA8QnV0dG9uRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD4xMDExPC9Db250cm9sSWQ+DQogICAgICAgICAgICA8UG9zaXRpb24+DQogICAgICAgICAgICAgICAgPFg+NDA4PC9YPg0KICAgICAgICAgICAgICAgIDxZPjU3PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPFRlbXBsYXRlTmFtZT5idXR0b25fbGFyZ2U8L1RlbXBsYXRlTmFtZT4NCiAgICAgICAgICAgIDxMYWJlbD5DSEFOR0U8L0xhYmVsPg0KICAgICAgICA8L0J1dHRvbkRlZj4NCiAgICAgICAgPExhYmVsRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD48L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD4yMDA8L1g+DQogICAgICAgICAgICAgICAgPFk+ODE8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8Rm9udE5hbWU+YXJpYWwxMTwvRm9udE5hbWU+DQogICAgICAgICAgICA8V2lkdGg+MjA1PC9XaWR0aD4NCiAgICAgICAgICAgIDxIZWlnaHQ+MTY8L0hlaWdodD4NCiAgICAgICAgICAgIDxNYXhDaGFyYWN0ZXJzPjY0PC9NYXhDaGFyYWN0ZXJzPg0KICAgICAgICAgICAgPENvbG9yPg0KICAgICAgICAgICAgICAgIDxSPjE5MjwvUj4NCiAgICAgICAgICAgICAgICA8Rz4xOTI8L0c+DQogICAgICAgICAgICAgICAgPEI+MTkyPC9CPg0KICAgICAgICAgICAgICAgIDxBPjI1NTwvQT4NCiAgICAgICAgICAgIDwvQ29sb3I+DQogICAgICAgICAgICA8RGF0YT48L0RhdGE+DQogICAgICAgICAgICA8QWRhcHRlcj5jZ2ZfYm90MjwvQWRhcHRlcj4NCiAgICAgICAgICAgIDxFbmRBbGlnbmVkPmZhbHNlPC9FbmRBbGlnbmVkPg0KICAgICAgICAgICAgPFRleHRDZW50ZXJlZD5mYWxzZTwvVGV4dENlbnRlcmVkPg0KICAgICAgICA8L0xhYmVsRGVmPg0KICAgICAgICA8QnV0dG9uRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD4xMDEyPC9Db250cm9sSWQ+DQogICAgICAgICAgICA8UG9zaXRpb24+DQogICAgICAgICAgICAgICAgPFg+NDA4PC9YPg0KICAgICAgICAgICAgICAgIDxZPjc5PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPFRlbXBsYXRlTmFtZT5idXR0b25fbGFyZ2U8L1RlbXBsYXRlTmFtZT4NCiAgICAgICAgICAgIDxMYWJlbD5DSEFOR0U8L0xhYmVsPg0KICAgICAgICA8L0J1dHRvbkRlZj4NCiAgICAgICAgPExhYmVsRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD48L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD4yMDA8L1g+DQogICAgICAgICAgICAgICAgPFk+MTAzPC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPEZvbnROYW1lPmFyaWFsMTE8L0ZvbnROYW1lPg0KICAgICAgICAgICAgPFdpZHRoPjIwNTwvV2lkdGg+DQogICAgICAgICAgICA8SGVpZ2h0PjE2PC9IZWlnaHQ+DQogICAgICAgICAgICA8TWF4Q2hhcmFjdGVycz42NDwvTWF4Q2hhcmFjdGVycz4NCiAgICAgICAgICAgIDxDb2xvcj4NCiAgICAgICAgICAgICAgICA8Uj4xOTI8L1I+DQogICAgICAgICAgICAgICAgPEc+MTkyPC9HPg0KICAgICAgICAgICAgICAgIDxCPjE5MjwvQj4NCiAgICAgICAgICAgICAgICA8QT4yNTU8L0E+DQogICAgICAgICAgICA8L0NvbG9yPg0KICAgICAgICAgICAgPERhdGE+PC9EYXRhPg0KICAgICAgICAgICAgPEFkYXB0ZXI+Y2dmX2JvdDM8L0FkYXB0ZXI+DQogICAgICAgICAgICA8RW5kQWxpZ25lZD5mYWxzZTwvRW5kQWxpZ25lZD4NCiAgICAgICAgICAgIDxUZXh0Q2VudGVyZWQ+ZmFsc2U8L1RleHRDZW50ZXJlZD4NCiAgICAgICAgPC9MYWJlbERlZj4NCiAgICAgICAgPEJ1dHRvbkRlZj4NCiAgICAgICAgICAgIDxDb250cm9sSWQ+MTAxMzwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjQwODwvWD4NCiAgICAgICAgICAgICAgICA8WT4xMDE8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8VGVtcGxhdGVOYW1lPmJ1dHRvbl9sYXJnZTwvVGVtcGxhdGVOYW1lPg0KICAgICAgICAgICAgPExhYmVsPkNIQU5HRTwvTGFiZWw+DQogICAgICAgIDwvQnV0dG9uRGVmPg0KICAgICAgICA8TGFiZWxEZWY+DQogICAgICAgICAgICA8Q29udHJvbElkPjwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjIwMDwvWD4NCiAgICAgICAgICAgICAgICA8WT4xMjU8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8Rm9udE5hbWU+YXJpYWwxMTwvRm9udE5hbWU+DQogICAgICAgICAgICA8V2lkdGg+MjA1PC9XaWR0aD4NCiAgICAgICAgICAgIDxIZWlnaHQ+MTY8L0hlaWdodD4NCiAgICAgICAgICAgIDxNYXhDaGFyYWN0ZXJzPjY0PC9NYXhDaGFyYWN0ZXJzPg0KICAgICAgICAgICAgPENvbG9yPg0KICAgICAgICAgICAgICAgIDxSPjE5MjwvUj4NCiAgICAgICAgICAgICAgICA8Rz4xOTI8L0c+DQogICAgICAgICAgICAgICAgPEI+MTkyPC9CPg0KICAgICAgICAgICAgICAgIDxBPjI1NTwvQT4NCiAgICAgICAgICAgIDwvQ29sb3I+DQogICAgICAgICAgICA8RGF0YT48L0RhdGE+DQogICAgICAgICAgICA8QWRhcHRlcj5jZ2ZfYm90NDwvQWRhcHRlcj4NCiAgICAgICAgICAgIDxFbmRBbGlnbmVkPmZhbHNlPC9FbmRBbGlnbmVkPg0KICAgICAgICAgICAgPFRleHRDZW50ZXJlZD5mYWxzZTwvVGV4dENlbnRlcmVkPg0KICAgICAgICA8L0xhYmVsRGVmPg0KICAgICAgICA8QnV0dG9uRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD4xMDE0PC9Db250cm9sSWQ+DQogICAgICAgICAgICA8UG9zaXRpb24+DQogICAgICAgICAgICAgICAgPFg+NDA4PC9YPg0KICAgICAgICAgICAgICAgIDxZPjEyMzwvWT4NCiAgICAgICAgICAgIDwvUG9zaXRpb24+DQogICAgICAgICAgICA8QWxpZ25tZW50Pg0KICAgICAgICAgICAgICAgIDxUb3BMZWZ0PnRydWU8L1RvcExlZnQ+DQogICAgICAgICAgICA8L0FsaWdubWVudD4NCiAgICAgICAgICAgIDxUZW1wbGF0ZU5hbWU+YnV0dG9uX2xhcmdlPC9UZW1wbGF0ZU5hbWU+DQogICAgICAgICAgICA8TGFiZWw+Q0hBTkdFPC9MYWJlbD4NCiAgICAgICAgPC9CdXR0b25EZWY+DQogICAgICAgIDxMYWJlbERlZj4NCiAgICAgICAgICAgIDxDb250cm9sSWQ+PC9Db250cm9sSWQ+DQogICAgICAgICAgICA8UG9zaXRpb24+DQogICAgICAgICAgICAgICAgPFg+MjAwPC9YPg0KICAgICAgICAgICAgICAgIDxZPjE0NzwvWT4NCiAgICAgICAgICAgIDwvUG9zaXRpb24+DQogICAgICAgICAgICA8QWxpZ25tZW50Pg0KICAgICAgICAgICAgICAgIDxUb3BMZWZ0PnRydWU8L1RvcExlZnQ+DQogICAgICAgICAgICA8L0FsaWdubWVudD4NCiAgICAgICAgICAgIDxGb250TmFtZT5hcmlhbDExPC9Gb250TmFtZT4NCiAgICAgICAgICAgIDxXaWR0aD4yMDU8L1dpZHRoPg0KICAgICAgICAgICAgPEhlaWdodD4xNjwvSGVpZ2h0Pg0KICAgICAgICAgICAgPE1heENoYXJhY3RlcnM+NjQ8L01heENoYXJhY3RlcnM+DQogICAgICAgICAgICA8Q29sb3I+DQogICAgICAgICAgICAgICAgPFI+MTkyPC9SPg0KICAgICAgICAgICAgICAgIDxHPjE5MjwvRz4NCiAgICAgICAgICAgICAgICA8Qj4xOTI8L0I+DQogICAgICAgICAgICAgICAgPEE+MjU1PC9BPg0KICAgICAgICAgICAgPC9Db2xvcj4NCiAgICAgICAgICAgIDxEYXRhPjwvRGF0YT4NCiAgICAgICAgICAgIDxBZGFwdGVyPmNnZl9ib3Q1PC9BZGFwdGVyPg0KICAgICAgICAgICAgPEVuZEFsaWduZWQ+ZmFsc2U8L0VuZEFsaWduZWQ+DQogICAgICAgICAgICA8VGV4dENlbnRlcmVkPmZhbHNlPC9UZXh0Q2VudGVyZWQ+DQogICAgICAgIDwvTGFiZWxEZWY+DQogICAgICAgIDxCdXR0b25EZWY+DQogICAgICAgICAgICA8Q29udHJvbElkPjEwMTU8L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD40MDg8L1g+DQogICAgICAgICAgICAgICAgPFk+MTQ1PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPFRlbXBsYXRlTmFtZT5idXR0b25fbGFyZ2U8L1RlbXBsYXRlTmFtZT4NCiAgICAgICAgICAgIDxMYWJlbD5DSEFOR0U8L0xhYmVsPg0KICAgICAgICA8L0J1dHRvbkRlZj4NCiAgICAgICAgPExhYmVsRGVmPg0KICAgICAgICAgICAgPENvbnRyb2xJZD48L0NvbnRyb2xJZD4NCiAgICAgICAgICAgIDxQb3NpdGlvbj4NCiAgICAgICAgICAgICAgICA8WD4yMDA8L1g+DQogICAgICAgICAgICAgICAgPFk+MTY5PC9ZPg0KICAgICAgICAgICAgPC9Qb3NpdGlvbj4NCiAgICAgICAgICAgIDxBbGlnbm1lbnQ+DQogICAgICAgICAgICAgICAgPFRvcExlZnQ+dHJ1ZTwvVG9wTGVmdD4NCiAgICAgICAgICAgIDwvQWxpZ25tZW50Pg0KICAgICAgICAgICAgPEZvbnROYW1lPmFyaWFsMTE8L0ZvbnROYW1lPg0KICAgICAgICAgICAgPFdpZHRoPjIwNTwvV2lkdGg+DQogICAgICAgICAgICA8SGVpZ2h0PjE2PC9IZWlnaHQ+DQogICAgICAgICAgICA8TWF4Q2hhcmFjdGVycz42NDwvTWF4Q2hhcmFjdGVycz4NCiAgICAgICAgICAgIDxDb2xvcj4NCiAgICAgICAgICAgICAgICA8Uj4xOTI8L1I+DQogICAgICAgICAgICAgICAgPEc+MTkyPC9HPg0KICAgICAgICAgICAgICAgIDxCPjE5MjwvQj4NCiAgICAgICAgICAgICAgICA8QT4yNTU8L0E+DQogICAgICAgICAgICA8L0NvbG9yPg0KICAgICAgICAgICAgPERhdGE+PC9EYXRhPg0KICAgICAgICAgICAgPEFkYXB0ZXI+Y2dmX2JvdDY8L0FkYXB0ZXI+DQogICAgICAgICAgICA8RW5kQWxpZ25lZD5mYWxzZTwvRW5kQWxpZ25lZD4NCiAgICAgICAgICAgIDxUZXh0Q2VudGVyZWQ+ZmFsc2U8L1RleHRDZW50ZXJlZD4NCiAgICAgICAgPC9MYWJlbERlZj4NCiAgICAgICAgPEJ1dHRvbkRlZj4NCiAgICAgICAgICAgIDxDb250cm9sSWQ+MTAxNjwvQ29udHJvbElkPg0KICAgICAgICAgICAgPFBvc2l0aW9uPg0KICAgICAgICAgICAgICAgIDxYPjQwODwvWD4NCiAgICAgICAgICAgICAgICA8WT4xNjc8L1k+DQogICAgICAgICAgICA8L1Bvc2l0aW9uPg0KICAgICAgICAgICAgPEFsaWdubWVudD4NCiAgICAgICAgICAgICAgICA8VG9wTGVmdD50cnVlPC9Ub3BMZWZ0Pg0KICAgICAgICAgICAgPC9BbGlnbm1lbnQ+DQogICAgICAgICAgICA8VGVtcGxhdGVOYW1lPmJ1dHRvbl9sYXJnZTwvVGVtcGxhdGVOYW1lPg0KICAgICAgICAgICAgPExhYmVsPkNIQU5HRTwvTGFiZWw+DQogICAgICAgIDwvQnV0dG9uRGVmPg0KICAgICAgICA8'},
    {'At': 5852, 'Remove': 2, 'Insert': 'OTI='},
    {'At': 6053, 'Remove': 1, 'Insert': 'QVJDSA=='},
    {'At': 6222, 'Remove': 2, 'Insert': 'OTI='},
    {'At': 6421, 'Remove': 6, 'Insert': 'U1RPUA=='},
]

RESULTS_XML = 'ui/atlantis/group_results_window.xml'
RESULTS_STOCK = '9e60853f6e55a41d63faabc5b95549791a51be119e6b8f0e81d8876d6214bc18'
RESULTS_OUTPUT = '70fabccba6efaeee246f3c5a771c1e533c2c67917564f045d31705e46367148c'
RESULTS_SIZE = 6705
RESULTS_EDITS = [
    {'At': 2230, 'Remove': 7, 'Insert': 'TVNH'},
    {'At': 2398, 'Remove': 0, 'Insert': 'PC9Db250cm9sSWQ+DQoJCTwvQnV0dG9uRGVmPg0KPEJ1dHRvbkRlZj4NCgkJCTxUZW1wbGF0ZU5hbWU+YnV0dG9uX2xhcmdlPC9UZW1wbGF0ZU5hbWU+DQoJCQk8TGFiZWw+SU5WSVRFPC9MYWJlbD4NCgkJCTxQb3NpdGlvbj4NCgkJCQk8WD44NDwvWD4NCgkJCQk8WT4xMDwvWT4NCgkJCTwvUG9zaXRpb24+DQoJCQk8QWxpZ25tZW50Pg0KCQkJCTxPZmZzZXRCb3R0b20+dHJ1ZTwvT2Zmc2V0Qm90dG9tPg0KCQkJPC9BbGlnbm1lbnQ+DQoJCQk8Q29udHJvbElkPjEwMDM='},
    {'At': 2607, 'Remove': 2, 'Insert': 'MDM='},
    {'At': 2704, 'Remove': 1, 'Insert': 'MQ=='},
    {'At': 2706, 'Remove': 0, 'Insert': 'Ng=='},
]

# INVITE: control id, the zero tail of .text it lives in (up to the next page), and what it calls.
INVITE_CONTROL = 1003
INVITE_CAVE, INVITE_CAVE_END = 0x79BA40, 0x79C000
TEXT_SIZE_AT = 0x250 + 8       # the .text section header's VirtualSize: extended over the cave
RESULTS_CLICK = 0x52B214      # in the results window's click handler: edx = control id, esi = window
RESULTS_DONE = 0x52B2C8       # its epilogue (pops edi, esi, ebx)
SELECTED_NAME = 0x48052E      # cdecl (row) -> name or 0
SPRINTF = 0x771597            # cdecl (buffer, format, ...)
SEND_COMMAND = 0x42B680       # cdecl (text starting '&'): what typing a command sends

# Settings byte 2, also read by the server (GroupFinderSettings).
TANK, HEALER, BUFFER, SPEED, CROWD, DPS = 1, 2, 4, 8, 16, 32
# (offset of the checkbox in the window object, its role)
BOXES = ((0xE0, TANK), (0xCC, HEALER), (0xD4, BUFFER), (0xE4, SPEED), (0xD0, CROWD), (0xD8, DPS))
# Class IDs per set of roles (owner 2026-12-28). A class not listed (the base classes) is offered nothing.
CLASS_ROLES = {
    # Cabalist, Infiltrator, Necromancer, Scout, Wizard, Death Knight, Bonedancer, Hunter, Shadowblade, Warlock,
    # Animist, Bainshee, Nightshade, Ranger, Vampiir, the three Maulers
    DPS: (13, 9, 12, 3, 7, 66, 30, 25, 23, 59, 55, 39, 49, 50, 58, 60, 61, 62),
    # Paladin, Armsman, Mercenary, Reaver, Berserker, Savage, Thane, Warrior, Blademaster, Champion, Hero, Valewalker,
    # Stormforged, the two other Sovereigns
    TANK | DPS: (1, 2, 11, 19, 31, 32, 21, 22, 43, 45, 44, 56, 64, 65, 67),
    TANK | HEALER | DPS: (34,),                              # Valkyrie
    HEALER | BUFFER | DPS: (6, 10, 28, 47, 33),              # Cleric, Friar, Shaman, Druid, Heretic
    HEALER | BUFFER | SPEED | DPS: (46,),                    # Warden
    HEALER | BUFFER | SPEED | CROWD: (26,),                  # Healer
    HEALER | BUFFER | SPEED | CROWD | DPS: (48,),            # Bard
    SPEED | DPS: (24, 29, 41),                               # Skald, Runemaster, Enchanter
    SPEED | CROWD | DPS: (4, 8, 5),                          # Minstrel, Sorcerer, Theurgist
    CROWD | DPS: (27, 40, 42),                               # Spiritmaster, Eldritch, Mentalist
}
MAX_CLASS = max(c for classes in CLASS_ROLES.values() for c in classes)
TANK_CONTROL, SPEED_CONTROL = 1008, 1009
STATUS_MARKER = 0xC6
BOT_ROWS, BOT_BUTTON, BOT_COMMAND = 7, 1010, 0x10     # rows of the bot list; click on row n sends queue byte 0x10 + n
ADAPTERS = (b'cgf_status',) + tuple(b'cgf_bot%d' % row for row in range(BOT_ROWS))
REGISTER_ADAPTER = 0x4B701A   # (owner, &slot, name); ret 0xC
ADAPTER_SITE = 0x4DB712       # a registration call in the constructor of the IN-GAME text adapters (stats_name etc.), edi = owner
SET_TEXT = 0x524611           # ebx = adapter, one pushed string

SECTION_VA, SECTION_RAW, SECTION_END = 0x2496000, 0x5A1000, 0x1000
CAVE = 0xC80                  # the class patch's section ends here; the rest of its page is free
VIRTUAL_SIZE_AT = 792 + 8     # the .slots section header's VirtualSize
FIND_CONTROL, AS_CHECKBOX, SET_DISABLED, SET_CHECKED = 0x53E115, 0x4E9B69, 0x50C15F, 0x50C16F


class Asm:
    def __init__(self, va):
        self.va, self.code, self.labels, self.short = va, bytearray(), {}, []

    @property
    def here(self):
        return self.va + len(self.code)

    def raw(self, hexes):
        self.code += bytes.fromhex(hexes)

    def rel(self, opcode, target):
        self.raw(opcode)
        self.code += struct.pack('<i', target - (self.here + 4))

    def jump(self, opcode, label):
        self.raw(opcode + '00')
        self.short.append((len(self.code) - 1, label))

    def label(self, name):
        self.labels[name] = len(self.code)

    def done(self):
        for at, name in self.short:
            distance = self.labels[name] - (at + 1)
            assert -128 <= distance < 128
            self.code[at] = distance & 0xFF
        return bytes(self.code)


def cave():
    """(cave bytes, {hook address: (original hex, stub address)})"""
    table = bytearray(MAX_CLASS + 1)
    for roles, classes in CLASS_ROLES.items():
        for class_id in classes:
            table[class_id] = roles
    table_va = SECTION_VA + CAVE
    names, name_vas = bytearray(), []
    for adapter in ADAPTERS:
        name_vas.append(table_va + len(table) + len(names))
        names += adapter + b'\0'
    slot_va = table_va + len(table) + len(names)
    packet_va = slot_va + 4 * len(ADAPTERS)          # the 4 bytes a row's button sends
    data = bytes(table) + bytes(names) + bytes(4 * len(ADAPTERS) + 4)
    a = Asm(table_va + len(data))
    hooks = {}

    # constructor: ebx = window
    hooks[0x526A19] = ('8983d8000000', a.here)
    a.raw('8983d8000000')
    for control, offset in ((TANK_CONTROL, 0xE0), (SPEED_CONTROL, 0xE4)):
        a.raw('68' + struct.pack('<I', control).hex() + '8bc3')
        a.rel('e8', FIND_CONTROL)
        a.raw('8bf0')
        a.rel('e8', AS_CHECKBOX)
        a.raw('8983' + struct.pack('<I', offset).hex())
    a.raw('8b4df4')
    a.rel('e9', 0x526A1F)

    # Set: ebp = window, esi = &settings (zeroed), edi pushed. Every ticked box goes into the mask.
    hooks[0x526BBC] = ('8b8dcc000000', a.here)
    a.raw('31d2')
    for offset, role in BOXES:
        a.raw('8b8d' + struct.pack('<I', offset).hex() + '80b98400000000 7403 80ca' + bytes([role]).hex())
    a.raw('8895de000000 84d2 7403 c60601 5f')
    a.rel('e9', 0x526C6D)

    # in-game adapter constructor: register the status text, then make the replaced call, whose arguments are still pushed.
    hooks[ADAPTER_SITE] = ('e8' + struct.pack('<i', REGISTER_ADAPTER - (ADAPTER_SITE + 5)).hex(), a.here)
    for index, name_va in enumerate(name_vas):
        a.raw('68' + struct.pack('<I', name_va).hex() + '68' + struct.pack('<I', slot_va + 4 * index).hex() + '57')
        a.rel('e8', REGISTER_ADAPTER)
    a.rel('e9', REGISTER_ADAPTER)

    # server reply: esi = window, ebx = packet. Replaces the ticking of the removed queue box; shows the status text.
    hooks[0x526A75] = ('80bedd00000000570f95c0e8ea56feff', a.here)
    a.raw('60 807b04' + bytes([STATUS_MARKER]).hex())
    a.jump('75', 'shown')
    a.raw('8d7b05 31f6 fc')                                        # edi = first text, esi = adapter number
    again = len(a.code)
    a.raw('8b1cb5' + struct.pack('<I', slot_va).hex() + '85db')     # ebx = adapter[esi]
    a.jump('74', 'skip')
    a.raw('57')
    a.rel('e8', SET_TEXT)
    a.label('skip')
    a.raw('31c0 83c9ff f2ae 46 83fe' + bytes([len(ADAPTERS)]).hex())  # step edi past the NUL
    a.raw('7c' + bytes([(again - (len(a.code) + 2)) & 0xFF]).hex())
    a.label('shown')
    # show the boxes: bl = the class's roles, bh = those of them that are ticked (esi = window)
    a.raw('61 57 60 6a72 58')                                         # the replaced push edi; the player's class
    a.rel('e8', 0x4ADAC6)
    a.raw('31db 83f8' + bytes([MAX_CLASS]).hex())
    a.jump('77', 'none')
    a.raw('8a98' + struct.pack('<I', table_va).hex())
    a.label('none')
    a.raw('88df 22bede000000')
    for offset, role in BOXES:
        box = '8b8e' + struct.pack('<I', offset).hex()
        a.raw('f6c3' + bytes([role]).hex() + '0f94c0' + box)
        a.rel('e8', SET_DISABLED)
        a.raw('f6c7' + bytes([role]).hex() + '0f95c0' + box)
        a.rel('e8', SET_CHECKED)
    a.raw('61')
    a.rel('e9', 0x526B34)                                             # past the stock role rules

    # Search / Stop: ebp = window, esi = &settings. queue = it was Search; send; stay open.
    hooks[0x526C6D] = ('8b8dc4000000', a.here)
    a.raw('8b4c2410 817938e8030000 0f94c0 8885dd000000')
    a.rel('e9', 0x526C82)

    # a click on another button: ecx = control - 1003, ebp = window. The bot rows send the settings with a command.
    hooks[0x526B5E] = ('0f852c010000', a.here)
    a.jump('75', 'row')
    a.rel('e9', 0x526B64)
    a.label('row')
    a.raw('83e9' + bytes([BOT_BUTTON - 1003]).hex() + '83f9' + bytes([BOT_ROWS - 1]).hex())
    a.jump('77', 'other')
    a.raw('8b85dc000000 a3' + struct.pack('<I', packet_va).hex())
    a.raw('80c1' + bytes([BOT_COMMAND]).hex() + '880d' + struct.pack('<I', packet_va + 1).hex())
    a.raw('56 be' + struct.pack('<I', packet_va).hex())
    a.rel('e8', 0x429F33)
    a.raw('5e')
    a.label('other')
    a.rel('e9', 0x526C90)

    return data + a.done(), hooks


def invite_stub():
    """The INVITE click. Nothing is writable here, so the command is built on the stack."""
    a = Asm(INVITE_CAVE)
    command = b'&invite %s\0'
    a.raw('81fa' + struct.pack('<I', INVITE_CONTROL).hex())
    a.jump('74', 'invite')
    a.raw('b8e9030000')                                             # the replaced mov eax, 1001
    a.rel('e9', RESULTS_CLICK + 5)
    a.label('invite')
    a.raw('57 8b86bc000000 85c0')                                   # push edi (the epilogue pops it); the list box
    a.jump('74', 'done')
    a.raw('ff707c')                                                 # selected row
    a.rel('e8', SELECTED_NAME)
    a.raw('59 85c0')
    a.jump('74', 'done')
    a.raw('803800')
    a.jump('74', 'done')
    a.raw('83ec60 50')                                              # 96-byte buffer; the name
    format_at = len(a.code) + 1
    a.raw('6800000000 8d442408 50')
    a.rel('e8', SPRINTF)
    a.raw('83c40c 54')                                              # esp = buffer
    a.rel('e8', SEND_COMMAND)
    a.raw('83c464')
    a.label('done')
    a.rel('e9', RESULTS_DONE)
    a.code[format_at:format_at + 4] = struct.pack('<I', a.here)
    code = a.done() + command
    assert INVITE_CAVE + len(code) <= INVITE_CAVE_END
    return code


def dll_changes():
    """[(file offset in the patched game.dll, expected bytes or None, new bytes)]"""
    code, hooks = cave()
    assert CAVE + len(code) <= SECTION_END
    changes = [(VIRTUAL_SIZE_AT, None, struct.pack('<I', SECTION_END)),
               (SECTION_RAW + CAVE, None, code),
               (0x4BE32B - 0x400000, bytes.fromhex('68e0000000'), bytes.fromhex('68e8000000'))]
    for site, (original, stub) in hooks.items():
        before = bytes.fromhex(original)
        jump = (b'\xe8' if site == ADAPTER_SITE else b'\xe9') + struct.pack('<i', stub - (site + 5))
        changes.append((site - 0x400000, before, jump + b'\x90' * (len(before) - 5)))
    # Cancel (now Stop) takes the same path as Set.
    changes.append((0x526B56 - 0x400000, bytes.fromhex('0f842b010000'),
                    b'\x0f\x84' + struct.pack('<i', 0x526BB0 - (0x526B56 + 6))))
    changes.append((0x526C87 - 0x400000, bytes.fromhex('8bc5'), bytes.fromhex('eb07')))   # no closing after sending
    changes.append((TEXT_SIZE_AT, bytes.fromhex('32aa3900'), struct.pack('<I', INVITE_CAVE_END - 0x401000)))
    changes.append((INVITE_CAVE - 0x400000, None, invite_stub()))
    changes.append((RESULTS_CLICK - 0x400000, bytes.fromhex('b8e9030000'),
                    b'\xe9' + struct.pack('<i', INVITE_CAVE - (RESULTS_CLICK + 5))))
    return changes


def compose(edits, changes):
    """The upstream (stock -> patched) edits with our same-length changes to the patched file folded in."""
    spans, shift = [], 0          # [stock at, removed, patched at, inserted bytes]
    for edit in sorted(edits, key=lambda e: e['At']):
        data = bytearray(base64.b64decode(edit['Insert']))
        spans.append([edit['At'], edit['Remove'], edit['At'] + shift, data])
        shift += len(data) - edit['Remove']
    for at, _, new in changes:
        end = at + len(new)
        inside = [s for s in spans if s[2] <= at and end <= s[2] + len(s[3])]
        if inside:
            span = inside[0]
            span[3][at - span[2]:end - span[2]] = new
            continue
        if any(at < s[2] + len(s[3]) and s[2] < end for s in spans):
            # partly inside upstream edits: the bytes outside them are stock, so fold everything into one edit
            touched = [s for s in spans if at < s[2] + len(s[3]) and s[2] < end]
            if len(touched) != 1 or touched[0][1] != len(touched[0][3]):
                raise ValueError(f'change at {at:#x} straddles an upstream edit')
            span = touched[0]
            start, stop = min(at, span[2]), max(end, span[2] + len(span[3]))
            merged = bytearray(stop - start)
            merged[span[2] - start:span[2] - start + len(span[3])] = span[3]
            merged[at - start:end - start] = new
            span[0], span[1], span[2], span[3] = span[0] - (span[2] - start), stop - start, start, merged
            continue
        before = sum(len(s[3]) - s[1] for s in spans if s[2] < at)
        spans.append([at - before, len(new), at, bytearray(new)])
        spans.sort(key=lambda s: s[0])
    return [dict(At=s[0], Remove=s[1], Insert=base64.b64encode(bytes(s[3])).decode('ascii')) for s in spans]


def merge(patch):
    files = [e for e in patch['Files'] if e['Path'] not in (XML, RESULTS_XML)]
    dll = next(e for e in files if e['Path'] == DLL)
    if dll['OutputSha256'] != UPSTREAM_DLL:
        raise ValueError('The upstream game.dll patch changed: check the hooks in cgf_patch.py against it.')
    dll['Edits'] = compose(dll['Edits'], dll_changes())
    dll['OutputSha256'] = OUTPUT_DLL
    at = files.index(dll) + 1
    files.insert(at, dict(Path=XML, InputSha256=XML_STOCK, OutputSha256=XML_OUTPUT, OutputSize=XML_SIZE, Edits=XML_EDITS))
    files.insert(at + 1, dict(Path=RESULTS_XML, InputSha256=RESULTS_STOCK, OutputSha256=RESULTS_OUTPUT,
                              OutputSize=RESULTS_SIZE, Edits=RESULTS_EDITS))
    return {**patch, 'Files': files}


if __name__ == '__main__':
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    with open(sys.argv[1], encoding='utf-8') as stream:
        source = json.load(stream)
    result = merge(source)
    with open(sys.argv[2], 'w', encoding='utf-8') as stream:
        json.dump(result, stream)
    print('Client patch with our windows: ' + sys.argv[2])
