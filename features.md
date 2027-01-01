# Traffic, Lanes & Markings — Features

Everything TLM does today, in detail, and what is planned. The [README](README.md) has the short version.

**What TLM is for.** One mod that does the job a pile of scattered, often broken mods do today, in the spirit of the mods that were most popular in the first Cities: Skylines: Traffic Manager: President Edition, Intersection Marking Tool, Node Controller and Network Multitool among them.

TLM needs no other mod. It draws its own lines, fills, crosswalks, symbols and signs.

## Implemented

### Tool box and interface

- One button in the game's top-left row opens the tool box: a floating window with a button per tool. Drag it by the title bar, resize it by the corner; its place and size are remembered. The windows of the tools can be dragged as well and remember where you left them; only the panel of the marking editor has a fixed place, at the top right.
- A lock button next to the `?` in the title bar keeps the tool box where it is: it cannot be moved or resized, and the resize corner is hidden, until you unlock it. The lock is remembered between sessions.
- Hints panel under the tool buttons: what the mouse and keys do in the active tool's current step, plus a short message when a click is refused. The `?` in the title bar hides the hints; the message about a refused click and the line that says the underground view is on still appear. Hints, tooltips and guides show your own key bindings.
- Tool guides: the first time you open a tool, a short card says what it does and what to click first. The options have a switch for the guides and a button to show them again.
- A rebindable hotkey per tool, and an "activate" button per tool in the options page for when another mod takes the key. `Ctrl+Shift+B` opens and closes the tool box itself, like the button; that key can be changed in the options too.
- Underground view (`Page Down`, can be changed): switches any open tool between the surface and the underground view, to work on tunnels, metro tracks and the junctions down there. The hints panel says when it is on, and closing the tool brings back the surface. What cannot be done to a tunnel is refused with a message.
- Keep a tool's changes on the map: the small eye button on a tool (also in the options, Overlays; off by default) keeps what you changed with it visible whenever the tool box is open. Every tool has it except the Roundabout builder, which leaves nothing of its own to show. For Adjust Roads it shows the routes you pinned, for Edit network the building roads you opened with Unlock; other roads you edited are ordinary roads and get no mark.
- Hover and selection rings on junctions; icons on the map that shrink with distance and disappear far from the camera.
- Options for the interface:
  - Overlay opacity of the map icons.
  - Icon size, from 50 to 150 percent. Bigger icons are easier to click, smaller ones cover less of the road. The clickable area grows and shrinks with the icon, rows of icons spread out or close up with it, and the change shows at once.
  - Window transparency, up to 90 percent: how far TLM's windows are see-through while the pointer is not over them. Under the pointer they are solid.
  - Interface scale, from 50 to 200 percent, for the tool box, the windows and their text, on top of the game's own interface scale.
- Right-click steps back or closes a tool without reacting to a camera drag; `Esc` does the same. In the marking editor only `Esc` steps back and closes: right-click there removes the last point of a fill you are outlining, or puts back a dot you are dragging.

### When roads change

- Adding a node, cutting a road with a new junction, or joining two roads keeps your work: lane connectors, lane arrows, signs, junction restrictions, light programs, junction shapes and markings at the junctions on both ends, and the speed limits, bans, road dressing, lines and drawings on the road itself.
- When two roads become one, a road rule stays if both roads had the same one. A street name you typed stays.
- When you replace a road by another type, what you set for the road as a whole stays: its speed limit, parking bans, private street, road dressing and junction shape. What you set for single lanes or lines, or drew on the road, goes when its lanes change, and the notification lists it.
- Settings that no longer fit, because a lane or a road they belong to is gone, are removed, and a "Road changed" notification lists what went and how many. When you bulldoze a road, the list names what its junctions had set for it; the speed limit, bans, road dressing and drawings on the road itself go with it and are not listed.
- The same notification tells you when a road you turned round or replaced now drives into a junction with a light program and has no green there yet, so its traffic waits at red until you set one, and when a raised island closes a way through a junction after the change.
- Lines, fills, moved dots and crosswalk styles follow a junction or road that you move with Move It.

### Traffic

- Toggle Traffic Lights (`Ctrl+Shift+T`)
  - Click a junction to add or remove its traffic lights. Adding lights also clears an all-way stop.
  - Icons on nearby junctions: lights, no lights, locked, or the marker of a light program.
  - Level crossings keep their signals and roundabouts have none; a click on either is refused with a message. So is a click on a junction with a manual or timed program: remove the program first.
  - Works the same way as the game's own traffic light option on the road tools.
  - The tool also remembers its choice on the junction. Lights you removed stay away when a road there is upgraded later; lights you added are left alone by the "Automatically add traffic lights" policy.
  - Junctions of tram tracks alone can be toggled too. Train and metro junctions have signals of their own, see Train Signals.
- Manual Traffic Lights (`Ctrl+Shift+N`)
  - Click a junction with traffic lights: it comes under your control with the lights it shows at that moment.
  - Every road shows a light for each way through the junction that exists there (left, ahead, right, U-turn) and one for its pedestrian crossing. Click a light to switch it between red and green.
  - A light that goes from green to red shows amber and then all-red first, exactly as the game changes its own lights.
  - The junction stays as you set it when the tool closes, and is saved with the city. The AUTO icon in its middle, or `Delete`, gives it back to the game.
  - Not on moveable bridges or crossings with a waterway, nor on a junction with a timed program.
- Timed Traffic Lights (`Ctrl+Shift+G`)
  - Click a junction with traffic lights; a window opens with its program.
  - On a junction under manual control the window offers *Make it a timed program*, which turns your manual setting into the first step of a stopped program.
  - Presets fill in a program in one click: *Opposite roads* (opposite roads go ahead together with the turn to the kerb side, then their turns across the road get a protected step), *One road at a time* (split phasing), or an empty two-step program. *Add pedestrian step* adds a step where every crossing is green and all vehicles wait (scramble), to either.
  - Steps: add, remove, move up and down, rename; each has a minimum and a maximum time in seconds. The step chosen in the window is shown on the junction, and its lights are switched by clicking them on the map.
  - Start and Stop; Test runs the program only while the junction is selected; Skip ends the current step now. Between steps the game's own amber and all-red phases run.
  - While a program runs or is in Test, the window follows it: the step that is on now is marked, and the map shows its lights. Click a step to stop following and edit it; Follow goes back to the running step. Following is on again every time you press Start or Test.
  - Removing a step, or the whole program with its button, takes two clicks: after the first, a red line tells you to click again, and nothing is removed if you wait more than a few seconds. A program keeps at least one step and can have up to 16. Removing the step that is on changes over to the next one the normal way: amber, all red, then green.
  - Adaptive timing: after its minimum a step ends as soon as its condition is met, and never later than its maximum. Each step has its own condition: *more wait on red than flow on green* (the usual one), *no vehicle flows on green*, *a vehicle waits on red*, *a vehicle flows on green*, or *no vehicle waits on red*.
  - Sensitivity, for the first of these conditions: from extremely long to extremely short green and red. The window shows how many vehicles wait and flow, counted on the last 60 m of each road into the junction and inside it. A step with the same minimum and maximum always runs its full time.
  - Times are game time: the program keeps pace with traffic at every game speed and stands still while the game is paused.
  - Groups: *Add junctions*, then click other junctions with lights; they switch together on one timeline. A junction without a program joins with every vehicle light red. One with a timed program, or a whole group, is merged with this one: missing steps are added, the times become the average, and the program is stopped so you can check it. Steps added, removed or moved are changed at every junction of the group; the lights are each junction's own. *Leave group* keeps the junction's program, stopped. A junction under manual control cannot join until it is made a timed program, and a junction in a group takes no preset and no pasted program until it leaves the group. When the leading junction loses its lights or is bulldozed, the next one leads.
  - Copy, Paste, Rotate: copy a program and paste it on a junction with as many roads (and as many train or metro tracks), road by road clockwise; the rotate buttons move every road's lights to the next road round.
  - `Delete` or *Remove* takes the program away, after a second press of either. A road removed from the junction drops its lights; a road added has red vehicle lights in every step until you set them, and its pedestrian crossing follows the vehicle lights if the program has automatic crossings.
  - Markers on junctions under manual control (amber) and with a program (blue stopped, green running).
  - Saved with the city. A program stays when other rules are changed at the junction and when its roads are upgraded.
  - Feature switch in City settings: off, every junction runs the game's own cycle; programs and manual settings are kept.
