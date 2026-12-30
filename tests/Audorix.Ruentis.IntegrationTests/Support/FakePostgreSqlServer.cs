using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Audorix.Ruentis.IntegrationTests.Support;

/// <summary>
/// The first moments of a PostgreSQL connection: whether the server offers encryption, and with which certificate.
/// After that it hangs up.
/// </summary>
internal sealed class FakePostgreSqlServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2? _certificate;
    private readonly Task _accepting;

    public FakePostgreSqlServer(bool offersEncryption)
    {
        if (offersEncryption)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback); // Not "localhost": the driver tries IPv6 first there, which takes seconds on Windows.
            request.CertificateExtensions.Add(names.Build());
            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            _certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
        }

        _listener.Start();
        _accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The certificate as an operator would save it.</summary>
    public string CertificatePem => _certificate!.ExportCertificatePem();

    /// <summary>Encrypted connections that the client accepted.</summary>
    public int Accepted { get; private set; }

    private async Task AcceptAsync()
    {
        while (true)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                var stream = client.GetStream();
                var request = new byte[8]; // Length and the number that asks for encryption.
                await stream.ReadExactlyAsync(request);
                await stream.WriteAsync(new[] { _certificate is null ? (byte)'N' : (byte)'S' });
                if (_certificate is not null)
                {
                    await using var encrypted = new SslStream(stream);
                    await encrypted.AuthenticateAsServerAsync(_certificate);
                    if (await encrypted.ReadAsync(new byte[1]) > 0)
                    {
                        Accepted++;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or System.Security.Authentication.AuthenticationException)
            {
                // The client did not like the certificate.
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or OperationCanceledException)
            {
                return;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _listener.Stop();
        await _accepting;
        _certificate?.Dispose();
    }
}
