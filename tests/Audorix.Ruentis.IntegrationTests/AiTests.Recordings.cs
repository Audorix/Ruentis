using System.Net;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Persistence;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 93: long recordings and videos as text, in parts. The provider is simulated.</summary>
public sealed partial class AiTests
{
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_long_recording_is_written_down_in_parts_with_times(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi(), new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        var (message, file) = await SpeakAsync(team.Ana, team.Channel, 400);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));

        // A switch of its own, for owners.
        Assert.Equal((false, false, "ai_off"), await ChoiceAsync(team.Ben, team.Channel));
        Assert.Equal(HttpStatusCode.Forbidden, (await team.Ben.SendAsync(HttpMethod.Put, Speech(team) + "/recordings", new { allowed = true })).StatusCode);
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ben.PostAsync(Transcript(file))));
        await AllowVoiceNotesAsync(team, true);
        await AssertFieldAsync("ai_voice_note_too_long", await team.Ben.PostAsync(Transcript(file)));
        await AllowVoiceNotesAsync(team, false);
        await AllowRecordingsAsync(team, true);
        Assert.Equal((false, true, "ai_off"), await ChoiceAsync(team.Ben, team.Channel));
        var (_, brief) = await SpeakAsync(team.Ana, team.Channel, 5);
        Assert.Equal("ai_voice_notes_off", await ErrorCodeAsync(await team.Ben.PostAsync(Transcript(brief))));

        // The provider refuses to tell times: asked once, then the parts are short and have the time of their beginning.
        var heard = new List<(string Format, double Seconds)>();
        ai.Listen = (format, seconds) =>
        {
            heard.Add((format, seconds));
            return format == "verbose_json" ? null : new { text = $" Part {heard.Count(h => h.Format == "json")} " };
        };
        var used = await ListenedAsync(team);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        var done = await TranscriptAsync(team.Ana, file, "done");
        var lines = done.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(1, heard.Count(h => h.Format == "verbose_json"));
        Assert.Equal(heard.Count - 1, lines.Count);
        Assert.InRange(lines.Count, 13, 15);
        Assert.All(heard, h => Assert.InRange(h.Seconds, 1, 38));
        Assert.Equal(("Part 1", 0, "Part 2"), (lines[0].GetProperty("text").GetString(), lines[0].GetProperty("start").GetDouble(), lines[1].GetProperty("text").GetString()));
        Assert.Equal(lines[0].GetProperty("end").GetDouble(), lines[1].GetProperty("start").GetDouble());
        Assert.Equal(400, lines[^1].GetProperty("end").GetDouble());
        Assert.StartsWith("Part 1\nPart 2\n", done.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.InRange(await ListenedAsync(team) - used, 400, 400 + lines.Count); // Every part is rounded up.

        // The message says that there is a text, and is not made heavier by it.
        Assert.Equal((null, true), await HasTextAsync(team.Ana, team.Channel, message));
        var count = heard.Count;
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(file)));
        Assert.Equal(count, heard.Count);

        // It goes with the message.
        AssertStatus(HttpStatusCode.NoContent, await team.Ana.SendAsync(HttpMethod.Delete, team.Message(message)));
        Assert.Equal((0, 0), await WrittenAsync(api));
    }

    [Fact]
    public async Task Times_and_speakers_come_from_providers_that_tell_them()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var ai = new FakeAi();
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowRecordingsAsync(team, true);
        var heard = new List<double>();
        ai.Listen = (format, seconds) =>
        {
            heard.Add(seconds);
            return new
            {
                text = "Good morning everybody. Thanks.",
                segments = new[]
                {
                    new { start = 1.0, end = 3.0, text = " Good morning", speaker = (string?)null },
                    new { start = 3.0, end = 4.5, text = " everybody.", speaker = (string?)null },
                    new { start = 20.0, end = 9000.0, text = " Thanks.", speaker = (string?)null },
                    new { start = 21.0, end = 22.0, text = " ", speaker = (string?)null },
                },
            };
        };
        var (_, file) = await SpeakAsync(team.Ana, team.Channel, 900);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        var lines = (await TranscriptAsync(team.Ben, file, "done")).GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(3, heard.Count); // A short one to see what the provider can do, then long ones.
        Assert.Equal(6, lines.Count);
        Assert.Equal(("Good morning everybody.", 1, 4.5), (lines[0].GetProperty("text").GetString(), lines[0].GetProperty("start").GetDouble(), lines[0].GetProperty("end").GetDouble()));
        Assert.Equal(heard[0] + 1, lines[2].GetProperty("start").GetDouble(), 0.05);
        Assert.Equal(900, lines[^1].GetProperty("end").GetDouble()); // Not behind the end of the recording.

        // Letters of speakers hold within a part, so the short one is given up for a long one.
        heard.Clear();
        ai.Listen = (_, seconds) =>
        {
            heard.Add(seconds);
            return new { text = "Hello. Hi.", segments = new[] { new { start = 0.5, end = 1.0, text = "Hello.", speaker = "A" }, new { start = 1.5, end = 2.0, text = "Hi.", speaker = "B" } } };
        };
        var (_, meeting) = await SpeakAsync(team.Ana, team.Channel, 1000);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(meeting)));
        lines = (await TranscriptAsync(team.Ben, meeting, "done")).GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal(3, heard.Count);
        Assert.Equal(["A1 0.5", "B1 1.5", "A2", "B2"], lines.Select((l, i) => $"{l.GetProperty("speaker").GetString()}{l.GetProperty("section").GetInt32()}{(i < 2 ? FormattableString.Invariant($" {l.GetProperty("start").GetDouble()}") : "")}"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task A_recording_that_fails_goes_on_where_it_stopped_and_lets_voice_notes_pass(string provider)
    {
        await using var db = await TestDatabase.CreateAsync(provider);
        var (ai, clock) = (new FakeAi(), new AdjustableTime());
        await using var api = await StartSpeechAsync(db, ai, clock);
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening(10)));
        await AllowRecordingsAsync(team, true);
        await AllowVoiceNotesAsync(team, true);

        // Not begun when the month has too few minutes left.
        var (_, endless) = await SpeakAsync(team.Ana, team.Channel, 601);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(endless)));
        var sent = ai.Requests.Count;
        Assert.Equal("ai_recording_over_limit", (await TranscriptAsync(team.Ben, endless, "failed")).GetProperty("error").GetString());
        Assert.Equal(sent, ai.Requests.Count);

        // The key stops working after a while.
        var (good, voiceNotes) = (0, 0);
        ai.Listen = (format, seconds) =>
        {
            if (seconds < 5)
            {
                voiceNotes++;
                return new { text = "Quick one" };
            }

            if (format == "verbose_json")
            {
                return null;
            }

            if (++good == 4)
            {
                ai.Failure = HttpStatusCode.Unauthorized;
            }

            return new { text = $"Part {good}" };
        };
        var (_, file) = await SpeakAsync(team.Ana, team.Channel, 320);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(file)));
        var failed = await TranscriptAsync(team.Ben, file, "failed");
        Assert.Equal("ai_key_rejected", failed.GetProperty("error").GetString());
        Assert.InRange(failed.GetProperty("progress").GetInt32(), 25, 45);
        Assert.Equal(JsonValueKind.Null, failed.GetProperty("text").ValueKind);

        // Somebody tries again, and somebody else has a voice note, which does not wait for the whole recording.
        ai.Failure = null;
        ai.Delay = TimeSpan.FromMilliseconds(300);
        AssertStatus(HttpStatusCode.Accepted, await team.Ana.PostAsync(Transcript(file)));
        await WaitAsync(() => Task.FromResult(good >= 5));
        var (_, brief) = await SpeakAsync(team.Ana, team.Channel, 2);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(brief)));
        await TranscriptAsync(team.Ben, brief, "done");
        Assert.NotEqual("done", (await JsonAsync(await team.Ana.GetAsync(Transcript(file)))).GetProperty("state").GetString());
        ai.Delay = TimeSpan.Zero;
        var lines = (await TranscriptAsync(team.Ana, file, "done")).GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("text").GetString()).ToList();
        Assert.Equal(Enumerable.Range(1, lines.Count).Select(i => $"Part {i}"), lines); // Nothing twice, nothing missing.
        Assert.Equal(1, voiceNotes);

        // Owners change their mind while it is worked on.
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening(50_000)));
        ai.Delay = TimeSpan.FromSeconds(60);
        var (_, other) = await SpeakAsync(team.Ana, team.Channel, 320);
        sent = ai.Requests.Count;
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(other)));
        await WaitAsync(() => Task.FromResult(ai.Requests.Count > sent));
        await AllowRecordingsAsync(team, false);
        Assert.Equal("ai_off", (await TranscriptAsync(team.Ben, other, "cancelled")).GetProperty("error").GetString());
        await TranscriptAsync(team.Ben, file, "done"); // What is written down stays.
    }

    [Fact]
    public async Task The_sound_of_a_video_is_sent_and_nothing_else()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var ai = new FakeAi { Spoken = "Welcome" };
        await using var api = await StartSpeechAsync(db, ai, new AdjustableTime());
        using var team = await Team.OpenAsync(api);
        AssertStatus(HttpStatusCode.OK, await team.Ana.SendAsync(HttpMethod.Put, Speech(team), Listening()));
        await AllowVoiceNotesAsync(team, true);
        var (message, video) = await SendFileAsync(team.Ana, team.Channel, "a.mp4", TestFiles.Video("speaking.mp4"), "video/mp4");
        Assert.Equal("ai_off", await ErrorCodeAsync(await team.Ben.PostAsync(Transcript(video))));
        await AllowRecordingsAsync(team, true);
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(video)));
        Assert.Equal("Welcome", (await TranscriptAsync(team.Ben, video, "done")).GetProperty("lines")[0].GetProperty("text").GetString());
        Assert.Contains("audio.m4a audio/mp4", ai.Requests.Last().Body, StringComparison.Ordinal);
        Assert.Equal((null, true), await HasTextAsync(team.Ben, team.Channel, message));

        var sent = ai.Requests.Count;
        var (_, silent) = await SendFileAsync(team.Ana, team.Channel, "b.mp4", TestFiles.Video("mute.mp4"), "video/mp4");
        AssertStatus(HttpStatusCode.Accepted, await team.Ben.PostAsync(Transcript(silent)));
        Assert.Equal("ai_recording_no_sound", (await TranscriptAsync(team.Ben, silent, "failed")).GetProperty("error").GetString());
        Assert.Equal(sent, ai.Requests.Count);
    }

    private static async Task AllowRecordingsAsync(Team team, bool allowed) =>
        Assert.Equal(allowed, (await JsonAsync(await team.Ana.SendAsync(HttpMethod.Put, Speech(team) + "/recordings", new { allowed }))).GetProperty("recordings").GetBoolean());

    private static async Task<(bool VoiceNotes, bool Recordings, string? Reason)> ChoiceAsync(ApiSession reader, Guid conversation)
    {
        var answer = await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/transcription"));
        return (answer.GetProperty("available").GetBoolean(), answer.GetProperty("recordings").GetBoolean(), answer.GetProperty("reason").GetString());
    }

    private static async Task<(string? Text, bool HasText)> HasTextAsync(ApiSession reader, Guid conversation, Guid message)
    {
        var file = (await JsonAsync(await reader.GetAsync($"/api/v1/conversations/{conversation}/history"))).GetProperty("items").EnumerateArray()
            .Single(e => e.GetProperty("id").GetGuid() == message).GetProperty("attachments")[0];
        return (file.GetProperty("transcript").GetString(), file.GetProperty("hasTranscript").GetBoolean());
    }
}