- In both light tools
  - Automatic pedestrian crossings: a crossing marked A follows the vehicle lights by itself and is green while no vehicle with a green light drives over it. Turns to the kerb side do not count, because they give way. In a timed program, an automatic crossing that would be red in every step is green in every step instead, so that people can get over the road. Click the A to set the crossing by hand in that step; *All automatic* in the Timed Traffic Lights window puts every crossing back, in every step; in Manual Traffic Lights, click the sign beside a crossing again. New programs start automatic.
  - Buses and trams: buses in a bus lane and trams on their own track can get lights of their own per direction, set for each step. Click the bus or tram sign behind a road's car lights, or, for every road of the junction at once, use *Own bus lights* and *Own tram lights* in the Timed Traffic Lights window. A lane has one light for everyone in it, so buses and trams that share a lane with cars follow the car light.
  - Level crossings: junctions with train or metro tracks can have a manual setting or a program too. Trains always go first: while one passes, road traffic and footpaths over the track wait. The program's clock runs on meanwhile, and the junction opens again at the step that is due by then.
  - Junctions with a manual or timed program keep their lights and the program. Only Manual and Timed Traffic Lights and the Clear traffic lights button of Adjust Roads take them away, unless Timed Traffic Lights is switched off for the city. A program also goes when a road change leaves a junction that cannot have lights, or a program with nothing green in any step.
  - On the posts: turns of one road with different lights each show on a traffic light of their own. TLM shares out the ones that stand there and adds missing ones on the same posts, one above the other.
- Arrows on traffic lights (option, on): a light shows an arrow when all the lanes it is for go the same way, and follows your lane arrows, lane connectors and light programs by itself. A light for lanes that go different ways stays round. Works on the game's own European and North American lights, not on those of asset packs.
- Remove all traffic lights (options, Maintenance): one button with a confirmation. Level crossings keep their signals, and so do junctions with a manual or timed program, unless Timed Traffic Lights is switched off for the city: then their lights and programs go too. It cannot be undone.
- Train Signals (`Ctrl+Shift+I`)
  - Signals stand by themselves where train or metro tracks branch, meet or cross, and before stations: red while a train is on the track ahead, green when it is free.
  - Click a junction of tracks, then a signal, to have the trains on that track wait there; click it again to make it automatic. The signals before a station are reached the same way: click the point of the track before the station. `Delete` makes every signal of the junction automatic.
  - A train that is too close to brake still passes. On a track driven both ways, trains wait before the whole stretch, and while one waits the trains the other way wait too.
  - The game has no signal model for tracks, so TLM uses the game's small traffic light in the style of your city.
  - Held signals are saved with the city. Switch in City settings, Features: off, the signals are taken down and no train is held.
- Junction Restrictions (`Ctrl+Shift+J`)
  - Select a junction; a row of icons appears across every road entering it, one per rule that applies there.
  - Pedestrian crossing per approach: remove the one the game built, or add one where it built none.
  - U-turn per approach: ban the one the game built, or allow one where it built none. Offered on two-way roads; on a road whose median stays closed at the junction, allowing it has no effect.
  - Lane change while going straight on: lets traffic move one lane sideways inside the junction. Off unless you switch it on.
  - Turn on red: at junctions with traffic lights, turning traffic may go on red when the way is clear. Near side (right, in right-hand traffic) on any approach with a road that side; far side only from a one-way road into a one-way road.
  - Drive into a blocked junction: traffic from that road no longer waits until there is room behind the junction. Not at junctions with traffic lights, and it makes no difference at a stop sign.
  - Icon rims show the state: grey = the game's own, red = banned by you, green = allowed by you.
  - With a city policy set (see City settings), grey means "the policy decides" and is drawn lit where the policy switches the rule on. A click on an untouched rule stores the opposite for that road, so you can ban it here under an "on" policy and allow it here under an "off" one; a second click takes your change back.
  - Where the node type of a junction decides a rule (see Junction shape), the click is refused and says so.
  - `Delete` resets the selected junction. What you changed stays marked on other junctions.
- Lane Connectors (`Ctrl+Shift+C`)
  - Select a junction, click an incoming lane, then click the outgoing lanes it may lead to.
  - A lane with connectors leads only where they go; a lane without keeps the game's connections.
  - Every existing connection is drawn: yours in the lane's colour, the game's thin and grey.
  - Lanes for bicycles alone have no markers and keep the game's connections.
  - Red marks a lane nothing leads into or out of, and a connector that could not be built. Dashed red curves are closed by a raised island (see Markings).
  - Tram, train and metro tracks have square markers. While you connect a track, the bright markers are the ones the game can lead it to; a bend that is too tight is refused. Between two-way tracks a connection counts in both directions.
  - On a lane that cars and trams share: click for cars, `Alt`+click for trams, `Shift`+click for both.
  - Stay In Lane (`Ctrl+S`): every lane and track straight ahead only; press again to cycle both directions, one, the other, none. Junctions of up to four roads.
  - `Delete` removes the junction's connectors.
  - Works on junctions, bends and points where the road changes. Not on roundabouts the game built.
  - Saved with the city. Connectors of a road that is bulldozed or changes its lanes are dropped.
- Lane Arrows (`Ctrl+Shift+A`)
  - Select a junction; each incoming lane shows a button for every direction a road leaves in: left, ahead, right.
  - Click a button to allow or ban that direction for the lane. A lane keeps at least one direction.
  - Button colours: blue = set by you, pale = the game's, hollow = off, orange rim = the lane has lane connectors (those decide, and the lane is locked here).
  - A direction no lane allows is closed to that approach. A U-turn needs the arrow on its side and is never added.
  - Not on roundabouts the game built; a click on one is refused with a message.
  - `Delete` removes the junction's arrows.
  - Arrows are kept when another road of the junction changes; they are dropped only when the lane's own road is bulldozed or changes its lanes.
  - Where your arrows leave no lane turning left (or right) although a road leaves that way, the game puts up its own "no left turn" ("no right turn") sign at that approach. Existing junctions get it the next time something changes there.
