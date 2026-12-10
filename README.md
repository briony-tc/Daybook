# Daybook

A daily to-do notebook for Windows. Each day starts on a fresh page, with anything you didn't finish brought over from the last one.

![A Daybook page with to-dos grouped by category](docs/screenshot.png)

## Features

- **A fresh page each day:** unfinished categories and to-dos carry over; finished ones stay behind.
- **Categories and sub-tasks:** collapse, recolour, and drag to reorder.
- **Waiting on:** mark to-dos that are with someone else.
- **Not today:** send a to-do to a later date.
- **Repeats:** every day, weekdays, or a day of the week.
- **Past pages:** kept as a read-only record you can search.
- **Copy for stand-up:** what got done, what's on today and what's waiting.
- **Client view:** show a client only the categories you pick (Ctrl+Shift+C). The desk takes on those categories' colours while it's on.
- **Quick add:** Ctrl+Alt+T from any app.

Closing the window leaves Daybook by the clock so quick add keeps working. To quit, right-click its icon there.

## Install

You need Windows 10 or 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Node.js](https://nodejs.org) 20.19+, 22.12+ or newer.

```powershell
.\install.ps1
```

This builds Daybook and adds it to your Start menu. Run it again to update.

## Your data

Pages are saved only on your PC, in `%APPDATA%\Daybook\pages`: one JSON file per day, plus `planner.json` for postponed and repeating to-dos. Back up that folder.

## Development

```powershell
dotnet run --project src/Daybook   # builds the UI too
dotnet test
npm run check --prefix ui          # type-checks the UI (run npm ci there first)
```

Set the `DAYBOOK_DATA` environment variable to a scratch folder to try things without touching your real pages.

| Folder | What's in it |
|---|---|
| `src/Daybook` | C# app (WPF + WebView2): the window, storage and daily rollover. Start with `PageStore.cs`. |
| `ui` | Svelte 5 interface. Start with `App.svelte`. |
| `tests/Daybook.Tests` | xUnit tests. |
