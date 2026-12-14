# Daybook for agents

An agent can read your pages and change them, in the same words you'd use in the app: today's page,
categories, to-dos, statuses. It comes in as a [Model Context Protocol](https://modelcontextprotocol.io)
server, so anything that speaks MCP — Pi, Claude Code, Cursor, Claude Desktop — can plug in.

## How it works

**Daybook stays the only thing that writes your pages.** While it's open, an agent's request goes to
Daybook itself, over a local port, and Daybook makes the change on its own UI thread and redraws the
window to match. That's why an agent can't land on top of something you were doing, and why a change
you make reaches the agent a moment later: there is one writer, and it tells everyone.

While Daybook is shut there's nobody to stand in front of the files, so the server reads and writes
them directly with Daybook's own storage code. If Daybook is open but its door isn't answering, the
server refuses to write rather than guess.

```
agent  ⇄  Daybook.Mcp (stdio)  ⇄  http://127.0.0.1:<port>  ⇄  Daybook  →  %APPDATA%\Daybook\pages
                                       token in agent.json        ↑
                                       events stream ─────────────┘ every change, yours or an agent's
```

- Bound to `127.0.0.1` on a port picked at start. Nothing else on the network can see it.
- Every call needs the token in `%APPDATA%\Daybook\agent.json`, which only your own account can read.
  Anything on this machine can reach the port; only you can use it.
- `GET /agent/events` is a server-sent event stream of every change, with `Last-Event-ID` so a
  watcher that dropped gets told what it missed.
- A save carries the `etag` of the page it was read from. If the page moved in between, the save is
  refused instead of quietly overwriting your edit.

## Plug one in

Run `.\install.ps1` once — it puts the server at
`%LOCALAPPDATA%\Programs\Daybook\mcp\Daybook.Mcp.exe`. Then tell your agent where it is.

**Pi**

```powershell
pi mcp add daybook -- "$env:LOCALAPPDATA\Programs\Daybook\mcp\Daybook.Mcp.exe"
pi mcp list
```

**Claude Code** (`.mcp.json` in a project, or `claude mcp add daybook --scope user -- ...`)

```json
{
  "mcpServers": {
    "daybook": {
      "command": "C:\\Users\\you\\AppData\\Local\\Programs\\Daybook\\mcp\\Daybook.Mcp.exe"
    }
  }
}
```

**Cursor / Claude Desktop** use the same block, under `mcpServers`.

During development you can run the project instead of the published exe, but build it first and start
the dll (`dotnet src\Daybook.Mcp\bin\Debug\net10.0-windows\Daybook.Mcp.dll`) — `dotnet run` prints
build output on stdout, which is the protocol's channel.

## What the agent gets

| Tool | |
|---|---|
| `daybook_today` | The page: categories, to-dos with ids and statuses, what's postponed, what repeats. |
| `daybook_search` | Across every page kept, newest first. |
| `daybook_history` | What got finished, day by day, for a month. |
| `daybook_standup` | The stand-up note, as plain text. |
| `daybook_add` | Add any number of to-dos, with category, status, indent, repeat. |
| `daybook_update` | Tick off, reword, move, re-indent or set a repeat — any number at once. |
| `daybook_remove` | Delete, postpone to a later day, or bring something back. |
| `daybook_wait` | Come back when something changes, including when *you* tick a box. |

A to-do is pointed at by its id or by words from its text. If two would do, the call says which ones
it was choosing between rather than picking one. Past pages are a record and refuse to be changed.

`daybook_wait` is the one to use instead of asking again and every few seconds: MCP has no way to wake
an agent up on its own, so a waiting call is how a change you make in the app reaches it.

## What it's allowed to touch

By default, everything. Say otherwise in `%APPDATA%\Daybook\mcp.json`:

```json
{ "categories": ["Work", "Acme"], "readOnly": false }
```

Anything outside the list is refused, with the list in the message, and nothing is half-changed on the
way. `DAYBOOK_CATEGORIES="Work,Acme"` and `DAYBOOK_READ_ONLY=1` do the same for one agent, and
`daybook_today` always states the current scope so the agent knows its leash before it tries.

## In the app

When a change comes from an agent, the page writes itself out — new to-dos typed a character at a
time, a to-do that only got ticked flashing once — so it's obvious the change wasn't yours. Quick add
and your own typing don't animate.

## Developing it

| | |
|---|---|
| `src/Daybook.Core` | The pages: storage, rollover, planner. No Windows in it. |
| `src/Daybook/AgentApi.cs` | The door: the local port, the token, the event stream. |
| `src/Daybook.Mcp` | The MCP server: the tools, the scope, the fallback when Daybook is shut. |

```powershell
dotnet test                        # includes the door (token, round trip, event stream) and the tools
npm run check --prefix ui
```

To watch it by hand, start Daybook and:

```powershell
$note = Get-Content "$env:APPDATA\Daybook\agent.json" | ConvertFrom-Json
Invoke-RestMethod "http://127.0.0.1:$($note.port)/agent/health" -Headers @{ Authorization = "Bearer $($note.token)" }
```
