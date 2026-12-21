using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace NEvo.Iam;

/// <summary>IAM host options, bound from the <c>Iam</c> configuration section by <c>AddNevoIam</c>.</summary>
public sealed class IamOptions
{
    /// <summary>Catalog source id of this host.</summary>
    public string ApplicationSource { get; set; } = default!;

    /// <summary><c>Iam:Bootstrap:AdministratorSubject</c>, <c>kind:id</c>.</summary>
    public string? BootstrapAdministratorSubject { get; set; }

    /// <summary><c>Iam:Bootstrap:Nonce</c>; a new value means one recovery run.</summary>
    public string BootstrapNonce { get; set; } = "initial";

    /// <summary><c>Iam:Bootstrap:Grants</c>: registered business permission ids granted directly to the bootstrap subject.</summary>
    public IList<string> BootstrapGrants { get; } = new List<string>();

    /// <summary>Zero keeps audit records.</summary>
    public TimeSpan AuditRetention { get; set; } = TimeSpan.Zero;

    /// <summary>Bound of the independent failure-audit write; never the caller's token.</summary>
    public TimeSpan FailureAuditTimeout { get; set; } = TimeSpan.FromSeconds(10);

    internal const string SectionName = "Iam";

    /// <summary>Binds the <c>Iam</c> section without a configuration-binder dependency.</summary>
    internal static void Bind(IConfiguration configuration, IamOptions options)
    {
        var section = configuration.GetSection(SectionName);
        if (section[nameof(ApplicationSource)] is { } source)
            options.ApplicationSource = source;
        if (section["Bootstrap:AdministratorSubject"] is { } subject)
            options.BootstrapAdministratorSubject = subject;
        if (section["Bootstrap:Nonce"] is { } nonce)
            options.BootstrapNonce = nonce;

        var grants = section.GetSection("Bootstrap:Grants").GetChildren().Select(c => c.Value).OfType<string>().ToArray();
        if (grants.Length > 0)
        {
            options.BootstrapGrants.Clear();
            foreach (var grant in grants)
                options.BootstrapGrants.Add(grant);
        }

        if (section[nameof(AuditRetention)] is { } retention)
            options.AuditRetention = TimeSpan.Parse(retention, CultureInfo.InvariantCulture);
        if (section[nameof(FailureAuditTimeout)] is { } timeout)
            options.FailureAuditTimeout = TimeSpan.Parse(timeout, CultureInfo.InvariantCulture);
    }
}
