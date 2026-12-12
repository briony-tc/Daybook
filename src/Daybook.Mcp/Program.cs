using Daybook.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// stdout carries the protocol, so nothing we have to say about ourselves can go there. stderr is where
// an MCP client looks when a server misbehaves, which is exactly where these belong.
var gateway = new DaybookGateway();
var scope = Scope.Read(gateway.DataFolder);
Console.Error.WriteLine($"[daybook] pages: {gateway.PagesFolder}");
Console.Error.WriteLine(await gateway.DaybookIsOpen()
    ? "[daybook] Daybook is open: it makes the changes itself and tells us what moved."
    : "[daybook] Daybook is closed: changes go straight to the files.");
Console.Error.WriteLine($"[daybook] {scope.Describe}");

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders(); // the console logger writes to stdout, and stdout is not ours
builder.Services.AddSingleton(gateway);
builder.Services.AddSingleton(scope);
builder.Services.AddMcpServer(options =>
{
    options.ServerInfo = new() { Name = "daybook", Title = "Daybook", Version = "1.0" };
    options.ServerInstructions = """
        Daybook is a daily to-do notebook on this machine. Everything lives on today's page: categories,
        each holding to-dos at an indent level, where a deeper item is a sub-task of the one above it.
        A to-do's status is todo, progress, blocked (it's with someone else) or done.

        daybook_today is where to start. Point at a to-do with its id, or with words from its text - if
        two would do, the call says which ones it was choosing between rather than picking.

        add, update and remove each take any number of to-dos at once, so a whole plan is one call.
        Changes land on today's page; past days are a finished record and refuse to be changed.
        Postponed to-dos come back on their own on the day they were put off to.

        Don't poll. daybook_wait comes back when something actually changed - including when the person
        using Daybook ticks a box - so wait for the change you're waiting for instead of asking again.

        Only the categories you're allowed to change are listed in the scope line of daybook_today.
        Anything else is refused, and nothing is half-changed on the way.
        """;
})
    .WithStdioServerTransport()
.WithTools<DaybookTools>();

using var host = builder.Build();
await host.RunAsync();
await gateway.DisposeAsync();
