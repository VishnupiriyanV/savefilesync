<img src="docs/logo.svg" width="112" alt="A pixel art pirate in a cloud">

# Savefile Sync

A small Windows app that keeps your game saves in your own Google Drive.

Add a game, point it at its save folder, press **Sync now**. On another PC, sign in with the same
Google account and your games, pictures, saves and sync history are all there.

![The library, with a sync status on every game](docs/library.png)

- Shows whether each game is in sync, newer here, newer in the cloud, or in conflict
- Asks before it creates, replaces or removes any save file, and backs up what was there
- Keeps the last 10 versions of every game, so you can go back
- Finds the right folder even if your Windows username is different on the other PC
- Only runs while the window is open

| Conflicts are your call | Every sync, from every PC |
| --- | --- |
| ![Choosing between two versions](docs/conflict.png) | ![Sync history](docs/history.png) |

## Install

Download `SavefileSync.exe` from the [latest release](https://github.com/VishnupiriyanV/savefilesync/releases/latest)
and run it. There's no installer. On first start it asks for a Google login key, which
you make once.

## Google login key (once, about 10 minutes)

Google wants the app to have its own key before it may use your Drive. In short:

1. Create a Google Cloud project and turn on the Drive API.
2. Fill in the consent screen, with **External** as the audience.
3. Add your own Google account under **Test users**.
4. Create a client of type **Desktop app** and download the JSON file.
5. Pick that file in Savefile Sync and sign in.

**[The setup guide](docs/google-setup.md) has every click, and what to do if Google says "Access blocked".**

On another PC you need the same file again. To avoid that, save it as `src/SavefileSync/client_secret.json`
and build your own exe with the key inside. A new PC then only needs that exe and your login. Keep this exe to yourself:

```
dotnet publish src/SavefileSync -r win-x64 -o publish/personal -p:IncludeKey=true
```

Git ignores the key. Keep using the same Google Cloud project: Drive ties the saves to it, and a key from
a different project won't see them.

## Building

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). Works from Windows or Linux.

```
dotnet publish src/SavefileSync -r win-x64 -o publish
```

This gives you a single `publish/SavefileSync.exe` that runs without installing anything.

To try the app without Google, use a folder as the cloud:

```
SavefileSync.exe --cloud-folder C:\temp\cloud --data C:\temp\pc1
```

Give `--data` a second folder and you have a second PC.

## Tests

```
dotnet run --project tests/SavefileSync.Tests
```

These cover two PCs syncing back and forth, conflicts, interrupted uploads, failed restores, the Drive client
against a fake server, and the UI itself. Set `SAVEFILESYNC_SHOTS` to a folder to get screenshots from the UI tests.

[docs/how-it-works.md](docs/how-it-works.md) explains how syncing works inside, and
[CHANGELOG.md](CHANGELOG.md) lists what changed in each version.

## Good to know

- Close the game before you sync. If its files change halfway through, Savefile Sync stops and tells you.
- Restoring makes the folder match the chosen version, so files that aren't in it are removed. They're listed
  before you confirm, and the backup has them.
- Backups are in `%LOCALAPPDATA%\SavefileSync\backups`, the last 10 per game. The account menu opens the folder.
- The saves live in Drive's hidden app folder, so you won't see them on drive.google.com. Removing Savefile Sync
  under Drive settings > Manage apps can delete them.
- If you use Steam Cloud for the same game, let Steam finish first.

Icons are from [Lucide](https://lucide.dev) (ISC licence).
