# Freesynce

A small Windows app that keeps your game saves in your own Google Drive.

Add a game, point it at its save folder, press **Sync now**. On another PC, sign in with the same
Google account and your games, pictures, saves and sync history are all there.

- Shows whether each game is in sync, newer here, newer in the cloud, or in conflict
- Asks before it creates, replaces or removes any save file, and backs up what was there
- Keeps the last 10 versions of every game, so you can go back
- Finds the right folder even if your Windows username is different on the other PC
- Only runs while the window is open

## Google login key (once, about 10 minutes)

Google wants every app that uses Drive to have its own key.

1. Open [Google Cloud](https://console.cloud.google.com/projectcreate) and create a project. Any name works.
2. Open the [Drive API page](https://console.cloud.google.com/apis/library/drive.googleapis.com) and press **Enable**.
3. Open [Google Auth Platform](https://console.cloud.google.com/auth/overview), press **Get started**, enter an
   app name and your email, and choose **External** as the audience.
4. Under **Audience**, press **Publish app**. In "Testing" mode Google signs you out every 7 days.
5. Under **Clients**, create a client of type **Desktop app** and download the JSON file.

Save that file as `src/Freesynce/client_secret.json` before building and it's baked into the exe, so on a new
PC you only need the exe and your login. Without it, Freesynce asks for the file on first start.

Git ignores the key. Keep using the same Google Cloud project: Drive ties the saves to it, and a key from
a different project won't see them.

## Building

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). Works from Windows or Linux.

```
dotnet publish src/Freesynce -r win-x64 -o publish
```

This gives you a single `publish/Freesynce.exe` that runs without installing anything.

To try the app without Google, use a folder as the cloud:

```
Freesynce.exe --cloud-folder C:\temp\cloud --data C:\temp\pc1
```

Give `--data` a second folder and you have a second PC.

## Tests

```
dotnet run --project tests/Freesynce.Tests
```

These cover two PCs syncing back and forth, conflicts, interrupted uploads, failed restores, the Drive client
against a fake server, and the UI itself. Set `FREESYNCE_SHOTS` to a folder to get screenshots from the UI tests.

## Good to know

- Close the game before you sync. If its files change halfway through, Freesynce stops and tells you.
- Restoring makes the folder match the chosen version, so files that aren't in it are removed. They're listed
  before you confirm, and the backup has them.
- Backups are in `%LOCALAPPDATA%\Freesynce\backups`, the last 10 per game. The account menu opens the folder.
- The saves live in Drive's hidden app folder, so you won't see them on drive.google.com. Removing Freesynce
  under Drive settings > Manage apps can delete them.
- If you use Steam Cloud for the same game, let Steam finish first.

Icons are from [Lucide](https://lucide.dev) (ISC licence).
