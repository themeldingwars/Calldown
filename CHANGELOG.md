# Changelog

What changed in Calldown, newest entry on top. The launcher shows this file under WHAT'S NEW and puts a dot on the tab, when a newer version comes with a changed changelog.

Every commit on `master` is a version, as such this file only changes when there's actually something worth telling. Head an entry with a version, a name or just the date, e.g. `## 1.0 - 2027-01-15` or `## 2026-12-02`. Below that:

- `> Heads-up: ...` if players have to do something or will lose something with the update, e.g. the world cache gets rebuilt or characters are reset. The launcher highlights it.
- A short summary, if the entry needs one.
- One line per change, optionally with the PR at the end: `(#31)` for Calldown, `(PIN #108)`, `(RIN #64)` or `(SDBrowser #12)`.

Only add the sections that have something in them:

- `### In the game`: what's new or different while playing, written for players
- `### Fixed`: bugs players actually ran into
- `### Launcher`: setting up, playing, hosting and joining
- `### Known issues`: things one of our changes broke and that aren't fixed yet. Not for stuff that's simply still missing from the game, that list would never end.
- `### Server`: what changed inside PIN and RIN, for developers, i.e. messages, parity with the captures, AI, performance, the database
- `### Build and Infrastructure`: packaging, CI, dependencies, the pinned commits, tooling

Keep in mind, that the launcher folds the last two under "Under the Hood", so players won't see them unless they go looking.

---

## 2026-12-16

Mostly weapons, projectiles and grenades this time.

### In the game

- Projectiles bounce
- Many flying NPCs hover over the ground
- Chemical, Tesla, Toxic and Freeze grenades leave their lingering area effects
- Vehicles keep rolling and slow down after you bail out

### Fixed

- The server freezing with Necronus
- Necronus mortars damaging the Chosen around them
- The dropship's lock-on warning spamming
- Turret projectiles come out of the muzzle
- Health percentages round up and use the right values
- Overheated weapons are handled on the server
- The server respects the bolt action flag of weapons like the Burst Rifle
- Stat adjustments apply to weapons with built-in modules, like Kara's SMG
- Some ability projectiles

### Server

- An assert and crash with the debug renderer
- Projectiles spawn closer to where you aim
- Weapons that fire overlapping rounds simulate more accurately
- Weapons simulate correctly when their stats change while firing
- Server and client agree better on NPC positions when checking hits
- The spread of weapons with non-standard weapon agility
- Poses load all the data hit checks need

### Build and Infrastructure

- PIN pinned to `e7e233d8`

## 2026-12-14

> Heads-up: The world cache gets rebuilt on the first start after the update, as such the first start takes a while longer.

Mostly abilities this time, plus the LGV rental terminals.

### In the game

- Rent an LGV at the LGV rental terminals for 5 credits, it's yours until you get out or leave the zone (PIN #128)
- Fuel Air Bomb, Fuel Cloud, Pulsar, Poison Trail, Smoke Screen, Healing Dome, SIN Beacon, Shield Wall with its elemental variants, Overload's special ammo, Eruption's kill explosions and the Supercharge versions of Hellfire and Pulsar work
- Shooting a Fuel Cloud ignites it and hitting a Pulsar orb makes it explode
- Homing ability projectiles home in on their target, and ability shots line up with what you see on your screen, spread included
- Damage, healing, XP, resource, crystite and reputation boosts apply, and the rewards show their boosted share
- The LGV race grants its XP
- Calling down more deployables of a type than allowed removes your oldest one, the Mine Launcher does the same with its mines
- Deployables from abilities face the direction you aimed in
- Zooming in with a scope applies the scope's effect
- Overcharge affects overheating, the HKM Enhancer speeds up HKM charging and Supercharge pauses it
- SIN Scrambler turns a scrambled NPC's allies against it
- Abilities pick their friends and foes like on live, e.g. launch pads, power-ups and supply packs only affect players

### Fixed

