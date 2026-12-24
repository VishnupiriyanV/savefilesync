# How it works

## What's in the cloud

Everything is in the app folder of your Google Drive, which only this app can read.

| File | What it is |
| --- | --- |
| `games/{id}.json` | Name, save location, picture and current version of a game |
| `snapshots/{game}/{id}.zip` | One uploaded version of the saves. Never changed after upload |
| `history/{game}/{id}.json` | One line of the sync history |
| `covers/{game}-{hash}` | The picture |

An upload writes the snapshot first and updates `games/{id}.json` last. If the connection drops in between, the
previous version is still the current one.

The newest 10 snapshots and 100 history entries are kept per game.

## How the status is decided

Each PC remembers a hash of the saves from its last sync, and which folder that was. Three hashes are compared:
the files here now, the current cloud version, and the last sync.

| Files here | Cloud | Status |
| --- | --- | --- |
| Same as the cloud | | In sync |
| Changed since the last sync | Unchanged | Newer on this PC |
| Unchanged | Changed | Newer in the cloud |
| Changed | Changed | Conflict |
| None | Has saves | Not on this PC |

With no last sync to compare to, any difference is a conflict. Dates are never used, because clocks and games get
them wrong. An empty save folder never counts as newer, so it can't replace good saves in the cloud.

## What a restore does

1. Downloads the version and checks every file against its hash
2. Checks that the saves here haven't changed since you confirmed, and that no file is in use
3. Zips the current saves into the backups folder
4. Puts the new files in place and removes the ones that aren't in that version
5. If any file fails, puts the old ones back

## Save locations

Paths are stored relative to Windows folders, for example `{AppData}/StardewValley/Saves`. Known ones are
`Home`, `AppData`, `LocalAppData`, `LocalLow`, `Documents`, `SavedGames`, `ProgramData`, `PublicDocuments` and
`Steam`. If a location doesn't exist on a PC, such as a missing drive, the app asks for a folder and remembers it
for that PC only.

## The code

| Folder | What's there |
| --- | --- |
| `src/SavefileSync.Core` | Sync engine, Drive client, login, paths. No UI |
| `src/SavefileSync` | The Avalonia app |
| `tests/SavefileSync.Tests` | Tests for both |

`SyncEngine.cs` is the place to start.