- Dedicated turning lanes (in Lane Arrows)
  - `Ctrl+D` gives every approach of the selected junction separate lanes for turning and for going straight on; `Alt`+click a lane's button does one approach.
  - Press again for the next layout; after the last, back to the game's arrows.
  - As a city policy, for every junction at once (see City settings).
- Priority Signs (`Ctrl+Shift+P`)
  - Select a junction; an icon appears on every road entering it.
  - Click an icon to cycle: no sign, priority, yield, stop.
  - A yield or stop sign gives the roads still without a sign the priority sign.
  - Grey icons show the game's own rule where you have set nothing (none, yield or stop); coloured icons are your signs.
  - The game puts up the matching sign posts and stop lines itself.
  - `Delete` removes the junction's signs. Your signs stay marked on other junctions.
  - Not on junctions with traffic lights or level crossings (signals decide there, unless the city policy lets signs count at lights), nor on roundabouts the game built. Adding traffic lights to a junction removes its signs, unless that policy is on.
  - Along a road. `Shift`+click a sign icon: that road gets priority and every side road yields, at each junction along the street the road belongs to (the street as the game names it). `Shift`+`Ctrl`+click: stop signs on the side roads. Rings show the junctions while `Shift` is held. Junctions with traffic lights are skipped, and so are the two ends of the street.
  - In a North American city the icons show the yield sign as it looks there (red triangle, white centre) and priority as a through-road pictogram, since there is no priority diamond. Icons only; the sign posts are the game's.
- Speed Limits (`Ctrl+Shift+L`)
  - A small window opens with the tool: pick a speed, then click a road, a track or its icon on the map to set that limit.
  - Every road and track near the camera shows its speed: grey = the road's own, green = the city's default for its type, red = set by you.
  - Road or lane: the Road / Lane buttons choose whether a click sets every lane or one lane. Hold `Ctrl` to switch for a moment. In lane mode the road under the cursor shows one icon per lane; click the lane itself or its icon.
  - Shift+click applies to the whole stretch between two junctions. Rings show the stretch while `Shift` is held.
  - Shift+Alt+click applies to the whole named street, the street as the game names it, in road and lane mode. Rings show it while the keys are held.
  - Road type, the third mode button: click a road to make that speed the city's default for every road of its type that has no limit of its own. Road's own in this mode removes the default again. The roads change over the next few seconds. Saved with the city; it survives a change of your mod list and an edit of the road in Road Builder.
  - No limit: vehicles run at their own top speed (meant for high-speed rail).
  - Road's own removes your limit.
  - km/h or mph, switched in the window or in the options. Speeds on offer: 10–140 km/h in tens, 5–90 mph in fives.
  - The numbers are the ones on the game's speed signs: a road shown as 40 gets the 40 sign.
  - The icons and the window take the look of the city's signs: round in a European city, upright in a North American one, whatever the unit. In a North American city with mph the speeds on offer are the numbers on its sign posts (25, 30, 35, 45, 55, 65, 70, which stand for the game's 30, 40, 50, 60, 80, 100, 120 signs) plus 40, 50 and 60 as plain conversions, so what you pick is what the sign post shows. Elsewhere mph is a plain conversion.
  - Keys: `=` and `-` step the speed, `/` picks no limit, `Delete` picks the road's own speed.
  - Works on roads and on train, tram and metro tracks. A tram track inside a road takes the road's limit, unless you give its lane a limit of its own in lane mode. The window has an Underground button next to the key for the underground view.
  - Vehicles already on their way over a road whose limit you changed are sent for a new route from where they are.
  - The game does the rest from the limit: its speed signs where the speed changes, route planning (slower roads are less attractive), and district speed policies on top.
  - Saved with the city. A limit survives the road being cut by a new junction and being upgraded to another road type; limits on single lanes are dropped when an upgrade changes the lanes.
- Parking Restrictions (`Ctrl+Shift+K`)
  - Every road side with roadside parking near the camera shows an icon. Click the icon, or that side of the road, to ban parking there; click again to allow it.
  - Shift+click does that side along the whole stretch between two junctions. Rings show the stretch while `Shift` is held.
  - Applies at once: cars parked there move to the nearest free space (or are put away until their owner needs them, when there is none in reach); drivers already heading there look elsewhere; nobody is routed there to park.
  - Taxis and other vehicles can still stop at the kerb to let people in and out.
  - Roads without roadside parking have no icons. With the eye button on, only the bans are shown.
  - Saved with the city. A ban survives the road being cut by a new junction.
  - Keeps working when the lane tools are switched off with the emergency setting (see Compatibility and safety).
- Vehicle Restrictions (`Ctrl+Shift+V`)
  - Point at a road: it shows a row of vehicle icons for each direction. Click an icon to ban that kind of vehicle there; click again to allow it.
  - The kinds: cars (with motorbikes), taxis, buses, trucks (delivery and work vehicles), services (road maintenance, garbage, post, hearses), emergency (ambulance, fire, police), and bicycles where bicycles may ride.
  - Cars and trucks have a step in between, *discouraged* (yellow): they stay away unless their trip starts or ends there or there is no other way. The game's rules behind it are wider than the icons: discouraged cars also covers goods deliveries, bicycles, hearses and park maintenance; discouraged trucks covers all goods deliveries and most other large vehicles. The other kinds can only be allowed or banned.
  - A row covers the lanes of one direction that lie side by side and are alike. A bus lane, a bike lane that stands alone, or any lane of another type, has its own row; a bike lane beside the other lanes belongs to their row.
  - Shift+click does the same along the whole stretch between two junctions.
  - A ban is absolute, not a penalty: a banned vehicle is never routed over those lanes, so it cannot reach buildings that are only on that road either.
  - Private street, the house icon past the end of the rows: no through traffic. Vehicles stay away unless their trip starts or ends there; residents, visitors and deliveries still drive in. Click for the road, Shift+click for the stretch, Shift+Alt+click for the whole named street.
    - It is a strong discouragement, not a wall: vehicles still come through when there is no other way or only a very long one.
    - Taxis and buses count as through traffic, so a bus line without a stop there goes around. Police, fire engines, ambulances, garbage trucks, post vans, road maintenance and bicycles always pass.
  - Vehicles already on their way over lanes you just restricted are sent for a new route from where they are; vehicles elsewhere keep theirs.
  - A red marker shows every road with restrictions, a blue house every private street.
  - Saved with the city. Survives the road being cut by a new junction. Restrictions are dropped when an upgrade changes the road's lanes; a private street stays.

### Routes and roundabouts

- Roundabout builder (`Ctrl+Shift+O`)
  - Press on a junction, drag outward until the ring has the right size, and let go: a finished roundabout is built, with the roads joined to it. Or click the junction, type the radius in the window and click again. Also on a bend or the end of a road.
  - Radius from 12 to 80 m. You see the game's own preview before anything is built.
  - The window suggests a one-way road for the ring that suits the roads at the junction; pick any other one-way road from the list. Height: *Level* with the junction, or *On the ground* for places that are not flat.
  - What lies inside the ring goes, other junctions too. Roads that lead out of it are cut at the ring and keep their settings; what the junctions that go had set is removed and counted in a message.
  - It is set up in the same action: yield signs on the entries, lane connectors that lead each lane round or to its exit, no traffic lights, no crossings over the ring, no parking on it, and a painted red apron along the inner side where the ring's road has room for one. The Roundabouts policies in City settings change what it gets, and each part can be changed with its own tool afterwards.
  - Refused with a reason where a road would become too short, too long or too steep, where a dead-end road would end inside the ring, where a track meets the junction, and next to tunnels, bridges of fixed pieces and roads of buildings.
