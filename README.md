# Traffic, Lanes & Markings (TLM)

**UPDATE** It now works alongside the mod Traffic as well as Traffic Lights Enhancement (see below)

Did you enjoy taping together 30 fragile micro mods just to get your cims to drive in a straight line? Did you love it when "LittleTimmy's Stop Sign Mod" conflicted with "xX_TrafficLight_Xx" and nuked your 200 hour save? PATHETIC. The amateur hour is OVER. The era of duct tape modding is DEAD.

This mod does not play well with other mods that touch any of the same logic.

The mod scans for conflicting mods upon load, and will notify you of a conflict. Burn your other traffic mods. You only need this one. (see roadmap at the bottom)

**Bonus fix.** While building TLM I ran into the crash where you immediately crash to desktop with no error message or logs. The bug comes from the vanilla game itself and can hit any city, with or without mods. It is most likely the reason that for the last three or so years we have had random crashes, losing hours of unsaved cities. TLM kind of puts a safety net around it.

<img src="src/TrafficLanesMarkings/Properties/Thumbnail.jpg" alt="Traffic, Lanes &amp; Markings logo" width="320">

[Screenshots Coming]

Click the TLM button in the top left row of the game, or press Ctrl+Shift+B, to open the tool box.

**Junctions:**

- **Toggle Traffic Lights on or off.**
- **Manual Traffic Lights.**
  - Take over a junction and switch every light by hand.
- **Timed Traffic Lights.**
  - Build a light program step by step, or start from a preset.
  - Steps end early when nobody is waiting.
  - Link several junctions so they switch together
- **Restrictions.**
  - Per road: pedestrian crossing, U turns, changing lanes inside junction, and turn on red.
- **Lane Connectors**
- **Lane Arrows.**
- **Priority Signs.**
  - Priority, yield or stop for each road. Can assign a whole street with same template.

**Roads**

- **Speed Limits.**
  - Set a limit on a road, a single lane, the stretch between two junctions, a whole named street, or every road of one type in the city.
  - Works in km/h or mph
  - Tracks and underground changes work.
  - Speed limit signs and markings auto update.
- **Parking Restrictions.**
  - Ban roadside parking on either side of a road.
- **Vehicle Restrictions.**
  - Keep cars, taxis, buses, trucks, service vehicles or emergency vehicles off a road, per direction.
- **Adjust Roads.**
  - Pick a route and apply a whole set of rules in one click:
    - side roads yield or stop;
    - a high priority road with no crossings over it;
    - roundabout rules for a ring of one way roads, with a speed limit that fits its size;
    - clear every rule along the route.

**Whole city** (City settings, saved with each city)

- **Policies**
  - add traffic lights automatically, or never
  - turning lanes at every junction
  - U turns, lane changing and turn on red
  - priority signs that also count at traffic lights
  - private cars and trucks kept off bus lanes.
- Switch a tool off for a city.
  - Its rules stop applying, nothing is deleted, and switching it back on restores everything.
- **Maintenance**
  - clear all traffic
  - remove parked vehicles
  - reset all traffic rules
  - reset all markings
  - export or import traffic rules
  - export or import markings.

**Markings**

- **Editor** Click a junction and draw:
  - lines between anchor dots in different styles
  - Nudgeable anchors, so a line is exactly where you want it
  - area fills (stripes, chevrons, grass, pavement, etc)
  - hide game's vanilla markings toggle
  - hide crosswalk paint toggle and still allow pedestrians to cross
- **Markings along a road** Click a road instead of a junction:
  - hide any of the game's lines, or repaint it in another style
  - one line at a time, or the whole road at once
  - anchor dots every 8 m down the road, on every lane line and both kerbs
  - draw lines and fills on them, same as at junctions
  - hold Shift to repeat a change along the stretch to the next junctions
  - markings stay with the road when a new junction cuts it
  - reset a road in one click
- **Default markings per road type** One road's lines for all roads of its type.
- **Copy and paste** A junction's or a road's markings onto another:
  - Ctrl+C and Ctrl+V, or the buttons in the panel
  - lands the way round that fits best, then rotate or flip it
  - asks before it replaces anything you drew
- **Presets** Save a junction's or a road's markings under a name and use them in any city.
- **Templates** Save a line's or a fill's settings under a name and draw with them again.
- **Automatic markings.**
  - Ordinary city roads get proper edge lines and parking lines.
  - In North American cities, one way and divided roads also get the yellow line along the left edge.
