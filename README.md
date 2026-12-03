# Calldown

*Oilspill calls down thumpers, Calldown calls down a Firefall server.*

Calldown runs the whole server stack, PIN, RIN and a PostgreSQL database, next to the Firefall V1962 client. There are two ways to use it:

- **The Launcher**, for running the game locally without any hassle. One package with everything prebuilt, no Docker, no .NET SDK and no source checkouts needed.
- **The Aspire AppHost**, for development. It runs PIN, RIN and SDBrowser from source with the Aspire dashboard.

Both run the same chain: database setup with the SDB import, the collision cache, RIN.InternalAPI and RIN.WebAPI, then the game and the Matrix server.

## Launcher

<img alt="The Calldown launcher" src="https://github.com/user-attachments/assets/50947e37-4d79-4953-9890-0c22132dbe58" />

Download the latest package from the [CI runs on `master`](https://github.com/themeldingwars/Calldown/actions/workflows/ci.yml?query=branch%3Amaster) (the zip is at the bottom of a run, you need to be logged in to GitHub), unzip it anywhere and start `Calldown.exe`.

You need Windows, the Firefall V1962 client install and write access to its folder, as the launcher edits `firefall.ini` and patches `FirefallClient.exe` to bypass RedHanded.

The first start finds the client and configures it. The server is set up the first time it's started, through PLAY NOW! or START SERVER: the database, the SDB import and the collision cache, which takes about 8 minutes. After that, PLAY NOW! starts the server and the game, and logs you in with an account the launcher created for you. START SERVER and STOP SERVER run the server without the game. The settings (⚙) show where the world cache, the database, the streaming assets and the logs are and how big they are, and "Restore original client" there puts the client back the way it was.

Keep in mind:

- Everything lives in `%LocalAppData%\Calldown`: the database, the collision cache, the streaming assets, the settings and the logs of every server part. The settings can move all of it but `settings.json` to another folder, e.g. a bigger drive
- RIN uses its own certificate for `localhost`, which the server's first start adds to your user's trusted root certificates. The client's login rejects an issuer Windows doesn't trust
- `Calldown.exe --headless` runs the server without the window until Ctrl+C

`./build/package.ps1 -Zip` builds the package from PIN, RIN.WebAPI and SDBrowser checked out next to Calldown at the commits in `stack.json`. It writes `artifacts/package/Calldown` and the zip next to it.

## Aspire

<img width="1606" height="670" alt="The Aspire dashboard" src="https://github.com/user-attachments/assets/7821b842-7847-4a90-8df2-489479b5e617" />

Check out PIN, RIN.WebAPI and SDBrowser next to this repo, start Docker, then run `aspire run` in this folder. Once everything is green in the dashboard, run "Create account" on `rin-webapi`, "Configure client" on `firefall`, and start `firefall`.

### Prerequisites

- .NET 10 SDK, plus the .NET 8 and 9 runtimes for RIN and PIN
- An ASP.NET Core development certificate, i.e. `dotnet dev-certs https` once
- Docker or a compatible runtime for Postgres. On Windows, Rancher Desktop works well, while Podman 6 has issues with published ports on WSL
- The Firefall V1962 client install, Calldown finds it through the `firefall://` handler or your Steam libraries
- The Aspire CLI is optional but handy: `dotnet tool install -g Aspire.Cli`

The repos are expected as siblings:

```
TMW/
  Calldown/
  PIN/
  RIN.WebAPI/
  SDBrowser/
  DropPod/      optional
```

If yours live elsewhere, set the MSBuild properties `PinRoot`, `RinRoot`, `SDBrowserRoot` and `DropPodRoot`, e.g. `dotnet build -p:PinRoot=D:\code\PIN\`.

[DropPod](https://github.com/themeldingwars/DropPod), the load tester, is optional. With a checkout next to Calldown, the dashboard gets a `droppod` resource, without it Calldown builds and runs the same.

### Running It

`aspire run`, `dotnet run --project src/Calldown.AppHost` or F5 in Rider/Visual Studio.

The first start imports the SDB (about 20s) and builds the collision cache for zone 448 (about 8 minutes and several GB in `%LocalAppData%\Calldown\collision`). Later starts skip both, as long as the client files haven't changed.

The GameServer reads its content straight from PIN's `UdpHosts/GameServer/Content`. Deployables reload right away when a file changes, the other kinds need a restart of `pin-gameserver`.

### Parameters

Set them in the AppHost's user secrets, e.g. `aspire secret set Parameters:zone-id 1030`.

| Parameter               | Default                                    |                                                                                               |
|-------------------------|--------------------------------------------|-----------------------------------------------------------------------------------------------|
| `firefall-path`         | detected install                           | Folder that contains `system\` and `firefall.ini`                                             |
| `zone-id`               | `448`                                      | Zone for characters without a last zone, the collision cache is built for it                  |
| `preload-zones`         | `1030`                                     | Comma separated zones hosted from startup, others load on first use                           |
| `collision`             | `zone+assets`                              | `off`, `zone` or `zone+assets`, needs an AppHost restart                                      |
| `pg-user`               | `tmwadmin`                                 | Has to stay `tmwadmin`, RIN's schema assigns everything to that role                          |
| `streaming-assets-path` | `%LocalAppData%\Calldown\streaming-assets` | Folder RIN serves in place of `dl.firefall.com`, see [Streaming Assets](#streaming-assets)    |
| `public-host`           | `localhost`                                | Address other PCs reach the stack at, see [Playing From Another PC](#playing-from-another-pc) |
| `tls-cert-path`         | none                                       | PFX certificate for `public-host` that RIN serves in place of the development certificate     |
| `tls-cert-password`     | none                                       | Password of that PFX                                                                          |

### Dashboard Commands

| Resource          | Command                              |                                                                                                                                      |
|-------------------|--------------------------------------|--------------------------------------------------------------------------------------------------------------------------------------|
| `firefall`        | Configure client                     | Points `firefall.ini` at RIN and patches `FirefallClient.exe` to bypass RedHanded, keeps the originals with a `.calldown.bak` suffix |
| `firefall`        | Client options                       | Screen mode, a key to leave a vehicle, and debug logging into the client's `console.log`                                             |
| `firefall`        | Restore client                       | Puts the backups back                                                                                                                |
| `rin-webapi`      | Create account                       | Registers an account with email, password and country                                                                                |
| `db-setup`        | Re-import SDB                        | Imports `clientdb.sd2` again                                                                                                         |
| `db-setup`        | Reset database                       | Drops everything, accounts and characters included, and sets it up from scratch                                                      |
| `collision-cache` | Rebuild collision cache              | Regenerates the cache even if it looks current                                                                                       |
| `droppod`         | Seed pods, Drop pods, Start invasion | Load tests with DropPod, see its README                                                                                              |

All of them also work from the terminal, e.g. `aspire resource rin-webapi create-account --email me@example.com --password hunter22 --country US`.

### Streaming Assets

The client streamed parts of the game from `dl.firefall.com`: the finest levels of the virtual texture (`system\vt\static.vtex0` to `2`, about 25 GB) and the dialogue media banks. RIN serves the `streaming-assets-path` folder in its place at `https://<public-host>:5001/dl`, and "Configure client" points the client at it:

```
streaming-assets\
  vtex\static.vtex0                    any level the install lacks, as they are in system\vt
  AssetStream\00180000\00180091.bnk    media banks, <id rounded down to 1000, 8 digits>\<id, 8 digits>.bnk
  AssetStream\00180000\00180091.bnk_ac for a partial bank, the ranges it holds
  ingame\panelmanager.html             the in-game web UI, served at /ingame
```

The files have to be the ones of build 1962, a missing file is a 404. No complete copy of the dialogue banks is known, the ones merged from player caches hold about a third of the voice lines.

### Playing From Another PC

By default everything is handed out as `localhost`. With `public-host` set to an address the other PCs can reach, e.g. `aspire secret set Parameters:public-host 192.168.1.20`, RIN listens on all interfaces and hands out that address.

1. Get a certificate whose subject alternative names contain `public-host`, export it with its private key as a PFX and set `tls-cert-path` and `tls-cert-password`. The client's login rejects the development certificate on any other PC.
2. Trust that certificate, or its CA, on every PC that plays, the one running the stack included.
3. Allow TCP 5001 and UDP 25000 and 25001 through the firewall.
4. Restart the AppHost and run "Configure client".
5. On the other PCs, use the `firefall.ini` and the patched `FirefallClient.exe` of the configured install.

Keep in mind, that anyone who reaches RIN can sign up from the client and play.

## Ports

| Port          |                                                        |
|---------------|--------------------------------------------------------|
| 5000 / 5001   | RIN.WebAPI (http / https), the client's `OperatorHost` |
| 5201          | RIN.InternalAPI, gRPC over cleartext HTTP/2            |
| 25000 / 25001 | Matrix and game server, UDP                            |
| 25080 / 25081 | Health endpoints of the Matrix and game server         |
