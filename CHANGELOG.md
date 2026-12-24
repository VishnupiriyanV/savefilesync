# Changelog

## Unreleased

- Step by step guide for the Google setup
- Builds leave the Google key out unless you pass `-p:IncludeKey=true`

## 0.1.0 (2026-12-25)

First version.

- Add games with a picture and a save folder or a single save file
- Sync one game or all of them with Google Drive
- Status for every game: in sync, newer here, newer in the cloud, conflict, or not on this PC
- Restore on another PC, with a list of every file that will change and a backup first
- Sync history across PCs, and the last 10 versions of each game to go back to

Tested with a real Google Drive, and in Wine. Not tried yet on a real Windows PC.
