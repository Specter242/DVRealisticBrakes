# Changelog

## 1.6.10 (2026-12-28)

- Added support for Multiplayer Rewrite. The driver runs the train’s brakes.
  Brake pressures and valve positions follow the train when drivers switch.
  Everyone in the session needs the same version of Realistic Brakes.

## 1.6.9 (2026-12-23)

- Assign keys to run a brake test or ask "Why won't it move?" Both identify
  the cars that need attention. The Pocket-Book now covers stuck brakes.
- Dynamic braking keeps the train brake off the engine by default. The
  independent and emergency still work.
- Optional settings add cast iron shoes that grip harder as you slow,
  leaks, sticking valves and burst hoses. All are off by default.
- Choose bar or psi for brake text and notices. Cab gauges stay as built.
- American steam engines have an extra step before emergency and an
  optional spring return from release.
- Empty European and American freight cars respond better to a light set.
  European brakes release correctly after an overcharge, a reload or a long lap.
- Fixed a crash when moving a combined throttle and dynamic brake handle
  after a power cut. A pause no longer resets an American engine's power cut.
- The Tank Car Aux Tender has its own brakes and levers. Respawned unique
  cars keep their settings.
- Fixed excess pressure on isolated European engines, steam braking with
  a cold boiler and steam loss through cut-out vacuum ejectors.
- Fixed the gauge hand, saved handle position and bail instructions on
  Russian diesels. Switching equipment clears the independent.
- Multiplayer guests see corrected pressures, angle cock vents and vacuum
  brake handle positions after equipment changes.

## 1.6.8 (2026-12-16)

- Fixed: after the game's HUD lost track of an engine, moving the brake
  handles could stop reaching the brakes, the handle showing one position
  and the brakes holding another.

## 1.6.7 (2026-12-12)

- New, for makers of custom engines: a cab button can work as Angleichen. Put
  "Angleichen" in the name of the button's object, and in its Custom Car
  Loader Button Proxy turn on Is Toggle and Is Toggling Back, so it can be
  held.
- Fixed: on the 70t Flatcar (Nexus mod 1813), the brake levers floated below
  the car's side.
- Fixed: after loading a save made with the independent on, the engine's
  brakes released too slowly. Applies to new saves.
- Fixed: after loading a save made early in a light application, an American
  car's brakes could stay slightly on. Applies to new saves.
- Fixed: changing the brake equipment settings after loading a save could
  reset the cars' cut-out, G/P, and retainer levers.
- Fixed, multiplayer guests: a false emergency on American equipment when the
  host's updates paused, and a released vacuum brake that read as applied.
  Host and guest both need this version.
- Fixed, multiplayer guests: a change to the host's Russian charging pressure
  now takes effect at once, and your own returns when you leave.

## 1.6.6 (2026-12-11)

- Fixed: an auxiliary tender behind a locomotive's main tender (e.g. Tank Car Aux Tender) now brakes as a car with its own valve and cut-out lever instead of copying the locomotive's independent brake.

## 1.6.5 (2026-12-10)

- Changed: a newly spawned or loaded cut that its brakes can't hold no
  longer gets every hand brake on. They go on from the downhill end, only
  as many as hold it, and the log says how many and what they hold.
- Fixed: with Railway Brake Shoe's "Reduce handbrake effectiveness" on, a
  hand brake was weakened by both mods, to a fifth of the game's: a kicked
  car rolled a long way and hardly squealed. While Railway Brake Shoe
  reduces it, this mod now leaves the hand brake at that mod's setting,
  and counts it that way when it ties a new cut down.

## 1.6.4 (2026-12-06)

- Fixed: other mods that read this one's brakes, such as Comms Tablet's
  Train Status, got no brake reading for a tender that brakes with its
  engine. They now get its brake cylinder.

## 1.6.3 (2026-12-02)

