using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Daybook;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Daybook.Mcp;

/// <summary>
/// What an agent can ask for. Four ways to look and four to change, each of the last four taking any
/// number of to-dos at once, so a whole plan is one call rather than twenty.
/// </summary>
[McpServerToolType]
public sealed class DaybookTools
{
    private readonly DaybookGateway _gw;
    private readonly Scope _scope;

    public DaybookTools(DaybookGateway gateway, Scope scope)
    {
        _gw = gateway;
        _scope = scope;
    }

    // ---- Looking ----

    [McpServerTool(Name = "daybook_today"), Description(
        "Read a day's page: every category with its to-dos, each one carrying an id, a status " +
        "(todo, progress, blocked, done) and an indent, plus what's postponed to a later day, what repeats, " +
        "and an etag. Anything you change with the other tools goes onto today's page.")]
    public Task<CallToolResult> Today([Description("Which day as yyyy-MM-dd. Leave out for today. Past days are a record, not an edit.")] string? date = null) =>
        Spoken(async () => await Page(Date(date)));

    [McpServerTool(Name = "daybook_search"), Description(
        "Find to-dos across every page Daybook has kept, newest first. All the words have to appear in the " +
        "to-do or its category.")]
    public Task<CallToolResult> Search([Description("Words to look for, e.g. \"deploy\" or \"acme invoice\".")] string query) =>
        Spoken(() => Hits(query));

