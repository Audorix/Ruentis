using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Audorix.Ruentis.Infrastructure.Notifications;
using Audorix.Ruentis.IntegrationTests.Support;
using Audorix.Ruentis.PhonePush;
using Microsoft.Extensions.DependencyInjection;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>
/// Push to the mobile app (Phase 74): phones register their Firebase Cloud Messaging (Android) or
/// APNs (iOS) token; new messages are sent through the service the platform uses, with the same
/// rules as Web Push (only while the person is not connected, previews, quiet hours, sign-in
/// still active), and tokens the services report gone are dropped.
/// </summary>
public sealed class NativePushTests
{
    public static TheoryData<string> Providers => ["Sqlite", "PostgreSql"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string FcmToken = "fcm-registration-token-for-bens-phone:APA91b";
    private static readonly string ApnsToken = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task New_messages_are_pushed_to_registered_phones_through_FCM_and_APNs(string provider)
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Settings(google, apple), s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);

        var config = await JsonAsync(await ben.GetAsync("/api/v1/notifications/devices"));
        Assert.Equal(["android", "ios"], config.GetProperty("platforms").EnumerateArray().Select(p => p.GetString()));

        // Phase 128: the phone's secret for this server. Its hash tells an app with several servers whose notification it is.
        var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var source = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(key)))[..16];
        Assert.Equal(JsonValueKind.Null, config.GetProperty("gatewayServer").ValueKind);

        // Ben's phones register; bad platforms and tokens are refused, naming the field.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken, key }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "iOS", token = $"<{ApnsToken.ToUpperInvariant()}>", key }));
        Assert.Contains("push_platform_invalid", await (await ben.PostAsync("/api/v1/notifications/devices", new { platform = "windows", token = FcmToken })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains("push_token_invalid", await (await ben.PostAsync("/api/v1/notifications/devices", new { platform = "ios", token = "not-hex" })).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "n1", body = "Are you there?" }));

        // Android: an access token from Google (a service-account JWT signed with its key), then FCM.
        var fcm = await services.WaitAsync(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal));
        var tokenRequest = services.Requests.Single(r => r.Url == "https://oauth.test/token");
        var assertion = tokenRequest.Body.Split('&').Single(p => p.StartsWith("assertion=", StringComparison.Ordinal))["assertion=".Length..];
        var parts = assertion.Split('.');
        Assert.True(google.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), WebPushCrypto.FromBase64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        using (var claims = JsonDocument.Parse(WebPushCrypto.FromBase64Url(parts[1])))
        {
            Assert.Equal("push@knocktwice-test.iam.gserviceaccount.com", claims.RootElement.GetProperty("iss").GetString());
            Assert.Equal("https://www.googleapis.com/auth/firebase.messaging", claims.RootElement.GetProperty("scope").GetString());
        }

        Assert.Equal("https://fcm.test/v1/projects/knocktwice-test/messages:send", fcm.Url);
        Assert.Equal("Bearer access-1", fcm.Authorization);
        using (var message = JsonDocument.Parse(fcm.Body))
        {
            var m = message.RootElement.GetProperty("message");
            Assert.Equal(FcmToken, m.GetProperty("token").GetString());
            Assert.Equal(("Ana", "Are you there?"), (m.GetProperty("data").GetProperty("title").GetString(), m.GetProperty("data").GetProperty("message").GetString()));
            Assert.Equal($"/conversations?id={direct}", m.GetProperty("data").GetProperty("url").GetString());
            Assert.Equal(("messages", source), (m.GetProperty("data").GetProperty("channelId").GetString(), m.GetProperty("data").GetProperty("source").GetString()));

            // Phase 138: the app draws the notification, with buttons to answer and mark as read.
            // Two are unread, as in the chat list: the line saying that Ana started the chat counts too.
            Assert.False(m.TryGetProperty("notification", out _));
            Assert.Equal(("message", direct.ToString(), "2"), (m.GetProperty("data").GetProperty("categoryId").GetString(),
                m.GetProperty("data").GetProperty("conversationId").GetString(), m.GetProperty("data").GetProperty("badge").GetString()));
            Assert.True(long.Parse(m.GetProperty("data").GetProperty("sequence").GetString()!, System.Globalization.CultureInfo.InvariantCulture) > 0);
        }

        // iOS: APNs with a provider token signed with the team's key.
        var apns = await services.WaitAsync(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal));
        Assert.Equal($"https://apns.test/3/device/{ApnsToken}", apns.Url);
        Assert.Equal("com.ruentis.app", apns.Headers["apns-topic"]);
        Assert.Equal("alert", apns.Headers["apns-push-type"]);
        var jwt = apns.Authorization["bearer ".Length..].Split('.');
        Assert.True(apple.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), WebPushCrypto.FromBase64Url(jwt[2]), HashAlgorithmName.SHA256));
        using (var header = JsonDocument.Parse(WebPushCrypto.FromBase64Url(jwt[0])))
        {
            Assert.Equal("KEY123ABCD", header.RootElement.GetProperty("kid").GetString());
        }

        using (var body = JsonDocument.Parse(apns.Body))
        {
            var alert = body.RootElement.GetProperty("aps").GetProperty("alert");
            Assert.Equal(("Ana", "Are you there?"), (alert.GetProperty("title").GetString(), alert.GetProperty("body").GetString()));
            Assert.Equal(direct.ToString(), body.RootElement.GetProperty("aps").GetProperty("thread-id").GetString());
            Assert.Equal(("message", 2), (body.RootElement.GetProperty("aps").GetProperty("category").GetString(), body.RootElement.GetProperty("aps").GetProperty("badge").GetInt32()));

            // Inside "body": the app's library hands over nothing else on iPhones.
            var data = body.RootElement.GetProperty("body");
            Assert.Equal(($"/conversations?id={direct}", direct.ToString()), (data.GetProperty("url").GetString(), data.GetProperty("conversationId").GetString()));
            Assert.True(data.GetProperty("sequence").GetInt64() > 0);
            Assert.Equal(source, data.GetProperty("source").GetString());
        }

        // Without previews only the sender is named. The access token is reused.
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { notificationPreviews = false }));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "n2", body = "Secret plans" }));
        var second = await services.WaitAsync(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal), 2);
        Assert.DoesNotContain("Secret", second.Body, StringComparison.Ordinal);
        Assert.Contains("New message from Ana", second.Body, StringComparison.Ordinal);
        var secondApple = await services.WaitAsync(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal), 2);
        Assert.Contains("\"badge\":3", secondApple.Body, StringComparison.Ordinal);
        Assert.Single(services.Requests, r => r.Url == "https://oauth.test/token");

        // The services report both tokens gone (app uninstalled): they are dropped.
        services.FcmStatus = HttpStatusCode.NotFound;
        services.ApnsStatus = HttpStatusCode.Gone;
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "n3", body = "Hello?" }));
        await services.WaitAsync(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal), 3);
        await services.WaitAsync(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal), 3);
        services.FcmStatus = HttpStatusCode.OK;
        services.ApnsStatus = HttpStatusCode.OK;
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "n4", body = "Anyone?" }));
        await Task.Delay(1500, Ct);
        Assert.Equal(3, services.Requests.Count(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal)));
        Assert.Equal(3, services.Requests.Count(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal)));

        // Switched off on the phone (only one's own phone, idempotent), or signed out: nothing more.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));
        AssertStatus(HttpStatusCode.NoContent, await ana.PostAsync("/api/v1/notifications/devices/remove", new { platform = "android", token = FcmToken }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices/remove", new { platform = "android", token = FcmToken }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices/remove", new { platform = "android", token = FcmToken }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "ios", token = ApnsToken }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/auth/logout"));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "n5", body = "Still there?" }));
        await Task.Delay(1500, Ct);
        Assert.Equal(3, services.Requests.Count(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal)));
        Assert.Equal(3, services.Requests.Count(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Servers_without_push_credentials_send_nothing_to_phones(string provider)
    {
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Fast, s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);

        // No credentials: no platforms, but phones may register for when they are set.
        Assert.Empty((await JsonAsync(await ben.GetAsync("/api/v1/notifications/devices"))).GetProperty("platforms").EnumerateArray());
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "q0", body = "Hi" }));
        await Task.Delay(1500, Ct);
        Assert.Empty(services.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Quiet_hours_hold_phone_notifications(string provider)
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Settings(google, apple), s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));

        var now = DateTimeOffset.UtcNow;
        var quiet = new
        {
            enabled = true,
            start = now.AddHours(-1).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            end = now.AddHours(1).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            timeZone = "UTC",
        };
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { quietHours = quiet }));
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "q1", body = "Late night?" }));
        await Task.Delay(1500, Ct);
        // On a busy machine, the push about Ana's contact request can still arrive from before the quiet hours.
        Assert.Empty(services.Requests
            .Where(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal) && !r.Body.Contains("wants to add you as a contact", StringComparison.Ordinal))
            .Select(r => r.Body));

        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { quietHours = quiet with { enabled = false } }));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "q2", body = "Morning!" }));
        await services.WaitAsync(r => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal) && r.Body.Contains("Morning!", StringComparison.Ordinal));
    }

    /// <summary>Phase 138: the number on the icon leaves out muted chats, and an answer to a thread reply goes to its thread.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Pushed_messages_say_which_thread_they_are_in_and_count_what_is_unread(string provider)
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Settings(google, apple), s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "ios", token = ApnsToken }));
        var direct = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
        var group = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/groups", new { title = "Team", userIds = new[] { benId } }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, $"/api/v1/conversations/{group}/settings", new { muted = true }));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{group}/messages", new { clientMessageId = "t1", body = "Not counted" }));
        var root = (await JsonAsync(await ben.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "t2", body = "Lunch?" }))).GetProperty("id").GetGuid();

        async Task<JsonElement> PushedAsync(string text)
        {
            var request = await services.WaitAsync(r => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal) && r.Body.Contains(text, StringComparison.Ordinal));
            return JsonDocument.Parse(request.Body).RootElement.Clone();
        }

        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "t3", body = "In the chat" }));
        var inChat = await PushedAsync("In the chat");
        Assert.Equal(1, inChat.GetProperty("aps").GetProperty("badge").GetInt32());
        Assert.False(inChat.GetProperty("body").TryGetProperty("threadRootId", out _));

        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/conversations/{direct}/messages", new { clientMessageId = "t4", body = "In the thread", threadRootId = root }));
        var inThread = await PushedAsync("In the thread");
        Assert.Equal(root.ToString(), inThread.GetProperty("body").GetProperty("threadRootId").GetString());
        Assert.DoesNotContain(services.Requests, r => r.Body.Contains("Not counted", StringComparison.Ordinal));
    }

    /// <summary>Phase 130: a contact request reaches the phone of somebody who is away, once a day per person asking.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Contact_requests_are_pushed_but_not_repeatedly_or_in_quiet_hours(string provider)
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Settings(google, apple), s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, _) = await SignedInAsync(api, "carl@example.org", "Carl");
        var (dana, _) = await SignedInAsync(api, "dana@example.org", "Dana");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        using var _4 = dana;
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));
        static bool IsFcm(ServiceRequest r) => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal);

        var sent = await JsonAsync(await ana.PostAsync("/api/v1/contacts/requests", new { userId = benId }));
        var requestId = sent.GetProperty("request").GetProperty("id").GetGuid();
        using (var message = JsonDocument.Parse((await services.WaitAsync(IsFcm)).Body))
        {
            var m = message.RootElement.GetProperty("message");
            Assert.Equal(("Contact request", "Ana wants to add you as a contact"), (m.GetProperty("data").GetProperty("title").GetString(), m.GetProperty("data").GetProperty("message").GetString()));
            Assert.Equal("/contacts?tab=requests", m.GetProperty("data").GetProperty("url").GetString());
        }

        // Taking the request back and asking again does not notify again; somebody else's request does.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/contacts/requests/{requestId}"));
        AssertStatus(HttpStatusCode.OK, await ana.PostAsync("/api/v1/contacts/requests", new { userId = benId }));
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { uiLanguage = "es" }));
        AssertStatus(HttpStatusCode.OK, await carl.PostAsync("/api/v1/contacts/requests", new { userId = benId }));
        Assert.Contains("Carl", (await services.WaitAsync(IsFcm, 2)).Body, StringComparison.Ordinal);
        using (var message = JsonDocument.Parse(services.Requests.Where(IsFcm).Last().Body))
        {
            Assert.Equal("Carl quiere añadirle como contacto", message.RootElement.GetProperty("message").GetProperty("data").GetProperty("message").GetString());
        }

        // Quiet hours hold it; the request itself waits in the list.
        var now = DateTimeOffset.UtcNow;
        var quiet = new
        {
            enabled = true,
            start = now.AddHours(-1).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            end = now.AddHours(1).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            timeZone = "UTC",
        };
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { quietHours = quiet }));
        AssertStatus(HttpStatusCode.OK, await dana.PostAsync("/api/v1/contacts/requests", new { userId = benId }));
        await Task.Delay(1500, Ct);
        Assert.Equal(2, services.Requests.Count(IsFcm));
        Assert.Equal(3, (await JsonAsync(await ben.GetAsync("/api/v1/contacts/requests"))).GetArrayLength());
    }

    /// <summary>Phase 144: an invitation to a private chat reaches a phone whose app is closed, without a name and only while it lasts.</summary>
    [Fact]
    public async Task Private_chat_invitations_are_pushed_without_a_name_and_not_repeatedly()
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        var settings = Settings(google, apple);
        settings["PrivateChats:SweepInterval"] = "00:00:00.200";
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        await using var api = await StartAsync(db, settings, s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
        using var _1 = ana;
        using var _2 = ben;
        await BecomeContactsAsync(ana, anaId, ben, benId);
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "ios", token = ApnsToken }));
        static bool IsFcm(ServiceRequest r) => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal) && r.Body.Contains("/private", StringComparison.Ordinal);
        static bool IsApns(ServiceRequest r) => r.Url.StartsWith("https://apns.test/", StringComparison.Ordinal) && r.Body.Contains("/private", StringComparison.Ordinal);

        var chatId = (await JsonAsync(await ana.PostAsync("/api/v1/private-chats", new { userId = benId }))).GetProperty("id").GetGuid();
        var android = (await services.WaitAsync(IsFcm)).Body;
        using (var body = JsonDocument.Parse(android))
        {
            var m = body.RootElement.GetProperty("message");
            Assert.Equal("You are invited to a private chat", m.GetProperty("data").GetProperty("message").GetString());
            Assert.Equal($"/private?id={chatId}", m.GetProperty("data").GetProperty("url").GetString());
            Assert.InRange(int.Parse(m.GetProperty("android").GetProperty("ttl").GetString()!.TrimEnd('s'), System.Globalization.CultureInfo.InvariantCulture), 500, 600);
        }

        var iphone = await services.WaitAsync(IsApns);
        Assert.DoesNotContain("Ana", android + iphone.Body, StringComparison.Ordinal);
        Assert.InRange(long.Parse(iphone.Headers["apns-expiration"], System.Globalization.CultureInfo.InvariantCulture), DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 480, DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 601);

        // Taking it back and inviting again does not notify again, and messages never do.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"/api/v1/private-chats/{chatId}"));
        var second = (await JsonAsync(await ana.PostAsync("/api/v1/private-chats", new { userId = benId }))).GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.OK, await ben.PostAsync($"/api/v1/private-chats/{second}/accept"));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/private-chats/{second}/messages", new { clientMessageId = "a1", body = "Between us" }));
        await Task.Delay(1500, Ct);
        Assert.Equal(1, services.Requests.Count(IsFcm));
        Assert.DoesNotContain(services.Requests, r => r.Body.Contains("Between us", StringComparison.Ordinal));
    }

    /// <summary>Phase 136: an invitation reaches the phone of the invited person, with the limits of contact requests.</summary>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task Invitations_are_pushed_to_the_confirmed_address_only(string provider)
    {
        using var google = RSA.Create(2048);
        using var apple = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var services = new FakePushServices();
        await using var db = await TestDatabase.CreateAsync(provider);
        await using var api = await StartAsync(db, Settings(google, apple), s =>
        {
            s.AddHttpClient(FcmClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
            s.AddHttpClient(ApnsClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => services);
        });
        var (ana, _) = await SignedInAsync(api, "ana@example.org", "Ana");
        var (ben, _) = await SignedInAsync(api, "ben@example.org", "Ben");
        var (carl, carlId) = await SignedInAsync(api, "carl@example.org", "Carl");
        using var _1 = ana;
        using var _2 = ben;
        using var _3 = carl;
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync("/api/v1/notifications/devices", new { platform = "android", token = FcmToken }));
        static bool IsFcm(ServiceRequest r) => r.Url.StartsWith("https://fcm.test/", StringComparison.Ordinal);
        static (string?, string?, string?) Read(ServiceRequest r)
        {
            using var message = JsonDocument.Parse(r.Body);
            var m = message.RootElement.GetProperty("message");
            return (m.GetProperty("data").GetProperty("title").GetString(), m.GetProperty("data").GetProperty("message").GetString(), m.GetProperty("data").GetProperty("url").GetString());
        }

        async Task<Guid> OrganizationAsync(ApiSession owner, string name) => (await JsonAsync(await owner.PostAsync("/api/v1/organizations", new { name }))).GetProperty("id").GetGuid();
        var acme = await OrganizationAsync(ana, "Acme");
        var invitations = $"/api/v1/organizations/{acme}/invitations";
        var first = (await JsonAsync(await ana.PostAsync(invitations, new { email = "ben@example.org", role = "member" }))).GetProperty("id").GetGuid();
        Assert.Equal(("Invitation", "Ana invites you to join Acme", "/organizations?show=invitations"), Read(await services.WaitAsync(IsFcm)));

        // Inviting again shortly after does not notify again; a room, in Ben's language, does.
        AssertStatus(HttpStatusCode.NoContent, await ana.SendAsync(HttpMethod.Delete, $"{invitations}/{first}"));
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync(invitations, new { email = "ben@example.org", role = "member" }));
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { uiLanguage = "es" }));
        var workspace = (await JsonAsync(await ana.GetAsync($"/api/v1/organizations/{acme}/workspaces")))[0].GetProperty("id").GetGuid();
        var room = (await JsonAsync(await ana.PostAsync($"/api/v1/organizations/{acme}/workspaces/{workspace}/channels", new { name = "partners", visibility = "private", partnerRoom = true })))
            .GetProperty("channel").GetProperty("id").GetGuid();
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/organizations/{acme}/guests/invitations", new { channelId = room, email = "ben@example.org" }));
        Assert.Equal(("Invitación", "Ana le invita a #partners en Acme", "/channels?show=invitations"), Read(await services.WaitAsync(IsFcm, 2)));

        // Nothing on behalf of somebody Ben blocked, although the invitation waits in the list.
        AssertStatus(HttpStatusCode.NoContent, await ben.PostAsync($"/api/v1/contacts/{carlId}/block"));
        var carls = await OrganizationAsync(carl, "Carl's");
        AssertStatus(HttpStatusCode.Created, await carl.PostAsync($"/api/v1/organizations/{carls}/invitations", new { email = "ben@example.org", role = "member" }));

        // Quiet hours hold it too.
        var now = DateTimeOffset.UtcNow;
        string At(int hours) => now.AddHours(hours).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        await Task.Delay(1000, Ct);
        AssertStatus(HttpStatusCode.OK, await ben.SendAsync(HttpMethod.Put, "/api/v1/users/me/preferences", new { quietHours = new { enabled = true, start = At(-1), end = At(1), timeZone = "UTC" } }));
        var other = await OrganizationAsync(ana, "Other");
        AssertStatus(HttpStatusCode.Created, await ana.PostAsync($"/api/v1/organizations/{other}/invitations", new { email = "ben@example.org", role = "member" }));
        await Task.Delay(1500, Ct);
        Assert.Equal(2, services.Requests.Count(IsFcm));
        Assert.Equal(3, (await JsonAsync(await ben.GetAsync("/api/v1/organizations/invitations"))).GetArrayLength());
    }

    private static Dictionary<string, string?> Fast => new()
    {
        ["Notifications:DispatchInterval"] = "00:00:00.200",
        ["Notifications:EmailDelay"] = "00:00:00",
        ["Notifications:EmailInterval"] = "01:00:00",
    };

    private static Dictionary<string, string?> Settings(RSA google, ECDsa apple)
    {
        var settings = Fast;
        settings["Notifications:Fcm:Endpoint"] = "https://fcm.test";
        settings["Notifications:Fcm:ServiceAccountJson"] = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = "service_account",
            ["project_id"] = "knocktwice-test",
            ["client_email"] = "push@knocktwice-test.iam.gserviceaccount.com",
            ["private_key"] = google.ExportPkcs8PrivateKeyPem(),
            ["token_uri"] = "https://oauth.test/token",
        });
        settings["Notifications:Apns:Endpoint"] = "https://apns.test";
        settings["Notifications:Apns:Key"] = apple.ExportPkcs8PrivateKeyPem();
        settings["Notifications:Apns:KeyId"] = "KEY123ABCD";
        settings["Notifications:Apns:TeamId"] = "TEAM123ABC";
        return settings;
    }

    private sealed record ServiceRequest(string Url, string Authorization, IReadOnlyDictionary<string, string> Headers, string Body);

    /// <summary>Google's token endpoint, FCM and APNs in one: records requests and answers with the set status.</summary>
    private sealed class FakePushServices : HttpMessageHandler
    {
        private int tokens;

        public ConcurrentQueue<ServiceRequest> Requests { get; } = new();

        public HttpStatusCode FcmStatus { get; set; } = HttpStatusCode.OK;

        public HttpStatusCode ApnsStatus { get; set; } = HttpStatusCode.OK;

        public async Task<ServiceRequest> WaitAsync(Func<ServiceRequest, bool> match, int count = 1)
        {
            for (var i = 0; i < 100 && Requests.Count(match) < count; i++)
            {
                await Task.Delay(100, Ct);
            }

            var found = Requests.Where(match).ToList();
            Assert.True(found.Count >= count, $"Expected {count} matching request(s), got {found.Count}.");
            return found[count - 1];
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Enqueue(new ServiceRequest(
                url,
                request.Headers.Authorization?.ToString() ?? string.Empty,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (url == "https://oauth.test/token")
            {
                return Json(HttpStatusCode.OK, new { access_token = $"access-{Interlocked.Increment(ref tokens)}", expires_in = 3599, token_type = "Bearer" });
            }

            if (url.StartsWith("https://fcm.test/", StringComparison.Ordinal))
            {
                return FcmStatus == HttpStatusCode.OK
                    ? Json(HttpStatusCode.OK, new { name = "projects/knocktwice-test/messages/1" })
                    : Json(FcmStatus, new { error = new { code = (int)FcmStatus, status = "NOT_FOUND", details = new[] { new Dictionary<string, string> { ["errorCode"] = "UNREGISTERED" } } } });
            }

            return ApnsStatus == HttpStatusCode.OK ? new HttpResponseMessage(HttpStatusCode.OK) : Json(ApnsStatus, new { reason = "Unregistered" });
        }

        private static HttpResponseMessage Json(HttpStatusCode status, object body) =>
            new(status) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}