- Adjust Roads (`Ctrl+Shift+R`)
  - Click a road: the stretch between its two nearest junctions becomes the route (it also ends where the road type changes). `Shift`+click: the whole street, as the game names it.
  - Drag the round handle at either end along the road to make the route longer or shorter, or click a road at either end to add its stretch there and the first or last stretch to take it off again. The route is drawn along the roads and its junctions get a ring; what a click would do is shown under the cursor (green add, red take off, white new route, orange not possible).
  - Pin a route to save it with the city under a name; pick it again, rename it or take it off the list later. Pinned routes follow when their roads are split, joined or replaced; where a road is lost they become shorter or fall into pieces, and a message says so.
  - Street name: type a name to rename the street from the window. The game names whole streets only, so the new name also shows on the part of the street that is not on the route.
  - The window lists the route (street name, length, roads, junctions) and one button per bundle. A bundle's button is lit while everything it sets is in place on the route; a click then removes it again, giving those rules back to the game, also where you had set the same rule by hand.
  - Side roads yield / Side roads stop (priority route): priority on the route, yield or stop signs on every side road, at each junction along it.
  - High-priority road: side roads yield; no pedestrian crossings over the route (those over side roads stay); no lane changing inside the junctions for traffic on the route; traffic on the route may drive into a blocked junction; no turns across the other direction, out of the route or into it, and side roads lead only to the near side, so they cannot go straight across either. Where the route meets a roundabout, the roundabout has priority.
  - Roundabout rules, for a closed ring of one-way roads or an open part of one: entering roads yield and keep a blocked ring clear, while traffic on the ring may drive into a blocked junction; each exit gets a lane of its own and the other lanes stay in lane round the ring, where the ring has two lanes or more; no crossings over the ring; no parking on it.
  - What these two bundles do is decided by the High priority roads and Roundabouts policies in City settings.
  - Speed limit for a ring, from its radius, shown on the button before it is applied, rounded down to a speed the Speed Limits tool offers; only offered when it is lower than the normal speed of the ring's road types; a limit you have already set on them does not count.
  - Clear the route removes every TLM rule on the route's roads and at the junctions along it; Clear traffic lights gives their traffic lights back to the game (manual settings and timed programs go). Both ask for a second click.
  - Junctions with traffic lights, level crossings and roundabouts the game built are left out of the signs and the high-priority road. Parts whose tool is switched off for the city are left out. The window says what was changed and what was skipped, and why.

### Network editing

- Edit network (`Ctrl+Shift+E`): changes roads that are already there. A window has a button per mode. Every mode shows first what it will do, and says why when something is not possible. Tunnels, bridges made of fixed pieces and roads whose asset is missing are refused by nearly all of them.
- Building and joining
  - Add node: click a road to put a node there; the road is split in two.
  - Remove node: click a node between two roads of the same type; they become one road, free of charge, whichever way the two were drawn. Not for junctions, for roads with different upgrades, or for one-way roads that point at each other.
  - Connect: click two road ends or junctions to build a road between them. *Curve* leaves and arrives in the direction of the two ends; *Loop* climbs or drops in a circle with as many turns as its slope needs, with a radius from 15 to 300 m, to either side.
  - Parallel: click the first and the last node of a stretch to build a second road beside it, left or right, 1 to 240 m away. The new road is not joined to roads it touches.
  - Intersect: click where two roads cross without a junction, and one is made there. The two roads may be up to 2 m apart in height.
  - Connect takes the type of the road you start from and Parallel the type of the road it runs beside, piece by piece; or pick any road type from a searchable list.
- Arranging nodes that are built already
  - Even slope: click the first and the last node of a stretch; the nodes in between get heights on one even slope and stay where they are on the map.
  - Line: the same, but the nodes move onto the straight line between the two and keep their heights.
  - Circle: click the nodes of a ring of roads, and they move onto a circle. Junctions are spread evenly.
  - Side roads at the moved nodes come along, and all settings and drawings stay. *Undo last change* takes back the last one.
- Changing nodes and roads
  - Join nodes: click the node that goes, then the node that stays; the roads of the first move to the second and the road between them is removed. At most 200 m apart and 8 roads at the new junction.
  - Split node: click a junction, the roads that move, and the place for their new node; a short new road, of a type you pick, joins the two. The new node lies on the ground; hold `Shift` to give it the height of the junction.
  - Flip: a click turns a road round. A one-way road runs the other way; a road with different sides swaps them.
  - Settings of the roads that move go along. Lane connectors and other settings that no longer fit are removed, and a message says how many.
- Unlock: roads that belong to a building
  - A click makes such a road an ordinary one that every tool can change. Rings show which roads and nodes go; hold `Shift` for all roads of the building that can go. The road then stays when the building is moved or removed, and the city pays its upkeep.
  - A road on the building's own lot has to stay the building's: the game keeps the lot for the building alone. A click there opens the building's roads to TLM instead, and the other modes of Edit network, Junction shape and Road dressing then work on them. Click again to close them; what you changed stays.
  - The game builds such opened roads anew when the building levels up, finishes construction or is replaced. Your changes on them are lost then, and a message counts the settings.
  - Roads the building cannot do without stay locked: its only road connection, roads its parking spaces are on or reached from, and parts of a dam.

### Junction shape

- Junction shape (`Ctrl+Shift+H`): click a junction, and a window lists its roads. Pointing at a row rings that road on the map. Every value has a button that puts it back; `Delete` or *Reset junction* resets all of it.
- Per road end:
  - Offset: how far the road sits back from the junction, up to 100 m. The smallest distance is set by the game: what the crossing roads need.
  - Shift: sideways, up to 20 m.
  - Rotation: turns the end of the road and its edge, up to 80 degrees.
  - Slope: how steeply the road leaves the junction, up to 89 degrees. Or *Own slope*, *Flat*, or *Meets main road* for a side road at a sloped junction.
  - Stretch: the width of the road end, from 1 to 200 percent; lanes and lines go along.
  - Twist: tilts the road end sideways, up to 89 degrees. The beams of its pillars and the vehicles on it tilt too; trams and trains stay upright.
- Whole junction
  - *Make flat* levels it; *Make sloped* lets it follow the slope of its main road, and the side roads tilt to meet it.
  - Line up roads: select one or two roads and line up their left or right edges. *Cut straight* cuts road ends straight across.
  - Shift along the road, where two roads meet: lead the shift evenly from the next nodes or the next junctions, or make it the same everywhere up to the next junctions.
- Node type: says what the junction is for, and which values you can set. The window offers the types its roads allow.
  - *Middle*: the roads run on without the surface of a junction. Where you choose it yourself, there are also no pedestrian crossings and no U-turns, and no traffic lights where two roads meet in a line.
  - *Bend* and *Stretch*: a corner or a change of width in one road, or two road types in a line, without the surface of a junction. The game leads kerbs and medians over the same way for both. No crossing, U-turn or traffic lights.
  - *Crossing*: a pedestrian crossing in the middle of a road.
  - *U-turn*: a place to turn round, with the median opened. It needs Junction Restrictions switched on and lanes built by TLM, and it is refused where the road type keeps its median closed at junctions too.
  - *End*: where a road ends. *Custom*: everything is yours to set.