- Fixed: as a guest in multiplayer, holding the independent in release
  didn't bail off the engine's brake, and the brake handles' text stayed on
  "running". Guests need this version. Not yet tried in a real multiplayer
  session.
- Fixed: on the FEF-3, the brake handles moved slowly under the mouse wheel
  and keys, and could stop short of a notch. Each click or press now moves
  one notch at once.

## 1.6.2 (2026-12-02)

- New: the "Power cut" and "Power restored" notices have their own
  setting, "Power cut and restored notices", on by default. Turning off
  the brake handle text no longer hides them.
- Changed: cutting out a European car's brake with its isolating cock now
  dumps its reservoir, and the air left in its control chamber applies the
  brake until you pull the car's release, as on real cars.
- Fixed: in multiplayer, guests' brakes and gauges now follow the host's,
  a car that loads late keeps its lever settings, and holding the
  independent brake lever to bail off a little at a time reaches the host
  in order. The host and the guests should all run 1.6.2; with an older
  version on either side, brakes work as they did before. Not yet tried in
  a multiplayer session.

## 1.6.1 (2026-11-27)

- Russian equipment: the No. 394's train position (II) charges at the real
  valve's rates. A train's brake pipe recharges sooner after a release, and
  the equalizing reservoir slows as it nears the charging pressure.

## 1.6.0 (2026-11-24)

- New: Russian brake equipment, a fourth choice. Every engine gets the
  No. 394 driver's brake valve, positions I to VI with VA, and the No. 254
  independent, with a charging pressure setting of 4.8 to 6.5 bar. The
  cars keep European distributors for now.
- New: the caboose has a brake valve, a handle on the red valve beside its
  gauge. Opened a little, it applies the train's brakes from the rear;
  opened wide, it stops the train (an emergency on American equipment). On
  vacuum it is the guard's valve.
- Fixed: on the LMS 8F with American equipment, one notch of the mouse
  scroll wheel moved the independent brake two positions, from running
  straight to slow application. It now moves one.

## 1.5.1 (2026-11-21)

- Fixed: on the LMS 4F, and other engines whose gauges are modeled at
  another scale, the blue equalizing reservoir hand floated in front of the
  main reservoir gauge. It now sits on the dial.

## 1.5.0 (2026-11-21)

- New: the vacuum brake, a third brake equipment choice, as British railways
  ran it at 21 inches: graduated both ways, and slow on long trains. On
  steam engines the air pump wheel works the small ejector and the brake
  handle's release notch the large one, and the engine brakes by steam;
  diesels have exhausters and can bail off their own brake. The brake
  gauges, the brake controls' text, and the overlay read in inches of
  vacuum. The cars' direct admission valves and the ejectors' volume are
  settings, and the Pocket-Book has a chapter on it.
- Fixed: in multiplayer, the American steam engines' independent brake
  handle no longer jumps out of release or quick application while another
  player holds it there.
- A controller axis bound to the brakes moves the handles a notch at a time
  instead of jumping between two notches, and holds the American steam
  engines' independent in release or quick application as a hand does.
- On European engines, holding the independent brake lever clicked bails
  off a little at a time; a quick click still bails off in full.
- Clearer brake text when you look at the controls and the bleed handle,
  flags in the brake pressure overlay, and a "Brakes won't release?"
  checklist in the player guide.
- Multiplayer: guests follow the host's brake settings for the whole
  session, including the host's changes.
- Performance improvements and bug fixes.

## 1.4.5 (2026-11-20)

- Fixed: on European equipment, closing the end cocks between two cars one
  after the other no longer sets the brakes, so kicking cars and dutch drops
  work again.
- Fixed: American cars could stay lightly braked after the cocks between
  them were closed and reopened before the train had charged.
- The FPD-4's main reservoir gauge keeps its own hands: its white hand now
  shows the equalizing reservoir, and the mod adds none there. The gauge
  labels now go only on the game's own engines, and the setting is now
  "Equalizing reservoir hand on the main reservoir gauge".
