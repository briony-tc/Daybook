# Daybook

A daily to-do notebook for Windows. Each day starts on a fresh page, with anything you didn't finish brought over from the last one.

![A Daybook page with to-dos grouped by category](docs/screenshot.png)

## Features

- **A fresh page each day:** unfinished categories and to-dos carry over; finished ones stay behind.
- **Categories and sub-tasks:** collapse, recolour, and drag to reorder.
- **Tasks board:** open **Tasks** from the notebook tabs or Daybook's tray menu. Drag today's tasks between To do, In progress, Blocked and Done, or use each card's status menu.
- **Pomodoro:** use the hourglass to start a timer without assigning it, or attach it to a task or category. A category can share one timer across its tasks or get a timer per task with breaks in between. The Pomodoro tab appears only while a session is running or paused. You can turn Pomodoro off in Settings.
- **Waiting on:** mark to-dos that are with someone else.
- **Not today:** send a to-do to a later date.
- **Repeats:** every day, weekdays, or a day of the week.
- **Past pages:** kept as a read-only record. Tabs show the last week; **Earlier** shows what you finished, month by month. Search covers every page.
- **Copy for stand-up:** what got done, what's on today and what's waiting.
- **[Client view](#client-view):** show a client your list without showing them anyone else's work.
- **Quick add:** Ctrl+Alt+T from any app.

Closing the window leaves Daybook by the clock so quick add keeps working. To quit, right-click its icon there.

## Microsoft Teams

Open **Tasks → Teams inbox** and connect with your work account. Daybook uses the same Microsoft Entra app registration as TaskBoard, with delegated permissions to read chats and identify your account.

- Send a `#task` message without mentioning anyone to create your own to-do. To assign it to someone else, pick their name from Teams' @mention list. The assignment goes to the recipient's inbox.
- **Accept** adds the assignment to today's private Teams category. **Mute** hides that assignment in Daybook. Use **Muted assignments → Unmute** to restore it.
- Quote a captured task in Teams and reply with `#done`, `#wip`, `#blocked`, `#todo` or `#delete` to update it in Daybook. Commands are read from your own replies.

Daybook checks the recent messages from your 20 most recently active chats every 30 seconds while it is running. TaskBoard's video-call background feature still runs from the separate TaskBoard tray app.

## Client view

Shows only the categories you choose, so you can share your list without a client seeing other clients' work.

![Client view, with the background blending the colours of the chosen categories](docs/client-view.png)

1. **Before you share your screen**, click the eye icon or press **Ctrl+Shift+C**. The list that opens shows all your category names.
2. Tick the categories the client can see, then click **Start client view**.
3. When you're done, click **Turn off** at the top right or press **Ctrl+Shift+C** again. Your full list comes straight back.

**How to tell it's on:** there's a dark bar across the top, the background takes the colours of the chosen categories, and the day tabs disappear. Nothing on the page mentions client view, so the client won't know.

**What's hidden:**

- every other category, including in quick add
- past pages, search, Coming up and copy for stand-up
- the Tasks board, Teams inbox and Pomodoro timer
- your own notes, such as "waiting since 8/12", and the ⋯ menu

You can still tick things off and add to-dos. Categories you add while it's on are visible to the client.

**Good to know:**

- It stays on if you close Daybook or a new day starts, until you turn it off.
- It can't spot another client's name typed inside a to-do you're showing.
- Moving a to-do into a visible category makes it visible.
- It isn't a password lock. Use it for sharing your screen, not for handing over your laptop.

## Install

You need Windows 10 or 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download) and [Node.js](https://nodejs.org) 20.19+, 22.12+ or newer.

```powershell
.\install.ps1
```

This builds Daybook and adds it to your Start menu. Run it again to update.

## Agents

An agent — Pi, Claude Code, Cursor, Claude Desktop — can read your pages and change them, with the same
rules the app uses. While Daybook is open it makes every change itself, so an agent can't overwrite
something you were doing, and it tells the agent when you tick a box. New to-dos an agent adds are
written out on the page so you can see them arrive. You can tell it which categories it may touch.
See [docs/agent.md](docs/agent.md).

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
| `src/Daybook` | C# app (WPF + WebView2): the window, the daily rollover and the agent door. Start with `MainWindow.xaml.cs`. |
| `src/Daybook.Core` | The pages themselves: storage, rollover, planner. No Windows in it. Start with `PageStore.cs`. |
| `src/Daybook.Mcp` | The MCP server an agent talks to. Start with `DaybookTools.cs`. |
| `ui` | Svelte 5 interface. Start with `App.svelte`. |
| `tests/Daybook.Tests` | xUnit tests. |