- Roundabouts the game built, level crossings and junctions of a fixed size cannot be shaped: the game keeps them flat. Nor can roads made of fixed or straight pieces, roads with another network built into them, and the place where a road leaves the map.
- Saved with the city. The values stay with their roads through splits and joins.

### Roads with a turn lane

- Seven two-, four- and six-lane roads with a turn lane in the middle, in the road menu next to the road each is made from. The two- and four-lane ones also come with parking spaces or angled parking.
- Vehicles of both directions pull into the middle lane and wait there to turn across oncoming traffic into side streets and driveways, while the traffic behind them drives on. At junctions the lane only leads into that turn.
- The lane has the lines it needs: yellow in a North American city, white in a European one.
- A stretch shorter than about 50 m between two junctions has no room for waiting vehicles; they turn from the normal lanes there.
- An existing road has to be replaced with one of these types to get a turn lane.
- Option "Roads with a turn lane" (on): off takes them out of the menu; those already in a city stay and keep working. A city that has them needs TLM: without the mod the game does not know these roads.

### Road dressing and signs

- Road dressing (`Ctrl+Shift+D`): changes what stands along a road, without a new road type. Choose a page in the window, then click a road. Shift+click does the stretch between two junctions, Shift+Alt+click the whole named street; pillars and signs are changed one at a time. Rings show what you changed, and each page has a reset. Not on paths; streetlights and sides not on separate tracks either, but wires and pillars of tracks can be changed. Roads of a building first have to be unlocked or opened with Edit network.
  - Streetlights: any installed model, or the road's own; on the left, right, both sides, staggered, on the median or none; 5 to 100 m apart. Lights at the junctions of the road take the same model. They light up like the game's. Not in tunnels.
  - Pillars: click a pillar of a bridge or an elevated road to move it along or across the road, give it another model of the same kind, or remove it. Pillars with a fixed place cannot be changed, and one that stands on a road below cannot be moved.
  - Sides: a guardrail, a fence or the game's sound barrier along the left side, the right side or both. The sound barrier also lowers the noise; the game has it only for roads on the ground, and not for every road type. None of these in tunnels.
  - Wires: hide the overhead wires of trams and trains, their poles, or both. Trams and trains run as before. For the whole city there are two policies in City settings.
  - Signs: see below.
- Road signs, put up by themselves
  - Before every highway exit, which is a ramp leaving a highway that goes on (ordinary junctions, forks of equal roads and a change of road type get none): boards that show where the exit leads, what comes next along the highway, and an arrow for each lane, read from your lanes as they are connected. They hang from a gantry over wide highways and from a single post over narrow ones, and stand beside highways with traffic in both directions, where the board has one arrow for each way to go instead of one for each lane. Further ahead another sign gives the distance, where there is room.
  - At the exit: the small exit sign, on the open ground between the two roads, or beside the highway before the split where they still share one surface. No sign, post or gantry leg stands on a road; where there is no room, there is no sign.
  - At junctions where streets with different names meet: a post with a plate along each street, or the plates on one of the game's larger traffic lights where one stands at that corner. The game's own street signs there, which all show the same made-up name, are hidden.
  - American or European by the theme of your city, or the style you pick in the options: green boards with exit numbers and miles, or blue boards with metres.
  - Options: a switch for each of the three kinds, the number of signs (Few, Normal, Many), the style, and the distance up to which signs are drawn. A switch for all signs per city is in City settings, Features.
  - To change one sign, open the Signs page of Road dressing and click it: type another text or hide it. Saved with the city.

### Info views

- Two views in the game's own info view list.
  - Parking: how full the parking along roads and in lots, garages and other buildings is, and where you banned it.
  - Transit access: how far it is on foot from each building to the nearest stop of any kind of public transport, along sidewalks, paths and crosswalks, in five steps from under 200 m to over 800 m. Taxi stands do not count.

### City settings

- A button at the end of the tool box (only while a city is loaded) opens the City settings window: four tabs, dragged by its title bar. What is set here belongs to the city and is saved with it; a city saved before this existed loads with every tool on and every policy at its default.
- Policies tab: city-wide rules that the tools override per junction or road. A change takes a few seconds to spread over a large city. The default is in brackets.
- At junctions
  - Automatically add traffic lights (on): off means junctions the game would give lights are built without them, and existing ones lose the lights nobody chose. Lights added with the tool stay, and so do those of a light program, unless Timed Traffic Lights is switched off; level crossings and moveable bridges keep their signals. A road-tool preview can still show lights that the built junction will not have.
  - Priority signs count at traffic lights (off): lets Priority Signs work on junctions with lights, and adding lights no longer removes the signs. The lights still decide who may go; the signs decide who gives way between movements that have green together, such as a turn across oncoming traffic. Nobody halts at a stop sign there.
  - Dedicated turning lanes (off): every road entering a junction gets the first turning-lane layout, where it has at least two lanes and two directions. Your own lane arrows and lane connectors win. Not on highways.
  - U-turns at junctions: as built (the default), never, or always (wherever the road is two-way and its median allows it). Dead ends keep their turnaround.
  - Lane changing while going straight on (off).
  - Turn on red (off), and Turn on red, across the road (off; only from a one-way road into a one-way road).
  - These apply at real junctions, not where a road only bends or changes type. The last four belong to Junction Restrictions and rest while that tool is switched off.
- On roads
  - Private cars and trucks may not use bus lanes (off): the game only discourages private traffic from bus lanes; with the policy on, cars, delivery and work vehicles never use them. Taxis, buses, service and emergency vehicles keep their access. Vehicles already on their way finish their trip. Belongs to Vehicle Restrictions and rests while that tool is switched off.
  - Reckless drivers: Path of Evil (10%), Rush Hour (5%), Minor Complaints (2%) or Holy City (0%, the default). That share of the drivers does not stop for red lights, stop signs and yield signs and goes far over the speed limit (trucks only while Individual driving styles is off). Level crossings, your bans and your lane connectors still count for them; buses, emergency vehicles, trams and trains always drive as they should. They cannot be made to drive into a full junction or to brake harder than their vehicle can: the game does not allow either.
  - Individual driving styles (on): every driver keeps to a speed of its own, 80 to 130 percent of the limit for cars and 75 to 100 percent for trucks, and speeds up and brakes to match. Buses, police cars, fire engines, ambulances and bicycles drive as the game has it.
  - Hide overhead wires, and Hide the poles of overhead wires (both off).
- On highways
  - Less lane swapping (on): vehicles stay in their lane until their route needs another one, the lane ends or a slower vehicle holds them up.
  - Move over early for an exit (on), with the distance from 100 to 1000 m (400): vehicles change to the lane they need well before their exit or a split, not all at the same spot.
  - Keep to the slow lane (on): cars keep right (left in left-hand traffic) except to pass; trucks always do and never pass, unless Heavy vehicles prefer the outer lanes is on. Buses and emergency vehicles are left alone. It includes Less lane swapping, which makes no difference of its own while this is on.
  - Heavy vehicles prefer the outer lanes (off): trucks keep to the slow side whatever cars do, but may pass a slower vehicle.
  - Fixed lanes where highways split and merge (off): each lane leads on into its own lane, the outer lanes take the exit, and a ramp gets a lane of its own where there are enough. Only where one-way highways meet without traffic lights or priority signs. Your own lane arrows and connectors win.