- With Comms Tablet 0.1.4 or newer, the tablet's Settings app has a "Give
  brake booklet" button in Realistic Brakes' section.

## 1.4.4 (2026-11-17)

- The settings are grouped under Brake model, Cab, Display, and Keys, with
  short names. Hover over a setting's "?" for what it does.

## 1.4.3 (2026-11-15)

- Fixed: AI Traffic's trains could stay stuck where they spawned, their
  power cut by the brakes. A train another mod drives is now left alone.

## 1.4.2 (2026-11-14)

- Letting go of a long filling stroke now brings the brake pipe down over a
  couple of seconds instead of at once; the overcharge it leaves still comes
  down over about four minutes.
- Fixed: a brake made soon after a filling stroke could leave the cars
  nearest the engine dragging after the release. The brake valve now holds
  the overcharge until every car has let go.
- New Angleichen key for European brake valves, unbound until you set it in
  the settings: hold it to raise the brake pipe slowly to at most 5.5 bar,
  to free brakes that stick at 5.0; let go, it comes down at 0.1 bar a
  minute.
- Diesels and electrics now lose power when the brakes call for it:
  European engines while the brake pipe is under 3.5 bar, American ones when
  their PC switch opens on an emergency. Power returns once the pipe has
  recharged and the throttle is closed. On by default; the "Power cut by the
  brakes" setting turns it off.
- Fixed: switching the brake equipment setting while the brake pipe was
  overcharged could leave the engine and the cars dragging until a full
  brake and release.

## 1.4.1 (2026-11-13)

- Long trains and full yards cost a little less frame time.
- The booklet and the readme say that a retainer on LP or HP holds its
  pressure for as long as the handle is up; only EX, or SD slowly, lets
  it go.

## 1.4.0 (2026-11-11)

- A notice when you apply the train brake before the cars have charged, as
  on a train you have just coupled. Cars start empty and take minutes to
  fill, and until then the engine brakes nearly alone. The readme and the
  booklet say how long to allow.

## 1.3.5 (2026-11-09)

- Engines whose cab handles are wired to controls of their own, such as the
  WE-4U, now get the added brake handle notches (emergency and the filling
  stroke), the bail-off click, and the text by the crosshair.
- Another mod's vigilance device or dead man that vents the brake pipe,
  such as the WE-4U's, now brakes the train.
- Fixed: with the realistic brake turned off, or an American steam engine
  put on European equipment, its independent brake rested a quarter applied
  until you left the cab and came back.
- Fixed: a car's G/P lever, cut-out cock, and retainer went back to where
  they started when the brake was turned off and on or the equipment was
  changed.
- Fixed: on every engine but the American steam engines, the bail-off hint
  didn't come back after the first bail, and a bail did nothing while the
  engine's brake was still letting go.
- Fixed: a tender or slug uncoupled from its engine with the brake on
  couldn't be bled.
- Fixed: cutting an American car back in during a brake application put the
  train into emergency.
- Fixed: cars the game spawns on a grade could roll away before their hand
  brakes were set.
- Less work each frame with many parked cars.
- If a game update stops the mod from working, it now says so in game and
  on its settings page, where before it only left the game's own brake
  running.

## 1.3.4 (2026-11-07)

- For other mods: `RealisticBrakes.Api` now reads each car's brake pressures
  (`Pressure`, in gauge bar), its equipment (`Equipment`), its G/P mode
  (`BrakeMode`), and its cut-outs (`CutOut`, `BrakeValveCutOut`), with fixed
  names and units. The GitHub readme lists them.

## 1.3.3 (2026-11-07)

- The EMD GP7 and the ALCo RS-11s now have American equipment, the 26-L.
- Works with the Caboose Brake Handle mod: its handle brakes the caboose
  from the caboose's own air, as it does without this mod.
- Fixed: on engines with a cab at each end, such as the Class DCB and the
  Class 750, both cabs' brake handles get the added notches, bail-off,
  and the text by the crosshair, not just one.