- **Paint follows traffic rules.**
  - A stop line where a lane has to stop and shark teeth where it has to give way.
  - A solid line before a junction between lanes that may not change lane inside it.
  - No parking lines on a side where you banned parking.
  - The arrows painted on the road follow your lane arrows and lane connectors.
  - Each junction can be set to automatic or manual. Junctions you already painted by hand start as manual, and your own lines always win.
- **Zero Silent Conflicts:** TLM scans on load, warns you if another mod replaces the same parts of the game, and tells you exactly why.
- **Next to Traffic:** it runs, as a markings mod. Only one mod can build the game's lanes, so TLM leaves that to Traffic for the session and tells you so at startup.
  - Still works: the marking editor and every marking feature, traffic lights (toggle, manual, timed), parking restrictions, vehicle restrictions, pedestrian crossings, City settings, and the crash guard.
  - Off: Lane Connectors, Lane Arrows, Priority Signs, Speed Limits, and the U turn, lane changing and turn on red rules and policies. Use Traffic for those.
- **Next to Traffic Lights Enhancement:** markings and the lane tools work. For traffic lights pick one mod: TLM's manual and timed lights are untested with it, and turn on red may do nothing. To leave the lights to it, switch Timed Traffic Lights off in City settings.
- **Vanilla Parity:** Any junction without custom Lane Connectors is built identically to vanilla. Standard traffic light toggles work like the game's own traffic light option and leave no extra junk behind.
- **Patch-Day Eject:** Flip the emergency setting to hand lane building right back to vanilla (turning the lane tools off) so your city keeps running until a hotfix lands. How to: [features](features.md), under Compatibility and safety.
- **Found a bug?** Attach `Logs/TrafficLanesMarkings.Mod.log` to your report.

## Requirements

Built for game version 1.7.0f1.

The marking styles come from the G87 packs, which install automatically:

* [G87] Road Markings
* [G87] Road Markings: Stripes and Chevrons
* [G87] Old Vanilla Curb

Optional: "G87 Vanilla Asphalt Pavement" for the asphalt patch fill.

## Roadmap

For the full list, see [features](features.md).

1. **Choice for other mods**: when another mod does the same job, pick which one runs, or ignore it.
2. **Middle turn lanes**: a centre lane shared by both directions for turning.
3. **Network editing**: add and remove nodes, intersect roads, parallel roads, curves and loops.
4. **More network editing**: line up nodes, even out slopes, merge and split nodes, flip and unlock roads.
5. **Junction shaping**: reshape junctions and road ends, sloped junctions.
6. **Highway driving**: less lane swapping, moving over for the exit early, highway lane rules.
7. **City tools**: despawn controls, reset stuck vehicles, export and import to any file or city, defaults for new cities.
8. **Driving behaviour**: heavy vehicles in the outer lanes, driving styles, "discouraged" roads, bicycle restrictions.
9. **Roundabout Builder**: drag a size on a junction and get a finished roundabout.
10. **Routes and roundabouts**: exit lanes, half rings, citywide policies.
11. **Underground view** in every tool.
12. **Traffic lights**: pedestrian lights that follow by themselves, bus and tram signals, level crossings, a light per turn.
13. **Lane Connectors for tracks**: tram, train and metro.
14. **TLM's own line looks**, no extra packs needed.
15. **Crosswalk styles**: zebra, ladder, chess board and more.
16. **Marking editor, round two**: drag dots with the mouse, colour and width per line, text and symbols, props along a line, raised islands.
17. **Road dressing**: streetlights, bridge pillars, guardrails and fences, hiding overhead wires.
18. **Interface**: a first-run guide per tool, your own key bindings in tooltips and hints, interface scale, window transparency, an overlay switch for every tool.
19. **Later**: parking and transit info views, rail signals, sign gantries.

## Credits

These mods either inspired, or helped shape TLM:

- [Town Road Lane](https://github.com/mxerf/town-road-lane) 2.5.0 by **mxerf**
- **G87** for the marking packs the styles are built on.
- **Traffic Manager: President Edition** and **Intersection Marking Tool**.
- **TrafficToolEssentials** (ZessonsDE)
- **RoadBuilder** (JadHajjar)

* Copyright (C) 2026 Christopher Dickinson. All rights reserved.
