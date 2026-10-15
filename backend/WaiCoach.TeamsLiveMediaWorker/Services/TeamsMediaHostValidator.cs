using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
using WaiCoach.TeamsLiveMediaWorker.Configuration;

namespace WaiCoach.TeamsLiveMediaWorker.Services;

/// <summary>
/// Read-only checks for the most common causes of Graph 500/1203002 on application-hosted media.
/// Run the Setup-TeamsLiveMedia.ps1 script on the VM when any check fails.
/// </summary>
public sealed class TeamsMediaHostValidator
{
    private static readonly string[] RequiredAzureCaSubjects =
    [
        "Microsoft Azure RSA TLS Issuing CA 03",
        "Microsoft Azure RSA TLS Issuing CA 04",
        "Microsoft Azure RSA TLS Issuing CA 07",
        "Microsoft Azure RSA TLS Issuing CA 08"
    ];

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);

    private readonly TeamsMediaOptions _media;
    private readonly MicrosoftGraphOptions _graph;
    private readonly ILogger<TeamsMediaHostValidator> _logger;
    private readonly object _cacheGate = new();
    private IReadOnlyList<string>? _cachedIssues;
    private DateTime _cachedAtUtc;

    public TeamsMediaHostValidator(
        IOptions<TeamsMediaOptions> media,
        IOptions<MicrosoftGraphOptions> graph,
        ILogger<TeamsMediaHostValidator> logger)
    {
        _media = media.Value;
        _graph = graph.Value;
        _logger = logger;
    }

    public IReadOnlyList<string> Validate(bool force = false)
    {
        lock (_cacheGate)
        {
            if (!force
                && _cachedIssues is not null
                && DateTime.UtcNow - _cachedAtUtc < CacheDuration)
            {
                return _cachedIssues;
            }
        }

        var issues = ValidateUncached();
        lock (_cacheGate)
        {
            _cachedIssues = issues;
            _cachedAtUtc = DateTime.UtcNow;
        }

        return issues;
    }

    private IReadOnlyList<string> ValidateUncached()
    {
        var issues = new List<string>();

        ValidatePackageVersions(issues);
        ValidateCertificate(issues);
        ValidateDns(issues);
        ValidateTcp8445(issues);
        ValidateHttpSysBinding(issues);
        ValidateIntermediateCas(issues);

        foreach (var issue in issues)
        {
            _logger.LogWarning("Teams media preflight: {Issue}", issue);
        }

        if (issues.Count == 0)
        {
            _logger.LogInformation(
                "Teams media preflight passed for {Fqdn}:{Port}. If Join live still returns 500/1203002, confirm Azure NSG UDP {UdpMin}-{UdpMax} and run Setup-TeamsLiveMedia.ps1 as Administrator.",
                _media.ServiceFqdn,
                _media.MediaPublicPort,
                _media.MediaUdpMinPort,
                _media.MediaUdpMaxPort);
        }

        return issues;
    }

    private void ValidatePackageVersions(List<string> issues)
    {
        var graphMedia = typeof(TeamsCallService).Assembly
            .GetReferencedAssemblies()
            .FirstOrDefault(a => string.Equals(a.Name, "Microsoft.Graph.Communications.Calls.Media", StringComparison.Ordinal));
        var skype = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "Microsoft.Skype.Bots.Media", StringComparison.Ordinal));

        var graphVersion = graphMedia?.Version?.ToString() ?? "unknown";
        var skypeVersion = skype?.GetName().Version?.ToString() ?? "unknown";

        _logger.LogInformation(
            "Teams media packages: Graph.Communications.Calls.Media={GraphMedia} Skype.Bots.Media={SkypeMedia}",
            graphVersion,
            skypeVersion);

        if (!string.Equals(graphVersion, "1.2.0.15690", StringComparison.Ordinal)
            || !string.Equals(skypeVersion, "1.31.0.225", StringComparison.Ordinal))
        {
            issues.Add(
                $"Package mismatch causes 500/1203002. Pin Microsoft.Graph.Communications.Calls.Media=1.2.0.15690 and Microsoft.Skype.Bots.Media=1.31.0.225-preview (found Graph={graphVersion}, Skype={skypeVersion}). Run dotnet restore and republish on the VM.");
        }
    }

    private void ValidateCertificate(List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(_media.CertificateThumbprint))
        {
            issues.Add("TeamsMedia:CertificateThumbprint is empty.");
            return;
        }

        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var thumb = _media.CertificateThumbprint.Replace(" ", string.Empty, StringComparison.Ordinal);
            var found = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, validOnly: false);
            if (found.Count == 0)
            {
                issues.Add($"Certificate thumbprint {thumb} was not found in LocalMachine\\My.");
                return;
            }

            var cert = found[0];
            var names = TeamsCallService.CertificateDnsNames(cert);
            if (!TeamsCallService.HostNameMatches(_media.ServiceFqdn, names))
            {
                issues.Add(
                    $"Certificate SAN/CN does not include ServiceFqdn {_media.ServiceFqdn}. Teams media TLS will fail with 500/1203002.");
            }

            if (!cert.HasPrivateKey)
            {
                issues.Add("Teams media certificate has no private key.");
            }

            if (cert.NotAfter < DateTime.UtcNow)
            {
                issues.Add($"Teams media certificate expired on {cert.NotAfter:u}.");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"Could not read the Teams media certificate store: {ex.Message}");
        }
    }

    private void ValidateDns(List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(_media.ServiceFqdn)
            || string.IsNullOrWhiteSpace(_media.InstancePublicIpAddress)
            || !IPAddress.TryParse(_media.InstancePublicIpAddress, out var expectedIp))
        {
            return;
        }

        try
        {
            var resolved = Dns.GetHostAddresses(_media.ServiceFqdn)
                .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
                .ToArray();
            if (resolved.Length == 0)
            {
                issues.Add($"ServiceFqdn {_media.ServiceFqdn} has no IPv4 DNS record.");
                return;
            }

            if (!resolved.Any(ip => ip.Equals(expectedIp)))
            {
                issues.Add(
                    $"DNS for {_media.ServiceFqdn} resolves to {string.Join(", ", resolved.Select(ip => ip.ToString()))}, not configured public IP {expectedIp}.");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"Could not resolve ServiceFqdn {_media.ServiceFqdn}: {ex.Message}");
        }
    }

    private void ValidateTcp8445(List<string> issues)
    {
        if (string.IsNullOrWhiteSpace(_media.ServiceFqdn))
        {
            return;
        }

        try
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync(_media.ServiceFqdn, _media.MediaPublicPort);
            if (!connect.Wait(TimeSpan.FromSeconds(5)))
            {
                issues.Add(
                    $"TCP {_media.MediaPublicPort} on {_media.ServiceFqdn} did not accept a connection within 5s. Open Azure NSG + Windows Firewall inbound TCP {_media.MediaPublicPort} from 52.112.0.0/14 and 52.122.0.0/15.");
            }
        }
        catch (Exception ex)
        {
            issues.Add(
                $"TCP {_media.MediaPublicPort} on {_media.ServiceFqdn} is not reachable from this host ({ex.Message}).");
        }
    }

    private void ValidateHttpSysBinding(List<string> issues)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var output = RunNetsh($"http show sslcert ipport=0.0.0.0:{_media.MediaPublicPort}");
        if (string.IsNullOrWhiteSpace(output))
        {
            issues.Add(
                $"Could not read http.sys binding for 0.0.0.0:{_media.MediaPublicPort}. Run Setup-TeamsLiveMedia.ps1 as Administrator on the VM.");
            return;
        }

        var negotiateLine = output.Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith("Negotiate Client Certificate", StringComparison.OrdinalIgnoreCase));
        if (negotiateLine is null
            || !negotiateLine.Contains(": Enabled", StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(
                $"http.sys on 0.0.0.0:{_media.MediaPublicPort} must have Negotiate Client Certificate : Enabled. Run Setup-TeamsLiveMedia.ps1 as Administrator.");
        }

        var expectedThumb = _media.CertificateThumbprint
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToLowerInvariant();
        var hashLine = output.Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith("Certificate Hash", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(expectedThumb)
            && (hashLine is null || !hashLine.Contains(expectedThumb, StringComparison.OrdinalIgnoreCase)))
        {
            issues.Add(
                $"http.sys on 0.0.0.0:{_media.MediaPublicPort} is not bound to certificate thumbprint {expectedThumb}.");
        }

        var appLine = output.Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith("Application ID", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(_graph.ClientId)
            && (appLine is null || !appLine.Contains(_graph.ClientId, StringComparison.OrdinalIgnoreCase)))
        {
            issues.Add(
                $"http.sys appid should be Graph ClientId {_graph.ClientId}. Re-run Setup-TeamsLiveMedia.ps1.");
        }
    }

    private void ValidateIntermediateCas(List<string> issues)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            using var store = new X509Store(StoreName.CertificateAuthority, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadOnly);
            var subjects = store.Certificates
                .Cast<X509Certificate2>()
                .Select(c => c.Subject)
                .ToList();

            foreach (var required in RequiredAzureCaSubjects)
            {
                if (!subjects.Any(s => s.Contains(required, StringComparison.OrdinalIgnoreCase)))
                {
                    issues.Add(
                        $"LocalMachine\\CA is missing {required}. Teams client-cert TLS to port {_media.MediaPublicPort} fails with 500/1203002 until it is installed.");
                }
            }

            var hasLetsEncryptYr1 = subjects.Any(s =>
                s.Contains("Let's Encrypt", StringComparison.OrdinalIgnoreCase)
                && s.Contains("YR1", StringComparison.OrdinalIgnoreCase));
            if (!hasLetsEncryptYr1)
            {
                issues.Add(
                    "LocalMachine\\CA is missing Let's Encrypt YR1 intermediate. Install it with Setup-TeamsLiveMedia.ps1 if the media cert is signed by Let's Encrypt YR1.");
            }
        }
        catch (Exception ex)
        {
            issues.Add($"Could not inspect LocalMachine\\CA: {ex.Message}");
        }
    }

    private static string RunNetsh(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = arguments,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (process is null)
            {
                return string.Empty;
            }

            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            return stdout;
        }
        catch
        {
            return string.Empty;
        }
    }
}