- Collision of terrain and props with small index buffers
- Shots pass through the shapes they're meant to pass through
- Cooldowns started by an ability show on the ability you pressed
- Close-range ability hits right after firing count
- Fire rate buffs apply from the first shot of a burst, and alt-fire bursts need enough ammo in the clip
- Leaving a turret removes its effects, and a destroyed turret ejects its gunner
- The UI shows your level after switching loadouts or respawning
- 73 duplicate terminals and props are removed from New Eden
- The LGV race and the Kisuton LGV challenges end and remove their vehicle when you leave the zone (PIN #128)

### Server

- Status effects are sent with their targets, register and pose
- Zone types and the zone-gated ability checks come from the SDB
- Instances close after being empty for a minute
- Carryables that are picked up by interaction offer a hold interaction
- Encounters free their map marker slots when they remove their markers
- Zone 1003 has the health and ammo powerups and the creature behaviors for Crash Down
- Shapes with an empty `DamageMod` count as unset (PIN #122)

### Build and Infrastructure

- PIN pinned to `c9767ec8`, RIN.WebAPI to `5b456ca1`, SDBrowser to `1dd94c2f`
- FauFau 2.0.11, Serilog 4.4.2 and the other dependency updates in PIN, RIN.WebAPI and SDBrowser

## 2026-12-09

Mostly weapon fixes this time, plus a few things that didn't make it into the first release.

### In the game

- Charge weapons fire when you let go of the trigger, with as much charge as you built up
- Lock-on weapons home in on the target you locked
- Your frame's accuracy, charge-up, reload, clip size and ammo capacity bonuses apply to your weapons
- Elite rank bonuses apply right from the login
- "Refresh!" and the High Yield Capacitors module reset your ability cooldowns
- Heals show their numbers, and abilities that pick their targets by health also pick deployables and vehicles
- Deployables take their owner's faction where the game asks for it

### Fixed

- Fast travel and respawns at the outposts of Sertão and Devil's Tusk no longer put you inside the SIN tower
- Reloading, switching fire modes and scopes, burst fire, spin-up weapons like the Rotary Cannon and the HMG, the arcs of lobbed projectiles and hits on targets that just became unhittable

### Server

- NPCs that die send the `Killed` message with their killer, like live did

### Build and Infrastructure

- PIN pinned to `707b0aa1`
- GitHub generates the release notes

## 2026-12-07

Firefall on your own PC, without Docker, without the .NET SDK and without having to set up a server by hand. The last release of the server was PIN 1.2.0 back in June 2023, at that point you could log in, walk around New Eden and that was about it. Since then PIN has grown into an actual game server and RIN.WebAPI answers everything the client asks the web for. As such, this list is quite a bit longer than what you'll see in later updates.

### In the game

- Combat works like it did on the live servers, the server simulates weapons and abilities, with damage types, headshots, crits, deaths, respawns and duels
- Creatures and NPCs spawn from the game's own spawn tables, they wander, patrol, aggro and fight back with their weapons and abilities, e.g. the Brontodon herds of New Eden or the NPC gunners on Engineer turrets
- Your battleframes progress with XP, loot, levels, elite ranks, modules and perks
- Call down and use deployables, vehicles, gliders, thumpers, turrets, carryables and meldings
- World deployables, outpost services and encounters are placed like in the replays, plus the LGV races and the Kisuton LGV challenges
- One server runs several zones, so you can walk from Coral Forest into Sertão, or travel to other zones and into instances
- The garage, New You and the currency and red bean exchanges work
- Friends lists, zone chat, emotes, armies and leaderboards
- Your character, inventory, loadouts and progress are saved

### Launcher

- Finds your Firefall install and sets up the client, "Restore client" puts it back the way it was
- PLAY NOW! starts the server and logs you in with an account it created for you, START SERVER only runs the server
- Updates the server on its own, so you don't have to download a new package for every PIN fix
- Settings show where Calldown keeps its data and how much space it takes, and can move it to another folder
- Looks like the original Firefall launcher, banners included

### Server

- PIN simulates weapons, physics on the zones' own collision, the abilities of the SDB and NPCs on navmeshes baked from the zones
- Every message goes through AeroMessages with the 1962 client's fields, the server resends what the client didn't acknowledge and drops clients that went quiet
- RIN replaces PIN's old web hosts and handles accounts, characters, loadouts, inventory, the social features and the streamed assets, the GameServer loads and saves characters through RIN.InternalAPI
- Admin commands for testing, `/help` lists them
- For the details, check PIN's and RIN's `CHANGELOG.md`

### Build and Infrastructure

- One package with all the server parts on a single bundled .NET 10 runtime, plus a portable PostgreSQL
- The launcher supervises the server parts and takes them down with it, even when it gets killed
- GitHub releases carry the package, the server on its own and its manifest
