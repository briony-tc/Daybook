namespace Daybook;

/// <summary>One day's to-do list. Saved as pages/yyyy-MM-dd.json.</summary>
public sealed class DayPage
{
    public DateOnly Date { get; set; }
    public DateOnly? CarriedFrom { get; set; }
    public int CarriedCount { get; set; }
    public List<Category> Categories { get; set; } = [];
}

public sealed class Category
{
    public string Id { get; set; } = NewId();
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "aqua";

    /// <summary>Only used while the category has no to-dos; otherwise it is done when they all are.</summary>
    public bool Done { get; set; }
    public bool Collapsed { get; set; }

    /// <summary>Whether it can be seen in client view.</summary>
    public bool InClientView { get; set; }
    public List<TodoItem> Items { get; set; } = [];

    public bool IsComplete() => Items.Count > 0 ? Items.All(i => i.Done) : Done;

    public static string NewId() => Guid.NewGuid().ToString("N");
}

/// <summary>Items are a flat outline: an item's sub-tasks are the deeper items that follow it.</summary>
public sealed class TodoItem
{
    public string Id { get; set; } = Category.NewId();
    public string Text { get; set; } = "";
    public bool Done { get; set; }
    public int Depth { get; set; }

    /// <summary>With someone else for now.</summary>
    public bool Waiting { get; set; }
    public bool InProgress { get; set; }
    public string? TeamsKey { get; set; }

    /// <summary>The <see cref="RepeatRule"/> this came from, if it repeats.</summary>
    public string? RepeatId { get; set; }
    public DateOnly AddedOn { get; set; }
}

public sealed record RecentCategory(string Name, string Colour);

/// <summary>Something under the pages folder was written, and what it was.</summary>
public sealed record StoreChange(string What, DateOnly Date);

/// <summary>Everything the UI needs to show one page.</summary>
/// <param name="Etag">Changes whenever the page's content does. Send it back with a save to prove
/// nobody edited the page in between. See <see cref="PageStore.Save"/>.</param>
public sealed record PageView(
    DayPage Page,
    bool ReadOnly,
    DateOnly Today,
    IReadOnlyList<DateOnly> Days,
    IReadOnlyList<RecentCategory> RecentCategories,
    IReadOnlyList<LaterEntry> Later,
    IReadOnlyList<RepeatRule> Repeats,
    DateOnly? ClientViewSince,
    string Etag);

/// <summary>While on, only categories picked for a client are shown. Saved as pages/client-view.json.</summary>
public sealed record ClientView(DateOnly? Since);