- High priority roads: what the High-priority road bundle of Adjust Roads does. Pedestrians may cross the main road, allow turns across the main road, side roads may enter a blocked main road, stop signs on the side roads (all off).
- Roundabouts: what the Roundabout builder and the Roundabout rules of Adjust Roads do.
  - On: no crossings over the roundabout, stay in lane inside it and right before it, lanes of their own for the exits, priority signs, yielding traffic keeps a blocked roundabout clear, no parking on it.
  - Off: no crossings and no parking on the approaches, and a realistic speed limit.
  - These two groups count for what you set up from then on; roads set up earlier keep their rules.
- In case of emergency
  - Emergency vehicles ignore lane connectors (off): on a call, police, fire engines and ambulances may take the connections your lane connectors and lane arrows removed. U-turn bans and vehicle restrictions still apply to them.
- Features tab: one switch each for Junction Restrictions, Lane Connectors, Priority Signs, Speed Limits, Parking Restrictions, Vehicle Restrictions, Timed Traffic Lights (which also covers Manual Traffic Lights), Train Signals and Road signs. The other tools have no switch.
  - Off: the tool leaves the tool box, its hotkey does nothing, its changes are not shown on the map, and the game behaves as if its rules were not there. Nothing is deleted. Road signs has no button of its own: off, the signs are taken down and the game's own street signs are back, and Road dressing stays in the tool box.
  - On again: the rules apply as before. Either way the change is immediate.
  - Pedestrian crossings changed with Junction Restrictions stay when that tool is switched off: they are part of the road, like crossings changed with the game's own road tools.
- City tools tab
  - Vehicle despawning (on): off, the game no longer removes traffic that is stuck in a jam. While it is on, you can tick which kinds of traffic may be removed from a jam.
  - Remove traffic by kind: tick the kinds, on their way or parked, and *Remove now* takes them out of the city once.
  - Reset stuck vehicles: gives a new route to one vehicle of each circle of vehicles that block each other, and to every vehicle the game itself counts as stuck, and removes only those of them that still cannot move. It takes about half a minute of running game, shows both numbers, and also works with despawning off.
  - Both buttons ask for confirmation first.
- Maintenance tab: each button that changes or removes something asks for a second click, and a line reports what was done.
  - Clear traffic: removes every vehicle on the move, including trains, trams, metros, ships and aircraft. Parked vehicles stay; traffic comes back by itself.
  - Remove parked vehicles: citizens' parked cars and bicycles. Owners get a new one when they next need it; service vehicles in their buildings stay.
  - Reset all traffic rules: removes every lane connector, lane arrow, priority sign, junction restriction, speed limit, parking ban, vehicle restriction, private street and held train signal, and gives crossings and traffic lights back to the game, including those changed with the game's own road tools. Junctions with a light program keep their lights and the program, unless Timed Traffic Lights is switched off. Crossings and U-turns that come with a node type stay. Takes a few seconds in a large city.
  - Reset all markings: everything made with the marking editor, on junctions and on roads, city-wide: lines, fills, symbols, moved dots, hidden or repainted game lines, the hide switches and your defaults per road type.
  - Export or import (*Export or import...*): everything TLM saves with a city in one file, in any folder and under any name you choose.
    - It holds the rules of junctions and roads, manual and timed light programs, markings, junction shapes, road dressing, changed signs, pinned routes, buildings whose roads you opened to the tools, the City settings and the defaults for road types. The Mod folder button picks `ModsData/TrafficLanesMarkings/Cities`, whose files are listed in the window; before an existing file is replaced, TLM asks.
    - Open a file from any city for import: a list shows, kind by kind, how much of it has its place in this city. Pick what to import. What the file has for a junction or road replaces what of the same kind is there; junctions and roads that are not in the file stay as they are, and what has no place here is left out and counted.
  - New cities: *Use these settings for every new city* saves this city's policies, switched-off tools, city tools and defaults per road type. Every city you start from then on begins with them; cities you already have are not touched. A button clears them again.
  - Export and Import of the traffic rules alone, to a text file per city name in `ModsData/TrafficLanesMarkings/TrafficRules` under the game's user data folder. Import finds each junction and road by position and road type, applies what matches, skips the rest and reports both counts. Where the file has a rule for the same lane, road or junction it replaces yours, except that its lane connectors are added to the ones a lane has; all other rules in the city stay. Manual and timed light programs are not in this file: use Export or import for those.
  - Export markings and Import markings: the same for the marking editor's work, to a text file per city name in `ModsData/TrafficLanesMarkings/Markings`. Import puts the markings back on every junction and road it finds, the same way round. One that already has markings of yours, a junction that has a different number of roads now, or one where nothing of its markings fits any more, is left alone and counted as skipped. Your defaults per road type go with them; import adds one only where the city has none for that road type.

### Markings

