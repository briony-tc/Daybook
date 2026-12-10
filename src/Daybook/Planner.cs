namespace Daybook;

/// <summary>What's due on future pages. Saved as pages/planner.json.</summary>
public sealed class Planner
{
    public List<LaterEntry> Later { get; set; } = [];
    public List<RepeatRule> Repeats { get; set; } = [];
}

/// <summary>A to-do, with its sub-tasks, put off until a later day.</summary>
public sealed class LaterEntry
{
    public string Id { get; set; } = Daybook.Category.NewId();
    public DateOnly Date { get; set; }
    public string Category { get; set; } = "";
    public string Colour { get; set; } = "aqua";
    public List<TodoItem> Items { get; set; } = [];
}

public enum RepeatKind { Daily, Weekdays, Weekly }

public sealed class RepeatRule
{
    public string Id { get; set; } = Daybook.Category.NewId();
    public string Text { get; set; } = "";
    public string Category { get; set; } = "";
    public string Colour { get; set; } = "aqua";
    public RepeatKind Kind { get; set; }

    /// <summary>Which day, for weekly repeats.</summary>
    public DayOfWeek Day { get; set; }

    /// <param name="date">The page being started.</param>
    /// <param name="lastPage">The page before it, so a weekly to-do isn't missed if its day was skipped.</param>
    public bool IsDue(DateOnly date, DateOnly lastPage)
    {
        switch (Kind)
        {
            case RepeatKind.Daily: return true;
            case RepeatKind.Weekdays: return date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            default:
                var daysSince = ((int)date.DayOfWeek - (int)Day + 7) % 7;
                return date.AddDays(-daysSince) > lastPage;
        }
    }
}

public sealed record FinishedItem(string Category, string Text);

public sealed record HistoryDay(DateOnly Date, IReadOnlyList<FinishedItem> Done);

public sealed record SearchHit(DateOnly Date, string ItemId, string Category, string Text, bool Done, bool Waiting);
