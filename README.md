# Claude usage

A Windows tray icon that shows how much of your Claude limits you've used.

- **Number**: current session. **Bar under it**: this week, all models.
- Amber from 75%, red from 90%. Grey means the last update failed.
- **Click** for every limit and its reset time. **Right-click** to refresh, start with Windows, or quit.

It runs `claude -p /usage` inside WSL every 5 minutes (every minute after a failure). That uses no tokens,
and the app never reads your login. Each check wakes WSL if it was shut down.

## Build

Quit the app if it's running, then from WSL:

    ./build.sh

This needs no installs. The app goes in `%LOCALAPPDATA%\ClaudeUsage\ClaudeUsage.exe`.
To uninstall, turn off "Start with Windows", quit, and delete that folder.