- Marking editor (`Ctrl+M`): click a junction and draw. The panel switches between Lines, Area and Symbols.
  - Lines between anchor dots, with adjustable curvature. Styles: solid, thick solid, dashed (short, normal, long), double solid, double dashed (even and uneven), solid + dashed; yellow solid, dashed, double solid and solid + dashed; narrow 10 cm lines in white and yellow; blue solid and dashed; curb; stop line; shark teeth (give way); zigzag; and pavement, a raised strip that traffic still drives over.
  - Colour, width and more, for the next line and for every line you have drawn: any colour, a width from 5 cm to 10 m, and the settings of the style, such as the lengths of dashes and gaps, the distance and the sides of a double line, or the size and angle of teeth. Paint can be made see-through, cracked or worn.
  - Lines split where they cross; each part has its own style and can be hidden.
  - To remove a line, draw it again between the same two dots, or delete it in its row in the panel. A fill can be hidden or deleted in its row.
  - Anchor dots on every lane boundary, on the carriageway edge, and in a second row 8 m before the junction.
  - Move a dot sideways, up to 5 m: drag it with the mouse (`Shift` for steps of 10 cm; close to its own place it goes back to it; right-click or `Esc` cancels), `Ctrl` + mouse wheel on a dot, or the number field for the dot you picked as a line's start. Lines and fills on it follow; saved with the city.
  - Area fills over a polygon you outline: junction box, white or yellow stripes, green bike lane, red bus lane, concrete, grass, sand, pavement, tiles, asphalt.
  - The corners of a fill can be anchor dots, the kerb corners of the junction and the places where your lines cross. A side between two points on the same line follows that line's curve.
  - Stripes, grid and chevron fills, painted with any painted line style, at an angle (against the area's longest edge) and spacing you set in the area's row.
  - Hide the game's markings per junction; reset a junction. As soon as you draw a line at a junction, the game's own markings inside it are hidden by themselves; the switch hides them without any line of yours.
  - Pin favourite styles to the top of the style lists.
  - Keys: `Y` next line style, `A` area mode, `U` next fill, `T` symbols.
- Objects along a line: four more line styles put real objects on the line instead of paint, at a junction or along a road.
  - Props, trees and bushes, decals, and fences or other networks (guardrails, walls, hedges, kerbs). Search the list of everything you have installed, asset packs included.
  - Set the distance or stand them end to end, and the shift beside the line, turn, lean, height, size, chance, colour, fewest and most, and what stays free at the ends. Many of these can be a range, by chance or in order along the line. Decals and networks have settings of their own.
  - An object that does something elsewhere, such as a mailbox or a bus stop sign, only stands here. Trees are grown up and do not age. The wind cannot be switched off for single trees: the game has one wind for the whole map.
  - If an asset is missing, the line and its settings stay, and the objects are back when you install it again.
- Symbols and texts on lanes (`T`): pick one in the panel and click a lane; it points the way the traffic drives and fits the lane.
  - Speed numbers, BUS, a bicycle, arrows straight on, left, right, straight on and left, straight on and right, left and right, a U-turn arrow, and a short text of your own (letters A to Z, digits and spaces, at most 10), in white or yellow.
  - Click a symbol to change it, its distance from the junction or the end of the road, or to delete it.
  - They are paint only: a speed number sets no limit, and an arrow sets no lane. Use Speed Limits, Lane Arrows and Lane Connectors for that.
- Raised islands: a fill of its own kind, a real raised block with a kerb. Looks: pavement, grass, gravel, ruined and cliff; the height (0.05 to 1 m), the kerb width and the corner radius are yours to set.
  - It is real for traffic: junction lanes that cross an island are closed and listed in a message, and open again when you move or remove it. Before a lane loses its only way on, TLM asks. Pedestrian crossings stay open.
  - When a junction changes later, newly closed lanes are listed in the "Road changed" notification, and a lane's only way on stays open over the island. When a road changes so that a lane, parking or a driveway lies under an island along it, that island is removed and counted there.
  - While the game or another mod builds the lanes, an island is drawn but closes nothing: vehicles drive over it, and a message says so.
  - Along a road an island may only stand where nothing drives, such as a painted median or a shoulder: a lane cannot be closed in the middle of a road.
  - The same goes for an island at a junction that reaches onto one of its roads: over a lane, a track, parking spaces or the way to a driveway there, it is refused with a message.
- Crosswalk styles, per road of a junction, under "Roads at this junction": the game's own, none, or zebra, zebra with studs, double zebra, ladder, parallel lines, solid or chess board.
  - Only the paint changes: people still cross there, also with None. It works on a crosswalk split by a median. Hovering a row shows the road on the map.
  - Your choice is kept if the road loses its crosswalk and gets it back.
  - Set crosswalks back to the game's own, or use Reset all markings, before you remove the mod: otherwise the game's paint stays hidden there until that road is rebuilt.
- Markings along a road: in the marking editor, click a road instead of a junction. From a selected junction, click a road further out to switch to it.
  - The panel lists every line the game paints along the road. Leave each as the game paints it, hide it, or repaint it in any painted line style, with its own colour and width. Hovering a row shows the line on the map.
  - One switch hides all of the game's markings on the road.
  - Anchor dots every 8 m down the road, on every lane line and both kerbs. Draw lines, fills and objects between them, and place symbols, as at a junction. A line along the road follows its bend; a line across it is straight.
  - Hold `Shift` while making a change to repeat it along the stretch to the next junctions: a hidden or repainted line, the whole-road switch, a line you drew, a fill you closed. Roads in the stretch whose lanes do not match are skipped, and the panel says how many roads were changed and how many skipped.
  - Markings stay with the road when a new junction cuts it; what crosses the new junction goes.
  - Reset a road with one button; it asks for a second click.
- Default markings per road type
  - Set up the lines of one road, then press "Make default for this road type" in the panel: every road of that type in the city without a setting of its own is painted the same way, the ones already there and the ones you build later. The roads change over the next few seconds.
  - It works line by line, for any road type: the game's, Road Builder's, or one from a pack. A line you set on a road always wins on that road.
  - A line that follows the default says so in its list. Pick The game's own there to keep the game's paint on that one road.
  - "Clear default for this road type" takes it back. Saved with the city, and it survives a change of your mod list: a default for a road type you do not have waits until it is back.
  - A default follows its line on upgraded roads, also where an upgrade moves the middle of the road. Where a bridge or an upgraded version has no such line, the game's paint stays.
  - Lines, fills and symbols you draw, and the switch that hides all of the game's markings on a road, are not part of a default.
  - When you edit a road in Road Builder, its default goes along.
- Default markings from road packs
  - A road pack can bring defaults for its own roads or any other road type. You do nothing: they apply when the pack is active, and your own defaults and settings win over them.
  - TLM can also carry defaults for road packs that bring none. Those come last: a pack's own file wins over them, and so does everything of yours. For a road you do not have they do nothing.
  - Your own files go in `ModsData/TrafficLanesMarkings/RoadTypes` under the game's user data folder, as `.txt` files. They win over a pack's. They are read when a city loads and when you open the marking editor.
  - For pack authors: put a text file whose name ends in `.tlm.txt` next to the pack's `.cok` file, not inside it. The game's own share window only uploads the `.cok`, so such a pack has to be published with the modding toolchain. Example, a two-lane road without its centre line:

    ```
    TLM road defaults
    version 1
    roadtype RoadPrefab Small Road
    roadline 0 hidden
    ```

  - `roadtype` is the kind and the name of the road prefab. `roadline` is a line's distance from the middle of the road in metres, negative to the left and positive to the right as seen along the road in a city that drives on the right, and then `hidden`, `game`, or a line style such as `YellowDashed`. After a style can come its look, such as `colour=FF8800;width=0.25`.
  - The easy way to get these lines right: set the default in a city, use Export markings in City settings, and copy the `roadtype`, `roadline` and `roadsection` lines from that file. A `roadsection` line is for a line that only an upgraded road has.
  - To test a file before you publish the pack, put it in a folder of its own in `Mods` under the game's user data folder. It wins over the files of subscribed packs, and your own files in `RoadTypes` win over it.
  - One file serves both driving sides: where the game mirrors a road in a city with left-hand traffic, the defaults are mirrored with it.
- Copy and paste (in the marking editor, on a junction or a road)
  - Copy (`Ctrl+C`) takes the selected junction's or road's lines, fills, symbols and moved dots and its vanilla markings switch. From a junction also each road's crosswalk style; from a road also how each of the game's lines is drawn.
  - Paste (`Ctrl+V`) puts them on another junction or road: road by road clockwise and dot by dot across each road. Anything with no matching dot or lane is skipped, and the panel says what was pasted and what was skipped.
  - The paste lands the way round that fits the most lines and fills. The rotate buttons (Flip on a road) turn it to the next way round that fits, until you change the junction or road by hand.
  - A junction or road that already has markings asks for a second press before they are replaced. One that none of the copy fits is left as it is.
  - On a road of a different length, markings keep their distance from the nearer end of the road; on a shorter road the middle of the copy is left out. When both ways round fit equally, the copy keeps the direction it had on the map.
  - A road's copy that only changes how the game's lines are drawn lands the way round that matches the most of the road's lines. If none match, either way round, nothing is pasted and the road keeps its markings.
  - A junction's copy goes on junctions, a road's copy on roads. The copy is kept until you close the game; both keys can be changed in the options.
- Presets
  - Type a name and press Save as preset: the selected junction's or road's markings are kept under that name. The panel lists junction presets for a junction and road presets for a road.
  - Click a preset to paste it, with everything Paste does: best fit, second press, rotate or flip afterwards.
  - Rename and delete from the preset's row; delete asks for a second click, and so does saving over an existing name.
  - Presets are shared by all your cities. Each is a small text file in `ModsData/TrafficLanesMarkings/MarkingPresets` under the game's user data folder, so you can back them up or pass them on.
- Templates
  - Save a line's style, curvature, colour, width and settings, or a fill's settings (fill style and kind; for stripes, grid and chevrons the line style, angle and spacing; for islands their look and sizes), under a name.
  - Click a template to draw the next lines or fills with it. Templates are also at the top of every line's and fill's style list, to set one you have already drawn.
  - Rename and delete; delete asks for a second click. Lines and fills made with a template stay as they are.
  - Templates are shared by all your cities, in `ModsData/TrafficLanesMarkings/MarkingTemplates.txt` under the game's user data folder.
- Automatic markings (options; changes show in the running city within a few seconds)
  - Kerb-side edge line on city roads with 3 m lanes, with a choice of style.
  - Yellow left edge line on one-way and divided roads in North American-theme cities.
  - Parallel parking lines with end ticks, each with a choice of style.
- Markings from traffic rules (option "Paint markings from traffic rules", on; applies at once)
  - A stop line across a lane that has to stop (stop sign, traffic lights), shark teeth across one that has to give way, where the game paints none itself. The game already paints these in most places; TLM fills the gaps.
  - A solid line from the second row of dots to the junction between incoming lanes that may not change lane inside it, where the city's lane-changing policy allows it elsewhere.
  - No parallel parking lines on a road side where parking is banned; they come back when the ban is lifted.
  - Automatic or manual per junction, in the marking editor. Junctions that already had hand-drawn markings start as manual, so nothing appears on top of your work; your own lines always win over an automatic item in the same place.
  - Painted lane arrows follow lane arrows and lane connectors by themselves, with merge arrows where your connectors join lanes and U-turn arrows where you allowed one. This does not depend on this option, nor on the automatic or manual setting of the junction.
- Line splitting (options): how short a split part of a line may be, how close to an anchor dot a crossing may split a line, how shallow a crossing still counts, and how close together crossings of the same two lines count as one. For junctions where crossing lines leave too many or too few parts.

### Compatibility and safety

- TLM checks at startup, and keeps checking while you play, whether another mod does the same job or switches off or changes a part of TLM. It then makes sure that only one mod builds the game's lanes, routes and road markings, and tells you which mod it is, if it can tell. Where you have a choice, it asks; your answers can be changed in the options, under Other mods.
- Who builds the lanes, next to Traffic or another mod that builds them: *The other mod builds them*, *TLM builds them*, or *Ask me*. Until you choose, the other mod does it. Letting TLM take over needs a restart; the other mod's lane tools and the lane rules made with it then do nothing.
  - With the other mod building the lanes, TLM still does: the marking editor and every marking feature, Toggle, Manual and Timed Traffic Lights, Train Signals, Parking Restrictions, Vehicle Restrictions, pedestrian crossings and driving into a blocked junction in Junction Restrictions, Edit network, Junction shape, Road dressing, the Roundabout builder and Adjust Roads for the parts whose tools are on, City settings, and the crash guard.
  - Off:
    - Lane Connectors, Lane Arrows, Priority Signs and Speed Limits, with the default speeds per road type and the painted merge and U-turn arrows.
    - The U-turn, lane changing and turn on red rules of Junction Restrictions, and the U-turn node type.
    - Pedestrian lights over the roads at level crossings with a light program, and the closing of lanes by raised islands: an island still stands where you draw it, but vehicles drive over it, and a message says so.
    - The city policies that need one of these; City settings shows them locked and says why.
  - Vehicles use the middle lane of roads with a turn lane as the game lets them, so they may drive straight on in it.
  - The same choice counts for a mod that replaces the game's route system. If you keep that mod, Vehicle Restrictions with its private streets and the policies for bus lanes and for emergency vehicles are off.
- Who runs the traffic lights, next to Traffic Lights Enhancement, Traffic Tool Essentials, Traffic Manager or Traffic Light Manager: *The other mod runs them*, *TLM runs them*, *Run both*, or *Ask me*. Until you choose, both run. No restart needed, also when you give the lights back.
  - The other mod: Manual and Timed Traffic Lights are off in TLM; your programs stay saved.
  - TLM: the other mod's lights and its light tool are switched off, and the junctions set up in it run the game's normal lights until you give the lights back.
  - Both: set up each junction in only one of the two mods.
  - If TLM does not know the version of the other mod, it switches nothing off, both run, and a message says so.
- Who shapes junctions, next to Node Controller: *The other mod shapes them*, *TLM shapes them*, or *Ask me*. Until you choose, both run; do not shape the same junction with both. If the other mod shapes them, TLM's Junction shape tool is off, and what you shaped with it stays. Letting TLM do it counts at once; giving the job back needs a restart. If TLM does not know the version of Node Controller, it switches nothing off, both run, and a message says so. Offsets, shifts, rotations and slopes made with Node Controller stay in the roads, but TLM cannot reset them; its dragged corners, stretch and twist go back to normal until it has the job again.
- Town Road Lane, the outdated mod TLM grew out of: TLM switches its marking system off and does the job. Markings drawn with it are not taken over, so draw those again and unsubscribe from it.
- Next to Traffic Manager's own car navigation both mods work, with one message. Set up each road in only one of the two.
- If yet another mod has already replaced the game's road marking system when TLM starts, TLM stays off for the session and says so.
- Junctions without lane connectors, lane arrows, priority signs or other rules of yours are built exactly as the game builds them; roads without a speed limit of yours keep the game's speed. The one exception is roads with a turn lane in the middle: TLM builds that lane and its turns itself, and the lane has half the speed of the road unless you set a limit on it.
- Crash guard: protects against a crash in the base game, where a vehicle is given a route that starts on a lane which has since changed. It can hit any city; changing junction rules makes it more likely. The guard runs whenever TLM runs, also when lane building is left to the game or to another mod such as Traffic, and on the loading screen of a new city. Each time it steps in, a line goes to the mod's log.
- Emergency settings, for when a game patch breaks lane building. Both are set in the mod's settings file, `TrafficLanesMarkings.coc`, and need a restart:
  - `"UseVanillaLaneSystem": true` hands lane building back to the game. Lane Connectors, Lane Arrows, Priority Signs and Speed Limits are off until you set it back, with everything else listed as off above.
  - `"UseVanillaLanesModifiedSystem": true` does the same for Vehicle Restrictions, private streets and the policies for bus lanes and emergency vehicles.

## Planned

What is still open. The aim is one mod for what took a handful of separate mods in the first game.

1. **Road condition**
   - Stronger effects of road condition on how vehicles drive.
2. **Strict private streets**
   - A hard wall: only residents and their visitors get in, also when there is no other way through.
3. **"Discouraged" for the other kinds of vehicle**
   - The step between allowed and banned in Vehicle Restrictions, which only cars and trucks have today.
4. **Dragging the corners of a junction**
   - Moving single corners by hand in Junction shape, as Node Controller can. Not possible yet without replacing the part of the game that builds the shape of roads.
