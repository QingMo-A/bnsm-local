using System;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;

internal static class LocalSecureTransport
{
    internal static SslStream Open(Socket socket, string fingerprint)
    {
        return new SslStream(new NetworkStream(socket, ownsSocket: false), false, (sender, remote, chain, errors) =>
        {
            if (remote == null) return false;
            using (var certificate = new X509Certificate2(remote))
            using (var sha = SHA256.Create())
            {
                if (DateTime.Now < certificate.NotBefore || DateTime.Now >= certificate.NotAfter) return false;
                string actual = BitConverter.ToString(sha.ComputeHash(certificate.RawData)).Replace("-", "");
                return string.Equals(actual, fingerprint, StringComparison.OrdinalIgnoreCase);
            }
        });
    }

    internal static Task Authenticate(SslStream stream, string host)
    {
        // Unity's API profile requires TLS 1.2 for both Windows and Android.
        return stream.AuthenticateAsClientAsync(host, null, SslProtocols.Tls12, false);
    }
}