## 1.3.2 (2026-11-06)

- Fixed: on American equipment, the S282's own bleed valve now lets the
  engine's brakes off while the train's stay applied.
- Fixed: with European cars behind a steam engine on American equipment
  (the S282 by default), recharging in release left the front cars
  dragging once the handle went back to running, until each was bled.

## 1.3.1 (2026-11-05)

- Brakes no longer overheat and fade within a minute on a long downhill.
  Loaded American cars brake with their empty weight's force, so they
  needed a much harder application, and the game heated them by how hard
  they were applied rather than by the force they made. Now heat follows
  the force, so a grade heats the brakes as much as in the stock game.

## 1.3.0 (2026-11-04)

- **Each engine has its own prototype's brake equipment.** The S282,
  S060, and the American custom engines are American, with the H-6 and
  S-6 on the steam engines and the 26-L on the diesels. The stock diesels
  and the BR95 are European. The cars keep the brake equipment setting,
  and any engine's brake valve works any car. To have every engine use
  the setting, as before, tick "Every engine uses the brake equipment
  above".
- A new cut still settling when it was checked, three seconds after it
  appeared, is now held and gets its hand brakes once it stands, instead
  of being left unsecured to roll on a grade.

## 1.2.5 (2026-11-03)

- Trains the AI Traffic mod spawns and drives no longer get every hand
  brake put on as they spawn, which left them stuck with red-hot brakes.
  A parked cut that its brakes can't hold still gets its hand brakes.

## 1.2.4 (2026-11-02)

- The brake controls' text setting also hides the notices after a
  bail-off or the booklet button: off, they go to the log only. A warning
  that a multiplayer host runs another version still shows.

## 1.2.3 (2026-11-01)

- The S-6 independent (American equipment): lap holds the engine's brakes
  where they stand, applying or releasing, and a moment in running and
  back to lap lets off only part. Slow application is about twice as
  fast, about 10 seconds to the full 45 lb. The equalizing reservoir
  charges with the brake pipe.
- European equipment: a filling stroke leaves the train overcharged a
  little, up to 0.4 bar, which running lets down over about four minutes.
  The cars keep it: a cut left standing stays overcharged, and given an
  engine at the usual 5 bar, its brakes come on, as on the real thing.
  Give it a filling stroke and let it come down, or bleed the cars.
- A bail-off key, set in the mod's settings, bails off the engine you're
  on, as the click on the independent does.
- The brake controls' text setting hides the car levers' text too.
- A train with an M62 in it keeps the M62's own brake, which runs its
  whole train, and the log no longer warns that the two fight.
- The brake booklet covers the bail-off key and the overcharge.

## 1.2.2 (2026-10-31)

- Tenders brake with their engine: the independent, the train brake, and
  bailing off act on the tender too, and it has no car levers of its own.
- The S-6 independent has a release position, the notch below running,
  sprung back to running: hold the handle there to bail the engine off. It
  replaces the click and hold, which a handle without notches keeps. An S-6
  handle saved in lap may come back in running; set it again.
- American cars' emergency reservoirs keep their air through a release, as
  the AB valve's did, and give it only in an emergency or to the bleed rod.
- The brake booklet is given once, into your inventory with the game's own
  booklets, on a new game or the next time a save loads. It's saved with
  the game and yours to keep or throw away; the settings' button spawns
  another.

## 1.2.1 (2026-10-31)

- The S-6 independent's handle springs back from quick application when let
  go, even after it's been held there with a key, the scroll wheel, or the
  mouse.
- On American equipment a closed angle cock keeps its hose's air, as AAR
  cocks do: close the side you keep, and the open side dumps when the hoses
  part. Only European end cocks vent.
- A standing cut whose brakes hold it comes back to rest after a nudge,
  instead of creeping away.
- The Wardale 5AT's Kss brake plugin works with Realistic Brakes.

## 1.2.0 (2026-10-30)

