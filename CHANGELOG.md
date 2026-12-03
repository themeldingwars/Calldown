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

## 2026-12-03

### Launcher

- The first start only sets up the client, the server builds its database and world the first time it's started
- Settings (⚙) show where Calldown keeps the world cache, the database, the streaming assets and the logs, and how much space they take, and can move them to another folder
- "Restore client" and picking another Firefall folder moved to the settings

## 2026-12-02

The first package! Firefall on your own PC, no Docker, no .NET SDK and no server to set up by hand. The last release of the server was PIN 1.2.0 in June 2023, back then you could walk around New Eden and not much else.

### In the game

- Weapons work like on the live servers, with their fire modes, spread, ammo per weapon, regenerating clips, headshots and crits
- Creatures and NPCs from all over the game wander, patrol, aggro and use their abilities, e.g. the Brontodon herds of New Eden or NPC gunners on Engineer turrets
- Kill things for XP and loot, level up your battleframes and reach elite ranks
- Abilities, jets with energy, SuperCharge and health that regenerates out of combat
- Deployables, vehicles, gliders, thumpers, meldings and the Melding Repulsor
- LGV races and the Kisuton LGV challenges
- Walk from Coral Forest into Sertão, the outposts have their services from the replays
- Customize your frames in the garage with warpaints, patterns and decals, or change your looks with New You
- Friends lists, duels, zone chat, emotes, armies and leaderboards
- Exchange currencies and red beans
- Your character, inventory, loadouts and progress are saved

### Launcher

- Finds your Firefall install and sets up the client, the database and the world on the first start
- PLAY NOW! starts the server and logs you in with an account it made for you
- START SERVER and STOP SERVER run the server without the game
- Restore client puts the client back the way it was and removes the certificate again
- Looks like the original Firefall launcher, banners included

### Server

- PIN simulates weapons, physics, abilities and NPCs on the server, the NPCs find their way on navmeshes baked from the zones
- Every message goes through AeroMessages with the 1962 client's fields
- RIN replaces PIN's old web hosts, and the GameServer loads and saves characters through RIN.InternalAPI
- PIN's and RIN's `CHANGELOG.md` have the details

### Build and Infrastructure

- One package with all server parts on a single bundled .NET 10 runtime, plus a portable PostgreSQL
- The launcher supervises the server parts and takes them down with it, even when it gets killed
