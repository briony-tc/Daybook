using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Daybook;

public sealed partial class PageStore(string folder, Func<DateOnly> today)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private const int RecentPagesToScan = 30;
    private const int MaxRecentCategories = 5;
    private const int MaxSearchHits = 60;
    private static readonly string[] Colours = ["aqua", "yellow", "pink", "green", "lilac", "coral"];

    /// <summary>
    /// Raised after anything here is written. Daybook is the only thing that writes your pages, so this
    /// catches every change - yours, quick add's, an agent's - and the agent API forwards it to whoever
    /// is watching. Nothing here needs to watch the file system for changes of its own.
    /// </summary>
    public event Action<StoreChange>? Changed;

    // ---- Pages ----

    /// <summary>Opens a day, or today if no date is given. Opening today starts its page if it's new.</summary>
    public PageView Open(DateOnly? date = null)
    {
        var now = today();
        var current = OpenToday();
        var clientView = LoadClientView();
        if (clientView.Since is not null) date = null; // past pages could show other clients
        var planner = LoadPlanner();
        var page = date is { } d && d != now ? Load(d) ?? LaterPage(d, planner) ?? current : current;
        var isToday = page.Date == now;
        return new PageView(page, !isToday, now, Days(), isToday ? RecentCategories(page) : [],
            planner.Later.OrderBy(e => e.Date).ToList(), planner.Repeats, clientView.Since, Fingerprint(page));
    }

    /// <summary>
    /// A day you postponed something to has no page of its own yet, and opening it should show that
    /// something rather than today's page. Nothing here is written back: it isn't the newest page.
    /// </summary>
    private static DayPage? LaterPage(DateOnly date, Planner planner)
    {
        var entries = planner.Later.Where(e => e.Date == date).ToList();
        if (entries.Count == 0) return null;
        var page = new DayPage { Date = date };
        foreach (var group in entries.GroupBy(e => e.Category))
        {
            var category = new Category { Name = group.Key, Colour = group.First().Colour };
            category.Items.AddRange(group.SelectMany(e => e.Items));
            page.Categories.Add(category);
        }
        return page;
    }

    /// <summary>
    /// Saves the newest page. Older ones are a finished record. It isn't always today's page:
    /// an edit can land just after midnight, before the UI has turned the page.
    /// </summary>
    /// <param name="ifMatch">
    /// The <see cref="Fingerprint"/> the caller read. When it no longer matches, someone edited the page in
    /// the meantime, so saving over it would lose their change; the save is refused instead.
    /// </param>
    public void Save(DayPage page, string? ifMatch = null)
    {
        EnsureNewest(page);
        if (ifMatch is not null && Fingerprint(Load(page.Date) ?? new DayPage { Date = page.Date }) != ifMatch)
            throw new InvalidOperationException("Daybook changed since you read it. Read the page again, then try once more.");
        Write(page);
        KeepRepeatsInStep(page);
    }

    /// <summary>
    /// Stands in for the page's content, so a client can hand it back to show the page is as it left it.
    /// Content rather than file bytes, so an edit that changed nothing doesn't look like one.
    /// </summary>
    public static string Fingerprint(DayPage page) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(page, Json)));

    /// <summary>Starts a fresh page, bringing over unfinished categories and their unfinished to-dos.</summary>
    public static DayPage StartPage(DateOnly date, DayPage? previous)
    {
        var page = new DayPage { Date = date };
        if (previous is null) return page;

        foreach (var category in previous.Categories.Where(c => !c.IsComplete()))
        {
            var copy = new Category { Name = category.Name, Colour = category.Colour, Collapsed = category.Collapsed, InClientView = category.InClientView };
            var maxDepth = 0;
            foreach (var item in category.Items.Where(i => !i.Done && !string.IsNullOrWhiteSpace(i.Text)))
            {
                var depth = Math.Min(item.Depth, maxDepth);
                copy.Items.Add(new TodoItem
                {
                    Text = item.Text, Depth = depth, AddedOn = item.AddedOn,
                    Waiting = item.Waiting, InProgress = item.InProgress, TeamsKey = item.TeamsKey, RepeatId = item.RepeatId,
                });
                maxDepth = depth + 1;
            }
            page.Categories.Add(copy);
        }

        page.CarriedFrom = previous.Date;
        page.CarriedCount = page.Categories.Sum(c => c.Items.Count);
        return page;
    }

    private DayPage OpenToday()
    {
        var now = today();
        var planner = LoadPlanner();
        var page = Load(now);
        var isNew = page is null;
        var previous = isNew ? LatestBefore(now) : null;
        page ??= StartPage(now, previous);

        var due = planner.Later.Where(e => e.Date <= now).ToList();
        foreach (var entry in due)
            AddItems(page, entry.Category, entry.Colour, entry.Items);

        if (isNew)
        {
            var lastPage = previous?.Date ?? now.AddDays(-1);
            foreach (var rule in planner.Repeats.Where(r => r.IsDue(now, lastPage)))
            {
                // Still unfinished from last time: one is enough.
                if (page.Categories.SelectMany(c => c.Items).Any(i => i.RepeatId == rule.Id && !i.Done)) continue;
                AddItems(page, rule.Category, rule.Colour, [new TodoItem { Text = rule.Text, AddedOn = now, RepeatId = rule.Id }]);
            }
        }

        // Page first: if we crash between the two, a to-do is still in the planner rather than lost.
        if (isNew || due.Count > 0) Write(page);
        if (due.Count > 0)
        {
            planner.Later.RemoveAll(due.Contains);
            WritePlanner(planner);
        }
        return page;
    }

    /// <param name="forClient">
    /// Set when adding from client view. It settles which category to use if two share a name, so that nothing
    /// private lands where a client can see it.
    /// </param>
    private static Category AddItems(DayPage page, string category, string colour, IEnumerable<TodoItem> items, bool forClient = false)
    {
        var matches = page.Categories.Where(c => SameName(c.Name, category)).ToList();
        var target = forClient
            ? matches.FirstOrDefault(c => c.InClientView)
            : matches.FirstOrDefault(c => !c.InClientView) ?? matches.FirstOrDefault();
        if (target is null)
        {
            target = new Category { Name = category.Trim(), Colour = colour, InClientView = forClient };
            page.Categories.Add(target);
        }
        var existing = page.Categories.SelectMany(c => c.Items).Select(i => i.Id).ToHashSet();
        target.Items.AddRange(items.Where(i => !existing.Contains(i.Id)));
        target.Done = false;
        return target;
    }

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private void EnsureNewest(DayPage page)
    {
        var days = Days();
        if (days.Count == 0 || page.Date != days[0])
            throw new InvalidOperationException("Past pages can't be changed.");
    }

    // ---- Not today ----

    /// <summary>Takes a to-do and its sub-tasks off the page until the given day.</summary>
    public PageView Postpone(DayPage page, string itemId, DateOnly date, string entryId)
    {
        EnsureNewest(page);
        if (date <= today()) throw new InvalidOperationException("Pick a day after today.");
        var category = page.Categories.First(c => c.Items.Any(i => i.Id == itemId));
        var items = category.Items;
        var start = items.FindIndex(i => i.Id == itemId);
        var end = start + 1;
        while (end < items.Count && items[end].Depth > items[start].Depth) end++;

        var block = items.GetRange(start, end - start);
        items.RemoveRange(start, end - start);
        var depth = block[0].Depth;
        foreach (var item in block)
        {
            item.Depth -= depth;
            // This one has been moved; the repeat carries on without it.
            item.RepeatId = null;
        }

        var planner = LoadPlanner();
        planner.Later.Add(new LaterEntry
        {
            Id = entryId, Date = date, Colour = category.Colour, Items = block,
            Category = string.IsNullOrWhiteSpace(category.Name) ? "Misc" : category.Name.Trim(),
        });
        WritePlanner(planner);
        Write(page);
        return Open();
    }

    public PageView BringBack(string entryId)
    {
        var planner = LoadPlanner();
        if (planner.Later.FirstOrDefault(e => e.Id == entryId) is { } entry)
        {
            var page = OpenToday();
            AddItems(page, entry.Category, entry.Colour, entry.Items);
            Write(page);
            planner.Later.Remove(entry);
            WritePlanner(planner);
        }
        return Open();
    }

    // ---- Repeats ----

    /// <summary>Sets how a to-do repeats, or stops it repeating if <paramref name="kind"/> is null.</summary>
    public PageView SetRepeat(DayPage page, string itemId, RepeatKind? kind, DayOfWeek day)
    {
        EnsureNewest(page);
        var category = page.Categories.First(c => c.Items.Any(i => i.Id == itemId));
        var item = category.Items.First(i => i.Id == itemId);
        var planner = LoadPlanner();
        planner.Repeats.RemoveAll(r => r.Id == item.RepeatId);
        if (kind is { } k)
        {
            item.RepeatId ??= Category.NewId();
            planner.Repeats.Add(new RepeatRule
            {
                Id = item.RepeatId, Text = item.Text.Trim(), Colour = category.Colour, Kind = k, Day = day,
                Category = string.IsNullOrWhiteSpace(category.Name) ? "Misc" : category.Name.Trim(),
            });
        }
        else
        {
            item.RepeatId = null;
        }
        WritePlanner(planner);
        Write(page);
        return Open();
    }

    public PageView StopRepeat(string ruleId)
    {
        var planner = LoadPlanner();
        planner.Repeats.RemoveAll(r => r.Id == ruleId);
        WritePlanner(planner);
        return Open();
    }

    /// <summary>Rewording or moving a repeating to-do changes it from now on.</summary>
    private void KeepRepeatsInStep(DayPage page)
    {
        var planner = LoadPlanner();
        var changed = false;
        foreach (var category in page.Categories.Where(c => !string.IsNullOrWhiteSpace(c.Name)))
        foreach (var item in category.Items.Where(i => i.RepeatId is not null && !string.IsNullOrWhiteSpace(i.Text)))
        {
            var rule = planner.Repeats.FirstOrDefault(r => r.Id == item.RepeatId);
            if (rule is null) continue;
            var (text, name) = (item.Text.Trim(), category.Name.Trim());
            if (rule.Text == text && rule.Category == name && rule.Colour == category.Colour) continue;
            (rule.Text, rule.Category, rule.Colour) = (text, name, category.Colour);
            changed = true;
        }
        if (changed) WritePlanner(planner);
    }

    // ---- Client view and quick add ----

    public bool IsClientView => LoadClientView().Since is not null;

    /// <summary>Turns client view on or off, saving the page first if its visible categories were just chosen.</summary>
    public PageView SetClientView(bool on, DayPage? page = null)
    {
        if (page is not null) Save(page);
        WriteFile(ClientViewPath, new ClientView(on ? today() : null));
        Changed?.Invoke(new StoreChange("clientView", today()));
        return Open();
    }

    public IReadOnlyList<RecentCategory> TodaysCategories()
    {
        var clientView = IsClientView;
        return OpenToday().Categories
            .Where(c => !string.IsNullOrWhiteSpace(c.Name) && (!clientView || c.InClientView))
            .Select(c => new RecentCategory(c.Name.Trim(), c.Colour)).ToList();
    }

    public void QuickAdd(string text, string category)
    {
        var page = OpenToday();
        AddItems(page, category, NextColour(page), [new TodoItem { Text = text.Trim(), AddedOn = today() }], forClient: IsClientView);
        Write(page);
    }

    /// <summary>
    /// Adds one to-do to a category, making the category when it isn't there yet. Quick add and the agent API
    /// both come through here, so they file things the same way.
    /// </summary>
    public Category AddTodo(DayPage page, string category, TodoItem item, string? colour = null) =>
        AddItems(page, category, colour ?? NextColour(page), [item], forClient: IsClientView);

    /// <summary>Finds a category by name, or adds an empty one under it.</summary>
    public static Category CategoryFor(DayPage page, string name, string? colour = null)
    {
        var match = page.Categories.FirstOrDefault(c => SameName(c.Name, name));
        if (match is not null) return match;
        var created = new Category { Name = name.Trim(), Colour = colour ?? NextColour(page) };
        page.Categories.Add(created);
        return created;
    }

    /// <summary>A colour no category on the page is using yet, so new ones stay easy to tell apart.</summary>
    private static string NextColour(DayPage page) =>
        Colours.FirstOrDefault(x => page.Categories.All(c => c.Colour != x)) ?? Colours[0];

    // ---- Looking back ----

    /// <summary>What got finished on each day of a month, newest first.</summary>
    public IReadOnlyList<HistoryDay> History(DateOnly month) =>
        Days().Where(d => (d.Year, d.Month) == (month.Year, month.Month))
            .Select(Load).OfType<DayPage>()
            .Select(p => new HistoryDay(p.Date, Finished(p).Select(x => new FinishedItem(x.Category, x.Path)).ToList()))
            .ToList();

    // ---- Search and stand-up ----

    /// <summary>Finds to-dos on every page, newest first. One carried over several days is listed once, at its last day.</summary>
    public IReadOnlyList<SearchHit> Search(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];
        return Days().Select(Load).OfType<DayPage>()
            .SelectMany(p => p.Categories.SelectMany(c => c.Items.Select(i => (Page: p, Category: c, Item: i))))
            .Where(x => words.All(w => $"{x.Category.Name} {x.Item.Text}".Contains(w, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(x => (x.Category.Name.Trim().ToLowerInvariant(), x.Item.Text.Trim().ToLowerInvariant(), x.Item.AddedOn))
            .Take(MaxSearchHits)
            .Select(x => new SearchHit(x.Page.Date, x.Item.Id, x.Category.Name, x.Item.Text, x.Item.Done, x.Item.Waiting))
            .ToList();
    }

    /// <summary>
    /// What got done last time, what's on today, and what's waiting on others, as plain text.
    /// Each to-do goes in one section, with its sub-tasks indented beneath it.
    /// </summary>
    public string Standup()
    {
        var current = OpenToday();
        var previous = LatestBefore(current.Date);
        var sections = new List<string>();

        void Section(string heading, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count > 0) sections.Add($"{heading}\n{string.Join('\n', list)}");
        }

        IEnumerable<string> Todays(Progress progress) =>
            Groups(current).Where(g => ProgressOf(g[0].Item) == progress).SelectMany(WithSubtasks);

        if (previous is not null)
            Section($"Done {previous.Date.ToString("dddd d/M", CultureInfo.InvariantCulture)}", Groups(previous).SelectMany(OnlyDone));
        Section("Done today", Todays(Progress.Done));
        Section("To do today", Todays(Progress.Open));
        Section("Waiting on", Todays(Progress.Waiting));
        return string.Join("\n\n", sections);
    }

    private enum Progress { Open, Waiting, Done }

    private static Progress ProgressOf(TodoItem item) =>
        item.Done ? Progress.Done : item.Waiting ? Progress.Waiting : Progress.Open;

    /// <summary>Each top-level to-do, followed by its sub-tasks.</summary>
    private static List<List<OutlineItem>> Groups(DayPage page)
    {
        var groups = new List<List<OutlineItem>>();
        foreach (var x in Outline(page))
        {
            if (x.Parent is null) groups.Add([]);
            groups[^1].Add(x);
        }
        return groups;
    }

    private static IEnumerable<string> WithSubtasks(List<OutlineItem> group) => group.Select(x =>
    {
        var progress = ProgressOf(x.Item);
        // The section says how the to-do is going, so only mention sub-tasks that differ.
        var differs = x.Parent is not null && progress != ProgressOf(x.Parent);
        return Line(x, !differs ? "" : progress switch
        {
            Progress.Done => " (done)",
            Progress.Waiting => " (waiting)",
            _ => "",
        });
    });

    /// <summary>What was finished, plus any unfinished to-do it was part of.</summary>
    private static IEnumerable<string> OnlyDone(List<OutlineItem> group)
    {
        var lines = new List<string>();
        var parentsAbove = 0; // going upwards, anything indented less than this is a parent of something kept
        foreach (var x in group.AsEnumerable().Reverse())
        {
            if (!x.Item.Done && x.Level >= parentsAbove) continue;
            lines.Insert(0, Line(x, x.Item.Done ? "" : " (in progress)"));
            parentsAbove = x.Level;
        }
        return lines;
    }

    private static string Line(OutlineItem x, string note) =>
        $"{new string(' ', x.Level * 4)}- {(x.Level == 0 ? x.Label : x.Item.Text.Trim())}{note}";

    // A finished to-do speaks for its sub-tasks.
    private static IEnumerable<OutlineItem> Finished(DayPage page) =>
        Outline(page).Where(x => x.Item.Done && x.Parent is not { Done: true });

    private sealed record OutlineItem(TodoItem Item, TodoItem? Parent, int Level, string Category, string Path)
    {
        public string Label => Category.Length == 0 ? Path : $"{Category}: {Path}";
    }

    private static IEnumerable<OutlineItem> Outline(DayPage page)
    {
        foreach (var category in page.Categories)
        {
            var above = new List<TodoItem>();
            foreach (var item in category.Items.Where(i => !string.IsNullOrWhiteSpace(i.Text)))
            {
                above.RemoveAll(a => a.Depth >= item.Depth);
                var path = string.Join(" - ", above.Append(item).Select(a => a.Text.Trim()));
                yield return new OutlineItem(item, above.LastOrDefault(), above.Count, category.Name.Trim(), path);
                above.Add(item);
            }
        }
    }

    // ---- Files ----

    /// <summary>Every day that has a page, newest first. Dates in the future (a wrong clock) are ignored.</summary>
    private List<DateOnly> Days()
    {
        if (!Directory.Exists(folder)) return [];
        var now = today();
        return Directory.EnumerateFiles(folder, "*.json")
            .Select(f => DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null)
            .OfType<DateOnly>()
            .Where(d => d <= now)
            .OrderDescending()
            .ToList();
    }

    private DayPage? LatestBefore(DateOnly date) =>
        Days().Where(d => d < date).Select(Load).FirstOrDefault(p => p is not null);

    private List<RecentCategory> RecentCategories(DayPage page) =>
        Days().Where(d => d < page.Date).Take(RecentPagesToScan)
            .Select(Load).OfType<DayPage>()
            .SelectMany(p => p.Categories)
            .Where(c => !string.IsNullOrWhiteSpace(c.Name))
            .DistinctBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ExceptBy(page.Categories.Select(c => c.Name.Trim()), c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Take(MaxRecentCategories)
            .Select(c => new RecentCategory(c.Name.Trim(), c.Colour))
            .ToList();

    private string PathFor(DateOnly date) =>
        Path.Combine(folder, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");

    private string PlannerPath => Path.Combine(folder, "planner.json");

    private DayPage? Load(DateOnly date)
    {
        var page = Read<DayPage>(PathFor(date));
        if (page is not null) page.Date = date;
        return page;
    }

    private void Write(DayPage page)
    {
        WriteFile(PathFor(page.Date), page);
        Changed?.Invoke(new StoreChange("page", page.Date));
    }

    private Planner LoadPlanner() => Read<Planner>(PlannerPath) ?? new Planner();

    private string ClientViewPath => Path.Combine(folder, "client-view.json");

    private ClientView LoadClientView() => Read<ClientView>(ClientViewPath) ?? new ClientView(null);

    private void WritePlanner(Planner planner)
    {
        WriteFile(PlannerPath, planner);
        Changed?.Invoke(new StoreChange("planner", today()));
    }

    private static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            if (JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) is { } value) return value;
        }
        catch (JsonException) { }

        // Unreadable: set it aside rather than overwrite it, so nothing is lost.
        File.Move(path, $"{path}.unreadable-{DateTime.Now:yyyyMMddHHmmssfff}");
        return null;
    }

    private void WriteFile<T>(string path, T value)
    {
        Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        // Write then swap, so a crash mid-save can't leave half a file behind.
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, overwrite: true);
    }
}
