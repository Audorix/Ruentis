using System.Net;
using System.Net.Http.Headers;
using Audorix.Ruentis.Application.Attachments;
using Audorix.Ruentis.Application.Recovery;
using Audorix.Ruentis.Infrastructure.KeyProtection;
using Audorix.Ruentis.Infrastructure.Storage;
using Audorix.Ruentis.IntegrationTests.Support;
using Microsoft.Extensions.Options;
using static Audorix.Ruentis.IntegrationTests.Support.ApiSession;
using static Audorix.Ruentis.IntegrationTests.Support.TestUsers;

namespace Audorix.Ruentis.IntegrationTests;

/// <summary>Phase 161: stored files are encrypted on the server's own disk, and storage services are asked for it.</summary>
public sealed class FileProtectionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ruentis-tests-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Files => Path.Combine(_folder, "files");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Files_are_encrypted_in_the_background_and_people_notice_nothing()
    {
        await using var db = await TestDatabase.CreateAsync("Sqlite");
        var (first, second) = (KeyFile(), KeyFile());
        var video = TestFiles.Mp4(200_000);
        var picture = TestFiles.Png(3000);
        Guid conversation, old, added;
        await using (var api = await StartAsync(db, Settings(null, null)))
        {
            var (ana, anaId) = await SignedInAsync(api, "ana@example.org", "Ana");
            var (ben, benId) = await SignedInAsync(api, "ben@example.org", "Ben");
            using var _1 = ana;
            using var _2 = ben;
            await BecomeContactsAsync(ana, anaId, ben, benId);
            conversation = (await JsonAsync(await ana.PostAsync("/api/v1/conversations/direct", new { userId = benId }))).GetProperty("id").GetGuid();
            old = await UploadAsync(ana, conversation, "clip.mp4", video);
            Assert.Equal(video, await File.ReadAllBytesAsync(Assert.Single(Stored()), Ct));
        }

        // With a server key: the old file is converted while the server runs, new ones are encrypted at once.
        await using (var api = await StartAsync(db, Settings(first, null)))
        {
            using var ana = new ApiSession(api.CreateHttpsClient()); // Starts the server.
            await EventuallyAllAsync(first);
            AssertStatus(HttpStatusCode.OK, await ana.LoginAsync("ana@example.org", Password));
            added = await UploadAsync(ana, conversation, "photo.png", picture);
            Assert.Equal(2, Stored().Length);
            Assert.All(Stored(), f => Assert.Equal(IdOf(first), KeyOf(f)));
            Assert.Equal(video, await DownloadAsync(ana, old));
            Assert.Equal(picture, await DownloadAsync(ana, added));

            // Seeking in a video, across the parts it is stored in.
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/attachments/{old}/content") { Headers = { Range = new RangeHeaderValue(65_000, 140_000) } };
            using var part = await ana.Client.SendAsync(request, Ct);
            AssertStatus(HttpStatusCode.PartialContent, part);
            Assert.Equal(video[65_000..140_001], await part.Content.ReadAsByteArrayAsync(Ct));
        }

        // Another server key, with the command instead of waiting for the server.
        var changed = await CommandLineTests.RunApiAsync(["protect-files"], Command(db, second, first));
        Assert.True(changed.ExitCode == 0 && changed.Output.Contains("All 2 stored file(s) are encrypted", StringComparison.Ordinal), changed.Output);
        Assert.All(Stored(), f => Assert.Equal(IdOf(second), KeyOf(f)));

        // The former key is not needed any more. A file that still needs it is named.
        var good = await CommandLineTests.RunApiAsync(["verify-restore"], Command(db, second, null));
        Assert.DoesNotContain(RestoreProblems.ServerKeyMissing, good.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(RestoreProblems.FilesChanged, good.Output, StringComparison.Ordinal);
        var place = Path.GetRelativePath(Files, Stored().MaxBy(f => new FileInfo(f).Length)!).Replace(Path.DirectorySeparatorChar, '/');
        var formerKeys = new ServerKeys(Options.Create(new KeyProtectionOptions { KeyFile = second, PreviousKeyFile = first }));
        await using (var content = (await new LocalAttachmentStorage(Files, formerKeys).OpenReadAsync(place, Ct))!)
        {
            var former = new ServerKeys(Options.Create(new KeyProtectionOptions { KeyFile = first }));
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, Ct);
            await content.DisposeAsync();
            copy.Position = 0;
            await new LocalAttachmentStorage(Files, former).PutAsync(place, copy, copy.Length, "video/mp4", Ct);
        }

        var runs = await Task.WhenAll(
            CommandLineTests.RunApiAsync(["verify-restore"], Command(db, second, null)),
            CommandLineTests.RunApiAsync(["protect-files"], Command(db, second, null)));
        Assert.All(runs, r => Assert.Equal(3, r.ExitCode));
        Assert.Contains($"{RestoreProblems.ServerKeyMissing}: 1 ({IdOf(first)})", runs[0].Output, StringComparison.Ordinal);
        Assert.Contains($"1 stored file(s) need the server key {IdOf(first)}", runs[1].Output, StringComparison.Ordinal);

        // Meanwhile only that file does not open, with an answer people understand.
        await using (var api = await StartAsync(db, Settings(second, null)))
        {
            using var ana = new ApiSession(api.CreateHttpsClient());
            AssertStatus(HttpStatusCode.OK, await ana.LoginAsync("ana@example.org", Password));
            var refused = await ana.GetAsync($"/api/v1/attachments/{old}/content");
            AssertStatus(HttpStatusCode.ServiceUnavailable, refused);
            Assert.Equal("attachment_storage_unavailable", await ErrorCodeAsync(refused));
            Assert.Equal(picture, await DownloadAsync(ana, added));
        }

        // Taken off, for going back to an earlier version.
        var off = await CommandLineTests.RunApiAsync(["protect-files"], Command(db, first, second));
        Assert.True(off.ExitCode == 0, off.Output);
        off = await CommandLineTests.RunApiAsync(["protect-files"], Command(db, null, first));
        Assert.True(off.ExitCode == 0, off.Output);
        Assert.Contains(Stored(), f => File.ReadAllBytes(f).AsSpan().SequenceEqual(video));
        Assert.Contains(Stored(), f => File.ReadAllBytes(f).AsSpan().SequenceEqual(picture));
        Assert.Equal(2, (await CommandLineTests.RunApiAsync(["protect-files"], Command(db, null, null))).ExitCode);
        Assert.Equal(64, (await CommandLineTests.RunApiAsync(["protect-files", "now"], Command(db, first, null))).ExitCode);
    }

    [Fact]
    public async Task S3_is_asked_to_encrypt_and_uploads_it_does_not_confirm_are_refused()
    {
        await using var s3 = await FakeS3.StartAsync();
        S3AttachmentStorage Storage(string encryption, string kmsKey = "")
        {
            var options = new StorageOptions { Provider = "S3" };
            (options.S3.Endpoint, options.S3.Region, options.S3.Bucket) = ("https://s3.test", FakeS3.Region, FakeS3.Bucket);
            (options.S3.AccessKeyId, options.S3.SecretAccessKey) = (FakeS3.AccessKeyId, FakeS3.SecretAccessKey);
            (options.S3.ServerSideEncryption, options.S3.KmsKeyId) = (encryption, kmsKey);
            return new S3AttachmentStorage(new HttpClient(s3.CreateHandler()), Options.Create(options), TimeProvider.System);
        }

        Task PutAsync(S3AttachmentStorage storage) => storage.PutAsync(AttachmentService.NewStorageKey(DateTimeOffset.UtcNow), new MemoryStream([1, 2]), 2, "image/png", Ct);

        // Left to the bucket: nothing is asked, and this service does not say what it does.
        await PutAsync(Storage("None"));
        Assert.Empty(s3.Encryptions);
        Assert.Equal(StorageEncryption.Unknown, await Storage("None").CheckEncryptionAsync(Ct));

        await PutAsync(Storage("AES256"));
        await PutAsync(Storage("aws:kms", "alias/files"));
        Assert.Equal(["AES256", "aws:kms alias/files"], s3.Encryptions);
        Assert.Equal(StorageEncryption.On, await Storage("AES256").CheckEncryptionAsync(Ct));
        Assert.Equal(3, s3.Objects.Count); // The check leaves nothing behind.

        s3.ConfirmsEncryption = false;
        var error = await Assert.ThrowsAsync<StorageUnavailableException>(() => PutAsync(Storage("AES256")));
        Assert.Contains("did not encrypt", error.Message, StringComparison.Ordinal);
        Assert.Equal(3, s3.Objects.Count);
    }

    // ---- Helpers ---

    private Dictionary<string, string?> Settings(string? key, string? previous) => new()
    {
        ["Storage:Local:Path"] = Files,
        ["KeyProtection:KeyFile"] = key,
        ["KeyProtection:PreviousKeyFile"] = previous,
    };

    private Dictionary<string, string?> Command(TestDatabase db, string? key, string? previous) => new()
    {
        ["Database__Provider"] = "Sqlite",
        ["Database__ConnectionString"] = db.ConnectionString,
        ["Storage__Local__Path"] = Files,
        ["KeyProtection__KeyFile"] = key,
        ["KeyProtection__PreviousKeyFile"] = previous,
    };

    private string KeyFile()
    {
        var path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".key");
        File.WriteAllText(path, ServerKey.CreateText());
        return path;
    }

    private string[] Stored() => Directory.GetFiles(Files, "*", SearchOption.AllDirectories);

    private static string IdOf(string keyFile) => ServerKey.Load(keyFile, out _)!.Id;

    private static string? KeyOf(string file) => EncryptedFile.KeyIdOf(File.ReadAllBytes(file));

    private async Task EventuallyAllAsync(string keyFile)
    {
        for (var i = 0; i < 100; i++)
        {
            try
            {
                if (Stored().All(f => KeyOf(f) == IdOf(keyFile)))
                {
                    return;
                }
            }
            catch (IOException)
            {
                // Being replaced right now.
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail("The files were not converted.");
    }

    private static async Task<byte[]> DownloadAsync(ApiSession session, Guid id)
    {
        var response = await session.GetAsync($"/api/v1/attachments/{id}/content");
        AssertStatus(HttpStatusCode.OK, response);
        return await response.Content.ReadAsByteArrayAsync(Ct);
    }

    private static async Task<Guid> UploadAsync(ApiSession session, Guid conversation, string name, byte[] content)
    {
        var response = await session.UploadAsync($"/api/v1/conversations/{conversation}/attachments", name, content);
        AssertStatus(HttpStatusCode.Created, response, await response.Content.ReadAsStringAsync(Ct));
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }
}
