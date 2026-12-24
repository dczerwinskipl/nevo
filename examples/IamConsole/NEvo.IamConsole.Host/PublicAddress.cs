using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace NEvo.IamConsole.Host;

/// <summary>
/// <c>Example:PublicHost</c> makes the example reachable under one more name or address, next to <c>localhost</c>, for example from a
/// phone in the same private network. It has its own certificate, and its own console at <c>https://{host}:5190</c>.
/// </summary>
internal static class PublicAddress
{
    private const string Local = "localhost";

    public static string[] Hosts(IConfiguration configuration)
        => configuration["Example:PublicHost"] is { Length: > 0 } host ? [Local, host] : [Local];

    /// <summary>Everything that has to list the console's addresses, from the one setting.</summary>
    public static void Trust(ConfigurationManager configuration)
    {
        var hosts = Hosts(configuration);
        var settings = new Dictionary<string, string?> { ["AllowedHosts"] = string.Join(';', hosts) };
        foreach (var host in hosts.Skip(1))
        {
            var console = ConsoleAt(host);
            settings["Example:AllowedOrigins:public"] = console;
            settings["Iam:Identity:TrustedRedirectUris:public-callback"] = console + "/callback";
            settings["Iam:Identity:TrustedRedirectUris:public-signed-out"] = console + "/signed-out";
            settings["Example:Setup:Clients:iam-admin:RedirectUris:public"] = console + "/callback";
            settings["Example:Setup:Clients:iam-admin:PostLogoutRedirectUris:public"] = console + "/signed-out";
        }

        configuration.AddInMemoryCollection(settings);
    }

    /// <summary>The console of the same address. The host filter has checked the name of the request.</summary>
    public static string ConsoleAt(string host) => host == Local ? "http://localhost:5190" : $"https://{host}:5190";

    /// <summary>The certificate by the name the client asks for. A client that opens an IP address names none.</summary>
    public static void UseCertificates(this WebApplicationBuilder builder)
    {
        if (builder.Configuration["Example:PublicCertificate"] is not { Length: > 0 } path)
            return;

        var defaults = builder.Configuration.GetSection("Kestrel:Certificates:Default");
        var local = X509CertificateLoader.LoadPkcs12FromFile(defaults["Path"]!, defaults["Password"]);
        var other = X509Certificate2.CreateFromPemFile(path, Path.ChangeExtension(path, ".key"));
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(https =>
            https.ServerCertificateSelector = (connection, name) => name == Local ? local : other));
    }
}
