# smallfix 2026-12-04: DR-538 Svasud Faste bind (plan only)

Bots that die near Svasud Faste are released next to the Mularn-side bind point a46c4bb1 (764082,672416,5861).
`BotReleaseBindPoints.BesideBindstone` puts them on a ring of 190 or 280 units around it. Half of those ring spots
are on a navmesh island in zone 100 (177 polygons, x 762880-765379, y 671866-674906, area 2.36M) that has no
connection to the rest of Mularn or to Uppland. From there every rendezvous fails ("member-to-formation navmesh
corridor is disconnected") and the bot pocket-escapes to Jordheim. Night 12-02: 169 escapes from that spot in 5 h.

Plan: move the bind point 349 units to (764214,672740,5760). There the centre and all 32 ring spots at 190 and 280
are on the main mesh. The stone is still inside the 750 bind radius.

Tools (light, one zone mesh at a time, navcomp from source/server/tools/navmesh_splice, about 300 MB):
  landing_check.py <navdir> <navcomp dir> <zone> x,y,z,label ...  island or main mesh, and the nearest main point
  ring_check.py    <navdir> <navcomp dir> <zone> x,y,z ...        centre + rings 190/280/400 (M main, i island, . none)
  bind_search.py   <navdir> <navcomp dir> <zone> x,y,z,maxr       best spot near a bind whose rings are all main
  island_bbox.py   <navdir> <navcomp dir> <zone> x,y,z            extent of the component under a point

Checked, nothing to move: every frontier porter landing (Odin Alb/Hib zone 115, Hadrian Mid/Hib zone 15, Emain Alb/Mid
zone 214, Home Alb zone 11, Home Hib Druim Ligen zone 207, Svasud teleports, travel and battleground/NF exits) and the
Uppland bind b2e26d96 are on the main mesh with their whole ring. Druim Ligen bind c510be5a has 1 of 16 ring
spots at 280 on an island (minor, left alone).