    [McpServerTool(Name = "daybook_history"), Description("What got finished, day by day, for one month. Newest day first.")]
    public Task<CallToolResult> History([Description("The month as yyyy-MM, e.g. 2026-12.")] string month) =>
        Spoken(async () =>
        {
            if (!DateOnly.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
                throw new InvalidOperationException("Say the month as yyyy-MM.");
            return (await _gw.History(first)).Select(d => new HistoryOut(
                d.Date.ToString("yyyy-MM-dd"), d.Done.Select(x => new FinishedOut(x.Category, x.Text)).ToList())).ToList();
        });

    [McpServerTool(Name = "daybook_standup"), Description(
        "The stand-up note, as Daybook writes it: what got done yesterday, what's done today, what's on today, " +
        "and what's waiting on someone else. Plain text, ready to paste.")]
    public Task<CallToolResult> Standup() => Spoken(() => StandupText());

    // ---- Changing ----

    [McpServerTool(Name = "daybook_add"), Description(
        "Add to-dos to today. Takes any number at once. A category is created if it doesn't exist; sub-tasks " +
        "are a to-do with a deeper indent than the one above it.")]
    public Task<CallToolResult> Add(
        [Description("The to-dos, in the order you want them on the page.")] NewTodo[] items,
        [Description("Category for them all, unless one names its own.")] string? category = null) =>
        Spoken(() => AddTodos(items, category));

    [McpServerTool(Name = "daybook_update"), Description(
        "Change to-dos already on today's page: tick them off, set their status, reword them, move them to " +
        "another category, re-indent them, or say how they repeat. Takes any number at once. Point at each one " +
        "by its id or by words from its text.")]
    public Task<CallToolResult> Update([Description("What to change, one entry per to-do.")] EditTodo[] items) =>
        Spoken(() => ChangeTodos(items));

    [McpServerTool(Name = "daybook_remove"), Description(
        "Take to-dos off today. delete: gone, with anything under them (a repeating to-do stops repeating too). " +
        "postpone: put off to a later day, and they come back on their own that morning. bring_back: pull back " +
        "something already postponed, by the id from today's 'later' list.")]
    public Task<CallToolResult> Remove(
        [Description("Which to-dos, by id or words from the text. For bring_back, the postponed entry ids.")] string[] items,
        [Description("delete, postpone or bring_back.")] string action,
        [Description("For postpone: the day to bring it back, yyyy-MM-dd, which has to be after today.")] string? date = null) =>
        Spoken(() => TakeOff(items, action, date));

    [McpServerTool(Name = "daybook_wait"), Description(
        "Wait for something to happen instead of asking again and again. With no arguments it comes back on the " +
        "next change to your pages, whoever made it - so if you tick a box in Daybook, this returns. Give it text " +
        "to wait for a particular to-do, and a status to wait for it to reach that status. If it's already true, " +
        "it returns straight away.")]
    public Task<CallToolResult> Wait(
        [Description("Wait for a to-do whose text contains this. Leave out to wake on any change at all.")] string? contains = null,
        [Description("Wait until that to-do has this status: todo, progress, blocked or done.")] string? status = null,
        [Description("Give up after this many seconds. Default 60, most 600.")] int seconds = 60) =>
        Spoken(() => HoldOn(contains, status, seconds));

    /// <summary>
    /// A refusal is for the agent to read and act on - "that category isn't yours", "two to-dos would do" -
    /// so it goes back as the answer with the reason in it. Letting it out as a server error would strip
    /// the reason out, which is the one part the agent needs.
    /// </summary>
    private static async Task<CallToolResult> Spoken<T>(Func<Task<T>> what)
    {
        try
        {
            var value = await what();
            return value is string text
                ? Said(text)
                : Said(JsonSerializer.Serialize(value, Json));
        }
        catch (InvalidOperationException refusal) { return Refused(refusal.Message); }
        catch (Exception broke) { return Refused($"that didn't work: {broke.GetType().Name}: {broke.Message}"); }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CallToolResult Said(string text) =>
        new() { Content = [new TextContentBlock { Text = text }] };

    private static CallToolResult Refused(string why) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = why }] };

    // ---- What each tool actually does ----

    internal async Task<DayOut> Page(DateOnly? date)
    {
        var view = await _gw.Open(date);
        return new DayOut(
            view.Page.Date.ToString("yyyy-MM-dd"),
            view.ReadOnly,
            view.ClientViewSince is not null,
            view.Page.CarriedFrom?.ToString("yyyy-MM-dd"),
            view.Page.CarriedCount,
            view.Etag,
            _scope.Describe,
            view.Page.Categories.Select(Category).ToList(),
            view.Later.Select(l => new LaterOut(l.Id, l.Date.ToString("yyyy-MM-dd"), l.Category,
                l.Items.Select(i => i.Text.Trim()).ToList())).ToList(),
            view.Repeats.Select(r => new RepeatOut(r.Id, r.Text, r.Category,
                r.Kind.ToString().ToLowerInvariant(),
                r.Kind == RepeatKind.Weekly ? r.Day.ToString().ToLowerInvariant() : null)).ToList());
    }

    internal async Task<List<HitOut>> Hits(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new InvalidOperationException("Give something to search for.");
        return (await _gw.Search(query.Trim())).Select(h => new HitOut(
            h.Date.ToString("yyyy-MM-dd"), Short(h.ItemId), h.Category, h.Text.Trim(),
            h.Done ? "done" : h.Waiting ? "blocked" : "todo")).ToList();
    }

    internal Task<string> StandupText() => _gw.Standup();

    internal async Task<string> AddTodos(NewTodo[] items, string? category = null)
    {
        if (items.Length == 0) throw new InvalidOperationException("Nothing to add.");
        var view = await _gw.Open();
        var page = view.Page;
        var repeats = new List<(TodoItem Item, string? Kind)>();
        foreach (var todo in items)
        {
            if (string.IsNullOrWhiteSpace(todo.Text)) throw new InvalidOperationException("Every to-do needs some text.");
            var where = todo.Category ?? category ?? "";
            _scope.Guard(where, "add to-dos to");
            var item = new TodoItem
            {
                Text = todo.Text.Trim(), AddedOn = view.Today, Depth = Math.Max(0, todo.Depth ?? 0),
            };
            if (todo.Status is not null) SetStatus(item, todo.Status);
            _gw.Store.AddTodo(page, where, item, todo.Colour);
            if (todo.Repeat is not null) repeats.Add((item, Repeat(todo.Repeat)));
        }

        await _gw.Save(page, view.Etag);
        foreach (var (item, kind) in repeats)
            if (kind is not null) view = await _gw.SetRepeat(page, item.Id, kind, view.Today.DayOfWeek);
        return $"Added {items.Length} to {view.Page.Date:yyyy-MM-dd}.\n\n{Outline(view)}";
    }

    internal async Task<string> ChangeTodos(EditTodo[] items)
    {
        if (items.Length == 0) throw new InvalidOperationException("Nothing to change.");
        var view = await _gw.Open();
        var page = view.Page;
        var done = new List<string>();
        var repeats = new List<(TodoItem Item, string? Kind)>();

        foreach (var edit in items)
        {
            var (category, item) = Find(page, edit.Item);
            _scope.Guard(category.Name, "change to-dos in");

            if (edit.Text is not null)
            {
                item.Text = edit.Text.Trim();
                done.Add($"reworded to '{item.Text}'");
            }
            if (edit.Status is not null)
            {
                SetStatus(item, edit.Status);
                done.Add($"{item.Text} -> {StatusOf(item)}");
            }
            if (edit.Category is not null && !Same(category.Name, edit.Category))
            {
                _scope.Guard(edit.Category, "move to-dos into");
                var block = Cut(category, item);
                Shift(block, (edit.Depth ?? item.Depth) - block[0].Depth);
                PageStore.CategoryFor(page, edit.Category).Items.AddRange(block);
                Prune(page, category);
                done.Add($"moved '{item.Text}' to {edit.Category.Trim()}");
            }
            else if (edit.Depth is not null)
            {
                var block = Cut(category, item);
                Shift(block, edit.Depth.Value - block[0].Depth);
                category.Items.AddRange(block);
                done.Add($"{item.Text} -> indent {block[0].Depth}");
            }
            if (edit.Repeat is not null) repeats.Add((item, Repeat(edit.Repeat)));
        }

        await _gw.Save(page, view.Etag);
        foreach (var (item, kind) in repeats)
            view = kind is null
                ? await _gw.StopRepeat(item.RepeatId ?? "")
                : await _gw.SetRepeat(page, item.Id, kind, view.Today.DayOfWeek);

        return string.Join("\n", done) + "\n\n" + Outline(view);
    }

    internal async Task<string> TakeOff(string[] items, string action, string? date = null)
    {
        if (items.Length == 0) throw new InvalidOperationException("Nothing to remove.");
        switch (action.Trim().ToLowerInvariant().Replace('-', '_'))
        {
            case "delete":
            {
                var view = await _gw.Open();
                var page = view.Page;
                var gone = new List<string>();
                var stopped = new List<string>();
                foreach (var reference in items)
                {
                    var (category, item) = Find(page, reference);
                    _scope.Guard(category.Name, "delete to-dos in");
                    if (item.RepeatId is not null) stopped.Add(item.RepeatId);
                    var count = Cut(category, item).Count;
                    Prune(page, category);
                    gone.Add(count > 1 ? $"{item.Text} (and {count - 1} under it)" : item.Text);
                }
                await _gw.Save(page, view.Etag);
                var after = view;
                foreach (var rule in stopped) after = await _gw.StopRepeat(rule);
                return $"Deleted {string.Join(", ", gone.Select(t => $"'{t}'"))}.\n\n{Outline(after)}";
            }
            case "postpone":
            {
                var when = Date(date) ?? throw new InvalidOperationException(
                    "postpone needs a day: date, as yyyy-MM-dd.");
                var view = await _gw.Open();
                var moved = new List<string>();
                foreach (var reference in items)
                {
                    var (category, item) = Find(view.Page, reference);
                    _scope.Guard(category.Name, "postpone to-dos in");
                    moved.Add(item.Text);
                    view = await Tidy(await _gw.Postpone(view.Page, item.Id, when));
                }
                return $"Postponed {string.Join(", ", moved.Select(t => $"'{t}'"))} to {when:yyyy-MM-dd}.\n\n{Outline(view)}";
            }
            case "bring_back":
            {
                var view = await _gw.Open();
                foreach (var entry in items) view = await _gw.BringBack(entry.Trim());
                return $"Brought back {items.Length} to {view.Page.Date:yyyy-MM-dd}.\n\n{Outline(view)}";
            }
            default:
                throw new InvalidOperationException("action is delete, postpone or bring_back.");
        }
    }

    internal async Task<WaitOut> HoldOn(string? contains = null, string? status = null, int seconds = 60)
    {
        var wanted = status is null ? null : Status(status);
        var budget = TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 600));
        var began = DateTime.UtcNow;

        bool Satisfied(PageView view) =>
            (contains is null && wanted is null) ||
            view.Page.Categories.SelectMany(c => c.Items).Any(i =>
                (contains is null || i.Text.Contains(contains, StringComparison.OrdinalIgnoreCase)) &&
                (wanted is null || StatusOf(i) == wanted));

        var current = await _gw.Open();
        if (Satisfied(current)) return Answer(true, began, current, contains, wanted, "It was already so.");

        using var until = new CancellationTokenSource(budget);
        if (await _gw.DaybookIsOpen())
        {
            await foreach (var _ in _gw.Watch(await _gw.LatestEvent(), until.Token))
            {
                current = await _gw.Open();
                if (Satisfied(current)) return Answer(true, began, current, contains, wanted, "It happened.");
            }
        }

        // Daybook is shut, so there's no stream to sit on: the files are the only thing that could move.
        while (DateTime.UtcNow < began + budget)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            current = await _gw.Open();
            if (Satisfied(current)) return Answer(true, began, current, contains, wanted, "The files changed.");
        }
        return Answer(false, began, current, contains, wanted,
            $"Nothing after {(int)budget.TotalSeconds}s. " +
            (await _gw.DaybookIsOpen() ? "" : "Daybook is closed, so only another agent could have changed anything."));
    }

    private static WaitOut Answer(bool matched, DateTime began, PageView view, string? contains, string? status, string why)
    {
        var item = view.Page.Categories.SelectMany(c => c.Items).FirstOrDefault(i =>
            (contains is null || i.Text.Contains(contains, StringComparison.OrdinalIgnoreCase)) &&
            (status is null || StatusOf(i) == status));
        return new WaitOut(matched, (int)Math.Round((DateTime.UtcNow - began).TotalSeconds), why,
            item is null ? null : new ItemOut(Short(item.Id), item.Text.Trim(), StatusOf(item), item.Depth,
                item.RepeatId is null ? null : "repeats"));
    }

    // ---- Pointing at one to-do ----

    /// <summary>
    /// Finds one to-do by its id (or the start of it) or by words from its text. Refuses to guess when
    /// more than one would do, and says which ones it was choosing between.
    /// </summary>
    private static (Category Category, TodoItem Item) Find(DayPage page, string reference)
    {
        var wanted = reference.Trim();
        if (wanted.Length == 0) throw new InvalidOperationException("Say which to-do you mean.");
        var pairs = page.Categories.SelectMany(c => c.Items.Select(i => (Category: c, Item: i))).ToList();

        foreach (var hits in new[]
                 {
                     pairs.Where(p => p.Item.Id.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).ToList(),
                     pairs.Where(p => Same(p.Item.Text, wanted)).ToList(),
                     pairs.Where(p => p.Item.Text.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList(),
                 })
        {
            if (hits.Count == 1) return hits[0];
            if (hits.Count > 1)
                throw new InvalidOperationException(
                    $"'{wanted}' could be any of: {string.Join("; ", hits.Select(h => $"{h.Item.Text.Trim()} [{Short(h.Item.Id)}]"))}. " +
                    "Use the id to mean one of them.");
        }
        throw new InvalidOperationException(
            $"Nothing on {page.Date:yyyy-MM-dd} says '{wanted}'. On the page: " +
            string.Join("; ", pairs.Select(p => $"{p.Item.Text.Trim()} ({StatusOf(p.Item)})")));
    }

    /// <summary>Takes a to-do out of its category, along with everything indented under it.</summary>
    private static List<TodoItem> Cut(Category from, TodoItem item)
    {
        var start = from.Items.IndexOf(item);
        var end = start + 1;
        while (end < from.Items.Count && from.Items[end].Depth > item.Depth) end++;
        var block = from.Items.GetRange(start, end - start);
        from.Items.RemoveRange(start, end - start);
        return block;
    }

    private static void Shift(List<TodoItem> block, int by)
    {
        if (by == 0) return;
        foreach (var item in block) item.Depth = Math.Max(0, item.Depth + by);
    }

    /// <summary>A category the change emptied goes with it, rather than sitting there as a husk.</summary>
    private static void Prune(DayPage page, Category category)
    {
        if (category.Items.Count == 0) page.Categories.Remove(category);
    }

    /// <summary>Same again after a change Daybook made itself, where the page was already written.</summary>
    private async Task<PageView> Tidy(PageView view)
    {
        var emptied = view.Page.Categories.Where(c => c.Items.Count == 0).ToList();
        if (emptied.Count == 0) return view;
        foreach (var category in emptied) view.Page.Categories.Remove(category);
        await _gw.Save(view.Page, view.Etag);
        return await _gw.Open();
    }

    // ---- Small translations ----

    private static readonly Dictionary<string, string> Statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["todo"] = "todo", ["to do"] = "todo", ["to-do"] = "todo", ["open"] = "todo", ["not started"] = "todo",
        ["progress"] = "progress", ["wip"] = "progress", ["in progress"] = "progress", ["doing"] = "progress",
        ["blocked"] = "blocked", ["waiting"] = "blocked", ["waiting on"] = "blocked",
        ["done"] = "done", ["complete"] = "done", ["finished"] = "done",
    };

    private static string StatusOf(TodoItem item) =>
        item.Done ? "done" : item.Waiting ? "blocked" : item.InProgress ? "progress" : "todo";

    private static string Status(string wanted) => Statuses.TryGetValue(wanted.Trim(), out var found) ? found
        : throw new InvalidOperationException($"Status is todo, progress, blocked or done - not '{wanted}'.");

    private static void SetStatus(TodoItem item, string wanted)
    {
        var lane = Status(wanted);
        (item.Done, item.Waiting, item.InProgress) = (lane == "done", lane == "blocked", lane == "progress");
    }

    private static string? Repeat(string kind) => kind.Trim().ToLowerInvariant() switch
    {
        "none" or "never" or "off" => null,
        "daily" or "every day" or "day" => "daily",
        "weekdays" or "workdays" or "week days" => "weekdays",
        "weekly" or "week" => "weekly",
        var other => throw new InvalidOperationException($"Repeats are daily, weekdays, weekly or none - not '{other}'."),
    };

    private static DateOnly? Date(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : throw new InvalidOperationException($"Say the day as yyyy-MM-dd, not '{text}'.");
    }

    private static string Short(string id) => id[..8];

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // ---- What the agent sees ----

    private static CategoryOut Category(Category category) => new(
        category.Name.Trim(), category.Colour,
        category.Items.Count(i => !i.Done && !string.IsNullOrWhiteSpace(i.Text)),
        category.Items.Count(i => i.Done),
        category.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text))
            .Select(i => new ItemOut(Short(i.Id), i.Text.Trim(), StatusOf(i), i.Depth,
                i.RepeatId is null ? null : "repeats")).ToList());

    /// <summary>The page as a few lines of text: quicker to read back than JSON, and enough to check a change landed.</summary>
    private static string Outline(PageView view)
    {
        var items = view.Page.Categories.SelectMany(c => c.Items).ToList();
        var text = new StringBuilder();
        text.Append($"{view.Page.Date:yyyy-MM-dd}");
        if (view.Page.CarriedCount > 0) text.Append($" · {view.Page.CarriedCount} carried over");
        text.Append($" · {items.Count(i => !i.Done)} open, {items.Count(i => i.Done)} done");
        if (view.Later.Count > 0) text.Append($", {view.Later.Count} for later");
        text.Append('\n');
        foreach (var category in view.Page.Categories.Where(c => c.Items.Any(i => !string.IsNullOrWhiteSpace(i.Text))))
        {
            text.Append($"\n{category.Name.Trim()} ({category.Colour})");
            foreach (var item in category.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text)))
                text.Append($"\n{new string(' ', item.Depth * 2)}[{Marker(item)}] {item.Text.Trim()}");
            text.Append('\n');
        }
        return text.ToString().Trim();
    }

    private static string Marker(TodoItem item) => item.Done ? "x" : item.Waiting ? "~" : item.InProgress ? ">" : " ";

    // ---- Shapes ----

    public sealed record NewTodo(
        [property: Description("What needs doing, in a few words.")] string Text,
        [property: Description("Category to file it under; made if it isn't there. Falls back to the one given for the whole call.")] string? Category = null,
        [property: Description("todo, progress or blocked. Left out means todo.")] string? Status = null,
        [property: Description("Indent: 0 for a to-do of its own, 1 or more for a sub-task of the one above it.")] int? Depth = null,
        [property: Description("A colour for a new category: aqua, yellow, pink, green, lilac or coral.")] string? Colour = null,
        [property: Description("daily, weekdays or weekly, if it should come back on its own.")] string? Repeat = null);

    public sealed record EditTodo(
        [property: Description("Which to-do: its id (or the start of it), or words from its text.")] string Item,
        [property: Description("New wording, if it's changing.")] string? Text = null,
        [property: Description("todo, progress, blocked or done.")] string? Status = null,
        [property: Description("Another category to move it to, with whatever hangs under it.")] string? Category = null,
        [property: Description("New indent: 0 for a to-do of its own, 1 or more for a sub-task.")] int? Depth = null,
        [property: Description("daily, weekdays, weekly or none.")] string? Repeat = null);

    public sealed record ItemOut(string Id, string Text, string Status, int Depth, string? Repeat);

    public sealed record CategoryOut(string Name, string Colour, int Open, int Done, List<ItemOut> Items);

    public sealed record LaterOut(string Id, string Date, string Category, List<string> Items);

    public sealed record RepeatOut(string Id, string Text, string Category, string Kind, string? Day);

    public sealed record DayOut(
        string Date, bool ReadOnly, bool ClientView, string? CarriedFrom, int CarriedCount, string Etag,
        string Scope, List<CategoryOut> Categories, List<LaterOut> Later, List<RepeatOut> Repeats);

    public sealed record HitOut(string Date, string Id, string Category, string Text, string Status);

    public sealed record FinishedOut(string Category, string Text);

    public sealed record HistoryOut(string Date, List<FinishedOut> Done);

    public sealed record WaitOut(bool Matched, int WaitedSeconds, string Why, ItemOut? Item);
}
