using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text;
using Audorix.Ruentis.Application.Common;
using Audorix.Ruentis.Application.Importing;
using Audorix.Ruentis.Infrastructure.Email;
using Audorix.Ruentis.Infrastructure.Integrations;

namespace Audorix.Ruentis.UnitTests;

/// <summary>Phase 163: files, emails and addresses from outside that try to take more than their share.</summary>
public sealed class UntrustedInputTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Zip_entries_are_counted_before_the_archive_is_opened()
    {
        using var file = Zip(120);
        Assert.True(ZipLimits.HasAtMost(file, 120));
        Assert.False(ZipLimits.HasAtMost(file, 119));

        // The number the file states about itself does not count.
        var bytes = file.ToArray();
        var end = bytes.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        bytes.AsSpan(end + 8, 4).Clear();
        using var lying = new MemoryStream(bytes);
        Assert.False(ZipLimits.HasAtMost(lying, 119));

        using var damaged = new MemoryStream("not a zip at all, but long enough to look at"u8.ToArray());
        Assert.True(ZipLimits.HasAtMost(damaged, 1));
        using var empty = new MemoryStream();
        Assert.True(ZipLimits.HasAtMost(empty, 1));
    }

    [Fact]
    public async Task An_import_with_millions_of_tiny_records_is_refused_before_they_are_read()
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            await using (var channels = new StreamWriter(await zip.CreateEntry("channels.json").OpenAsync(Ct)))
            {
                await channels.WriteAsync("[]");
            }

            await using var users = new StreamWriter(await zip.CreateEntry("users.json").OpenAsync(Ct));
            await users.WriteAsync("[" + string.Concat(Enumerable.Repeat("{},", 600_000)) + "{}]");
        }

        file.Position = 0;
        Assert.Equal("import_file_unreadable", (await Assert.ThrowsAsync<ImportFileException>(() => ImportSource.OpenAsync(file, Ct))).Code);
    }

    [Fact]
    public void An_email_of_opening_brackets_is_read_quickly()
    {
        var html = "<p>Hello<br>there</p>" + new string('<', 1_000_000);
        using var mail = new MemoryStream(Encoding.ASCII.GetBytes(
            "From: Dora <dora@example.org>\r\nTo: support@shop.example\r\nSubject: Hi\r\nContent-Type: text/html\r\n\r\n" + html));
        var watch = Stopwatch.StartNew();
        var parsed = new MimeInboundEmailParser().Parse(mail);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Took {watch.Elapsed}.");
        Assert.StartsWith("Hello\nthere", parsed!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Addresses_named_from_outside_are_public_and_encrypted()
    {
        using var client = new HttpClient(PublicHttp.CreateHandler(allowPrivateNetworks: false));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://example.org/"), Ct));
        foreach (var address in new[] { "https://127.0.0.1/", "https://10.0.0.1/", "https://169.254.169.254/", "https://[::1]/" })
        {
            var refused = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri(address), Ct));
            Assert.Contains("not public", refused.InnerException!.Message, StringComparison.Ordinal);
        }

        // An installation that allows its own network gets as far as the connection.
        using var inside = new HttpClient(PublicHttp.CreateHandler(allowPrivateNetworks: true));
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var failed = await Assert.ThrowsAsync<HttpRequestException>(() => inside.GetAsync(new Uri($"http://127.0.0.1:{port}/"), Ct));
        Assert.IsType<System.Net.Sockets.SocketException>(failed.InnerException);
    }

    private static MemoryStream Zip(int entries)
    {
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var i = 0; i < entries; i++)
            {
                zip.CreateEntry($"{i}.txt");
            }
        }

        return file;
    }
}
