using System.Text.Json;
using Daybook;
using Xunit;

public sealed class TeamsCaptureTests
{
    [Theory]
    [InlineData("me", null, true, true)]
    [InlineData("me", "coworker", false, false)]
    [InlineData("coworker", "me", true, false)]
    [InlineData("coworker", "someone-else", false, false)]
    [InlineData("coworker", null, false, false)]
    public void Task_messages_are_routed_by_their_real_mention(string sender, string? recipient, bool captured, bool own)
    {
        var mentions = recipient is null ? Array.Empty<object>() :
            [new { mentioned = new { user = new { id = recipient } } }];
        var message = JsonSerializer.SerializeToNode(new
        {
            id = "message",
            from = new { user = new { id = sender, displayName = sender } },
            body = new
            {
                contentType = "html",
                content = recipient is null ? "#task Review the proposal" :
                    "<at id=\"0\">A Person</at> #task Review the proposal",
            },
            mentions,
        })!.AsObject();
        var assignments = new List<TeamsAssignment>();

        TeamsCapture.ReadMessage("me", "chat", message, assignments, []);

        if (!captured) { Assert.Empty(assignments); return; }
        var assignment = Assert.Single(assignments);
        Assert.Equal(own, assignment.IsOwn);
        Assert.Equal("Review the proposal", assignment.Text);
    }
}