- **The Air-Brake Pocket-Book:** an in-game booklet on how the brakes work,
  for each engine's brake valve on European and American equipment, the
  cars, and the settings. Spawn it from the mod's settings; press a line on
  its contents page or a tab down its edge to turn to that chapter.
- **The S-6 independent, with American equipment:** set the brake
  equipment to American in the settings, and the steam engines' and DM3's
  independent is the E-T's S-6, to go with their H-6 train brake. It isn't self-lapping: running, lap,
  slow application, and quick application. It releases in running only
  with the train brake in running too, and in lap it holds the engine's
  brakes through a release. European equipment, the default, keeps the
  self-lapping independent.
- With American equipment, the H-6's equalizing reservoir charges from the
  main reservoir in release and follows the brake pipe in running and
  holding, and running feeds the pipe only up to 5 bar.
- Closing an angle cock vents its hose, so an open cock coupled to a closed
  one dumps the brake pipe, as on real cars.
- Car levers on cars without a set position stand farther apart, and the
  levers no longer knock each other back.
- Trains driven by AI Traffic's AI keep the game's own brakes, which its
  drivers are made for; a train a worker hands back gets this mod's.

## 1.1.0 (2026-10-28)

- On American equipment, the steam engines and the DM3 have the E-T brake
  valve. A holding position between running and lap keeps the engine's
  brakes on while the train releases, and release blows a warning hiss.
  The engine's train brake comes off only in running, all at once.
- On those engines, click and hold the independent lever to bail off a
  little at a time.
- Their service is slower, lap no longer makes up leaks, an emergency
  brakes the engine harder, the independent gives 3.1 bar, and the air pump
  keeps the main reservoir about 1.4 bar over the pipe in running.
- American cars near the engine release and recharge more slowly, so a
  long train releases together. Retainers let off at the real pace, and
  each car brakes a little differently.
- American coaches release in steps and brake harder in an emergency.
- New setting: American cars' load braking. By default they have no
  empty/load valve, as in the steam era, so loaded trains stop much longer;
  the other choice is automatic empty/load.
- Looking at an engine's train brake, independent, or brake valve cut-out
  shows where it stands (not in VR). A setting turns it off.
- A brake handle left in release, holding, or emergency stays there through
  a save, and a remote or driver mod that applies the brakes takes it out.

## 1.0.2 (2026-10-28)

- A car's levers keep showing their setting when you walk away and come
  back, instead of jumping to their first position.
- Steam engines' stock air pumps take about the steam a real pump of their
  time did, a fifth of what they took, so recharging a train no longer
  drains the boiler. Realistic Firing's pumps are unchanged.

## 1.0.1 (2026-10-28)

- Holding a steam engine's release or a diesel's filling stroke no longer
  leaves the brakes dragging once the handle is back in running, and
  braking soon after a filling stroke releases fully again.
- American equipment: coming back from a steam engine's release no longer
  sets off an emergency, and the diesels have no filling stroke, as the
  real 26-L valve has none.
- The independent brake lets off in about 4 seconds instead of 20.

## 1.0.0 (2026-10-27)

First release.

- The air brake, car by car: every car has its own brake pipe, reservoirs,
  and valve. Applications travel down the train, and long trains release
  and recharge in minutes, in real time.
- European (UIC) equipment by default, American (AB) by a setting.
- The steam engines' and DM3's brake valves make and hold a reduction,
  with an equalizing reservoir hand on the main reservoir gauge. The other
  diesels' handles gain a filling stroke and emergency.
- Car levers beside each bleed handle, with their positions printed round
  them.
- Freight cars brake with their own force.
- Dead engines take their brakes' air from the train.
- The bleed handle releases a car and keeps its air; holding it drains the
  car.
- Click the independent brake lever to bail off.
- Hand brakes hold only what they can.
- Multiplayer: the brake settings and controls sync through the host.
- Saves keep each car's brake state.
