using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

// A per-run CA keeps the development broker independent of machine trust and production credentials.
internal sealed class DevelopmentBroker : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("brewiot-mqtt-");
    public string ServerDirectory => Path.Combine(root.FullName, "server");
    public string ClientDirectory => Path.Combine(root.FullName, "client");

    public DevelopmentBroker()
    {
        try
        {
            Directory.CreateDirectory(ServerDirectory);
            Directory.CreateDirectory(ClientDirectory);
            using var key = RSA.Create(3072);
            var request = Request("BrewIoT development CA", key, true);
            var now = DateTimeOffset.UtcNow;
            using var ca = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(8));
            Issue(ca, ServerDirectory, "localhost", true, now);
            Issue(ca, ClientDirectory, "brewiot-api", false, now);
            File.WriteAllText(Path.Combine(ServerDirectory, "mosquitto.conf"), """
                listener 8883
                allow_anonymous false
                require_certificate true
                use_identity_as_username true
                tls_version tlsv1.2
                cafile /run/brewiot/ca.pem
                certfile /run/brewiot/cert.pem
                keyfile /run/brewiot/key.pem
                acl_file /run/brewiot/acl
                max_packet_size 65536
                persistence false
                log_dest stdout
                """);
            File.WriteAllText(Path.Combine(ServerDirectory, "acl"), """
                user brewiot-api
                topic read brew/v1/devices/+/availability
                topic read brew/v1/devices/+/capabilities
                topic read brew/v1/devices/+/state
                topic read brew/v1/devices/+/telemetry
                topic read brew/v1/devices/+/heartbeat/device
                topic read brew/v1/devices/+/acknowledgement
                topic read brew/v1/devices/+/event
                topic write brew/v1/devices/+/command
                topic write brew/v1/devices/+/heartbeat/server
                """);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static CertificateRequest Request(string name, RSA key, bool authority)
    {
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(authority, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(authority
            ? X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign
            : X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request;
    }

    static void Issue(X509Certificate2 ca, string directory, string name, bool server, DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = Request(name, key, false);
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(ca, true, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid(server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2") }, true));
        if (server)
        {
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            names.AddIpAddress(IPAddress.IPv6Loopback);
            request.CertificateExtensions.Add(names.Build());
        }
        using var cert = request.Create(ca, now.AddMinutes(-2), now.AddDays(7), RandomNumberGenerator.GetBytes(16));
        File.WriteAllText(Path.Combine(directory, "ca.pem"), ca.ExportCertificatePem());
        File.WriteAllText(Path.Combine(directory, "cert.pem"), cert.ExportCertificatePem());
        File.WriteAllText(Path.Combine(directory, "key.pem"), key.ExportPkcs8PrivateKeyPem());
    }

    public void Dispose() => root.Delete(recursive: true);
}
