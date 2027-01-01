using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 95: a draft of meeting notes from a transcript, which a person corrects and shares. The provider is simulated.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Meeting_notes_are_a_draft_until_a_person_shares_them(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (message, file) = await MeetingAsync(team, ai);

        // Off at first, and only owners decide.
        Assert.False((await NotesAsync(team.Ana, file)).GetProperty("canWrite").GetBoolean());
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ana.PostAsync(Notes(file))));
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ana.SendAsync(HttpMethod.Put, Assistants(team) + "/meeting-notes", new { allowed = true })));
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Assistants(team), Own()));
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ana.PostAsync(Notes(file))));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, Assistants(team) + "/meeting-notes", new { allowed = true })).StatusCode);
        await AllowNotesAsync(team, true);

        // Ben reads the channel, but the recording is Ana's.
        Assert.Equal((false, false), Rights(await NotesAsync(team.Ben, file)));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.PostAsync(Notes(file))).StatusCode);
        Assert.Equal((true, true), Rights(await NotesAsync(team.Ana, file)));
        ai.Requests.Clear();
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        var draft = await NotesAsync(team.Ana, file, "done");
        var request = Assert.Single(ai.Requests);
        Assert.Equal("ai.example.org", request.Host);
        Assert.Contains("[1] 0:00:00 Speaker A: Welcome.\\n[2] 0:00:03 Speaker B: I will book the room", request.Body, StringComparison.Ordinal);

        // Lines lead to their moments. What does not exist is left out.
        Assert.Equal(["We open in Lisbon. @0.5,4"], Items(draft, "summary"));
        Assert.Equal(["Lisbon it is. @"], Items(draft, "decisions"));
        Assert.Equal(["Book the room. (B) @3"], Items(draft, "tasks"));
        Assert.Equal((1, JsonValueKind.Null, JsonValueKind.Null), (Revision(draft), draft.GetProperty("edited").ValueKind, draft.GetProperty("shared").ValueKind));

        // Nobody else learns of the draft, and asking again sends nothing.
        Assert.Equal("none", (await NotesAsync(team.Ben, file)).GetProperty("state").GetString());
        Assert.Equal((null, false), await NotesOfMessageAsync(team.Ben, team.Channel, message));
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        Assert.Single(ai.Requests);
        Assert.Equal(HttpStatusCode.Forbidden, (await SaveNotesAsync(team.Ben, file, 1, true, "Mine")).StatusCode);

        // Corrected, then shared: everybody gets it, also apps that were offline.
        var saved = await JsonAsync(await SaveNotesAsync(team.Ana, file, 1, false, " We open\nin Lisbon in May. ", " "));
        Assert.Equal(["We open in Lisbon in May. @4"], Items(saved, "summary"));
        Assert.Equal((2, "Ana", JsonValueKind.Null), (Revision(saved), By(saved, "edited"), saved.GetProperty("shared").ValueKind));
        Assert.Equal("none", (await NotesAsync(team.Ben, file)).GetProperty("state").GetString());
        Assert.Equal("notes_changed", await ErrorCodeAsync(await SaveNotesAsync(team.Ana, file, 1, true, "Old")));
        await AssertFieldAsync("notes_empty", await SaveNotesAsync(team.Ana, file, 2, true, " "));
        await AssertFieldAsync("notes_item_too_long", await SaveNotesAsync(team.Ana, file, 2, true, new string('a', 2001)));
        await AssertFieldAsync("notes_invalid", await team.Ana.SendAsync(HttpMethod.Put, Notes(file), new { revision = 2, summary = new[] { new { text = "x", moments = new[] { -1.0 } } }, share = true }));
        var cursor = (await JsonAsync(await team.Ben.GetAsync("/api/v1/changes/cursor"))).GetProperty("cursor").GetString()!;
        AssertStatus(HttpStatusCode.OK, await SaveNotesAsync(team.Ana, file, 2, true, "We open in Lisbon in May."));
        var shared = await NotesAsync(team.Ben, file, "done");
        Assert.Equal(["We open in Lisbon in May. @4"], Items(shared, "summary"));
        Assert.Equal(("Ana", false, 3), (By(shared, "shared"), shared.GetProperty("canEdit").GetBoolean(), Revision(shared)));
        Assert.Equal((3, true), await NotesOfMessageAsync(team.Ben, team.Channel, message));
        Assert.Contains("\"hasNotes\":true", (await JsonAsync(await team.Ben.GetAsync($"/api/v1/changes?since={Uri.EscapeDataString(cursor)}"))).GetRawText(), StringComparison.Ordinal);

        // Shared notes are not deleted by mistake. Taken back, they are a draft again.
        Assert.Equal("notes_shared", await ErrorCodeAsync(await team.Ana.SendAsync(HttpMethod.Delete, Notes(file) + "?revision=3")));
        AssertStatus(HttpStatusCode.OK, await SaveNotesAsync(team.Ana, file, 3, false, "We open in Lisbon in May."));
        Assert.Equal("none", (await NotesAsync(team.Ben, file)).GetProperty("state").GetString());
        Assert.Equal((4, false), await NotesOfMessageAsync(team.Ben, team.Channel, message));
        Assert.Equal("notes_changed", await ErrorCodeAsync(await team.Ana.SendAsync(HttpMethod.Delete, Notes(file) + "?revision=3")));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, Notes(file) + "?revision=4"));
        Assert.Equal(("none", true), ((await NotesAsync(team.Ana, file)).GetProperty("state").GetString(), (await NotesAsync(team.Ana, file)).GetProperty("canWrite").GetBoolean()));

        // A new draft goes on counting, so no app takes it for an old one.
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        Assert.Equal(6, Revision(await NotesAsync(team.Ana, file, "done")));
        AssertStatus(HttpStatusCode.OK, await SaveNotesAsync(team.Ana, file, 6, true, "We open in Lisbon."));

        // Switching it off keeps what people shared. Deleting the message leaves nothing.
        await AllowNotesAsync(team, false);
        Assert.Equal(["We open in Lisbon. @4"], Items(await NotesAsync(team.Ben, file, "done"), "summary"));
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        Assert.Equal(HttpStatusCode.NotFound, (await team.Ana.GetAsync(Notes(file))).StatusCode);
        await using var scope = api.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<RuentisDbContext>().RecordingNotes.AnyAsync(Ct));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Meeting_notes_stop_when_they_are_switched_off_and_failures_can_be_tried_again(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var ai = new FakeAi();
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (message, file) = await MeetingAsync(team, ai);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Assistants(team), Own()));
        await AllowNotesAsync(team, true);

        // The transcript itself is still there, whatever happens to the notes.
        ai.Failure = HttpStatusCode.Unauthorized;
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        Assert.Equal("ai_key_rejected", (await NotesAsync(team.Ana, file, "failed")).GetProperty("error").GetString());
        Assert.Equal("done", (await TranscriptAsync(team.Ben, file, "done")).GetProperty("state").GetString());
        ai.Failure = null;

        // While the provider takes its time: cancelled by whoever asked, and switched off by an owner.
        ai.Delay = TimeSpan.FromMinutes(1);
        ai.Requests.Clear();
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        await ai.ReceivedAsync("Welcome.");
        Assert.True((await NotesAsync(team.Ana, file)).GetProperty("canCancel").GetBoolean());
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(Transcript(file) + "/cancel")); // Another matter.
        Assert.Equal("running", (await NotesAsync(team.Ana, file)).GetProperty("state").GetString());
        AssertStatus(HttpStatusCode.OK, await team.Ana.PostAsync(Notes(file) + "/cancel"));
        Assert.Equal("cancelled", (await NotesAsync(team.Ana, file)).GetProperty("state").GetString());
        ai.Requests.Clear();
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        await ai.ReceivedAsync("Welcome.");
        await AllowNotesAsync(team, false);
        var stopped = await NotesAsync(team.Ana, file, "cancelled");
        Assert.Equal(("ai_off", false), (stopped.GetProperty("error").GetString(), stopped.GetProperty("canWrite").GetBoolean()));

        // Deleted while the provider writes: nothing is saved.
        await AllowNotesAsync(team, true);
        ai.Requests.Clear();
        ai.Delay = TimeSpan.FromSeconds(1);
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Notes(file)));
        await ai.ReceivedAsync("Welcome.");
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
        await using var scope = api.Services.CreateAsyncScope();
        var data = scope.ServiceProvider.GetRequiredService<RuentisDbContext>();
        Assert.False(await data.RecordingNotes.AnyAsync(Ct) || await data.AiJobs.AnyAsync(j => j.AttachmentId == file, Ct));
    }

    [Fact]
    public async Task Meeting_notes_need_a_transcript_with_times_in_which_somebody_speaks()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var ai = new FakeAi();
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        var (carl, _) = await TestUsers.SignedInAsync(api, "carl@example.org", "Carl");
        using var outsider = carl;
        var (_, file) = await MeetingAsync(team, ai);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Assistants(team), Own()));
        await AllowNotesAsync(team, true);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(Notes(file))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.PostAsync(Notes(file))).StatusCode);

        ai.Requests.Clear();
        var (_, unwritten) = await SpeakAsync(team.Ana, team.Channel, 500);
        Assert.Equal("notes_no_transcript", await ErrorCodeAsync(await team.Ana.PostAsync(Notes(unwritten))));
        ai.Listen = (_, _) => new { text = "", segments = Array.Empty<object>() };
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(unwritten)));
        await TranscriptAsync(team.Ana, unwritten, "done");
        Assert.Equal("notes_nothing_said", await ErrorCodeAsync(await team.Ana.PostAsync(Notes(unwritten))));
        Assert.DoesNotContain(ai.Requests, r => r.Host == "ai.example.org");

        // Ben's own recording: he can, and so can Ana, who manages the channel.
        ai.Listen = Meeting;
        var (_, his) = await SpeakAsync(team.Ben, team.Channel, 500);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(his)));
        await TranscriptAsync(team.Ben, his, "done");
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Notes(his)));
        await NotesAsync(team.Ben, his, "done");
        AssertStatus(HttpStatusCode.OK, await SaveNotesAsync(team.Ana, his, 1, true, "Shared by Ana"));
        Assert.Equal("Ana", By(await NotesAsync(team.Ben, his, "done"), "shared"));
    }

    private static string Notes(Guid file) => $"/api/v1/attachments/{file}/notes";

    private static string Assistants(Team team) => $"/api/v1/organizations/{team.Organization}/ai/assistants";

    private static async Task AllowNotesAsync(Team team, bool allowed) =>
        Assert.Equal(allowed, (await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Assistants(team) + "/meeting-notes", new { allowed }))).GetProperty("meetingNotes").GetBoolean());

    /// <summary>Ana's recording in the channel, with its transcript, and a provider that writes notes about it.</summary>
    private static async Task<(Guid Message, Guid File)> MeetingAsync(Team team, FakeAi ai)
    {
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowRecordingsAsync(team, true);
        ai.Listen = Meeting;
        ai.Script = (_, body) => Chat(body.GetRawText().Contains("Set ready", StringComparison.Ordinal) ? """{"ready":true}"""
            : """
              {"summary":[{"text":"We open in Lisbon.","lines":[3,1,3]},{"text":" ","lines":[1]}],"decisions":[{"text":"Lisbon it is.","lines":[0,4,-1]}],
               "tasks":[{"text":"Book the room.","who":"B","lines":[2]}]}
              """);
        var sent = await SpeakAsync(team.Ana, team.Channel, 500);
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(sent.File)));
        await TranscriptAsync(team.Ana, sent.File, "done");
        return sent;

        static object Chat(string content) => new { choices = new[] { new { finish_reason = "stop", message = new { content } } }, usage = new { prompt_tokens = 50, completion_tokens = 20 } };
    }

    private static object Meeting(string format, double seconds) => new
    {
        text = "x",
        segments = new[]
        {
            new { start = 0.5, end = 1.0, text = "Welcome.", speaker = "A" },
            new { start = 3.0, end = 3.5, text = "I will book the room.", speaker = "B" },
            new { start = 4.0, end = 6.0, text = "We open in Lisbon.", speaker = "A" },
        },
    };

    private static async Task<JsonElement> NotesAsync(ApiSession reader, Guid file, string? state = null)
    {
        var found = await JsonAsync(await reader.GetAsync(Notes(file)));
        while (state is not null && found.GetProperty("state").GetString() != state)
        {
            await Task.Delay(30, Ct);
            found = await JsonAsync(await reader.GetAsync(Notes(file)));
        }

        return found;
    }

    private static Task<HttpResponseMessage> SaveNotesAsync(ApiSession session, Guid file, int revision, bool share, params string[] summary) =>
        session.SendAsync(HttpMethod.Put, Notes(file), new { revision, summary = summary.Select(text => new { text, moments = new[] { 4.0 } }), decisions = Array.Empty<object>(), tasks = Array.Empty<object>(), share });

    private static (bool CanWrite, bool CanEdit) Rights(JsonElement notes) => (notes.GetProperty("canWrite").GetBoolean(), notes.GetProperty("canEdit").GetBoolean());

    private static int Revision(JsonElement notes) => notes.GetProperty("revision").GetInt32();

    private static string[] Items(JsonElement notes, string list) => notes.GetProperty(list).EnumerateArray().Select(i => FormattableString.Invariant(
        $"{i.GetProperty("text").GetString()}{(i.GetProperty("who").GetString() is { } who ? $" ({who})" : "")} @{string.Join(',', i.GetProperty("moments").EnumerateArray().Select(m => m.GetRawText()))}")).ToArray();

    private static async Task<(int? Revision, bool HasNotes)> NotesOfMessageAsync(ApiSession reader, Guid conversation, Guid message)
    {
        var file = (await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == message).GetProperty("attachments")[0];
        return (file.GetProperty("notesRevision") is { ValueKind: JsonValueKind.Number } number ? number.GetInt32() : null, file.GetProperty("hasNotes").GetBoolean());
    }
}
