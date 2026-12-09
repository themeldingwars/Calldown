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

## 2026-12-09

Mostly weapon fixes from Xsear this time, plus a few things that didn't make it into the first release.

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
