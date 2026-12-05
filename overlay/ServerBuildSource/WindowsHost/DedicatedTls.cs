using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal sealed class DedicatedTls : IDisposable
{
    private readonly X509Certificate2 certificate;
    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(certificate.RawData));

    internal DedicatedTls(string path, string? passwordFile)
    {
        string? password = passwordFile == null ? null : File.ReadAllText(passwordFile).TrimEnd('\r', '\n');
        certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.EphemeralKeySet);
        if (!certificate.HasPrivateKey || DateTime.Now < certificate.NotBefore || DateTime.Now >= certificate.NotAfter)
        {
            certificate.Dispose();
            throw new InvalidDataException("外服 TLS 证书必须有效且包含私钥。");
        }
    }

    internal async Task<Stream> Accept(Stream stream, CancellationToken stop)
    {
        var secured = new SslStream(stream, leaveInnerStreamOpen: true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await secured.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, timeout.Token);
            return secured;
        }
        catch
        {
            secured.Dispose();
            throw;
        }
    }

    public void Dispose() => certificate.Dispose();
}
