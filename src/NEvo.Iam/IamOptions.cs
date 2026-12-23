using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace NEvo.Iam;

/// <summary>IAM host options, bound from the <c>Iam</c> configuration section by <c>AddNevoIam</c>.</summary>
public sealed class IamOptions
{
    /// <summary><c>Iam:ApplicationSource</c>: the catalog source id of this host.</summary>
    public string ApplicationSource { get; set; } = "default";

    /// <summary><c>Iam:Bootstrap:AdministratorSubject</c>, <c>kind:id</c>.</summary>
    public string? BootstrapAdministratorSubject { get; set; }

    /// <summary><c>Iam:Bootstrap:Nonce</c>; a new value means one recovery run.</summary>
    public string BootstrapNonce { get; set; } = "initial";

    /// <summary><c>Iam:Bootstrap:Grants</c>: registered business permission ids granted directly to the bootstrap subject.</summary>
    public IList<string> BootstrapGrants { get; } = new List<string>();

    /// <summary>
    /// <c>Iam:SystemRoleUpgrade</c>: the version (template hash) of the <c>iam-administrator</c> definition the host operator approves.
    /// When it equals the version of this host's definition and the database has a pending or dismissed proposal for it, startup
    /// applies it, so every current holder of the role gets its permissions. Unset or any other value changes nothing. An
    /// approval is for that one definition only.
    /// </summary>
    public string? SystemRoleUpgrade { get; set; }

    /// <summary>Zero keeps audit records.</summary>
    public TimeSpan AuditRetention { get; set; } = TimeSpan.Zero;

    internal const string SectionName = "Iam";

    /// <summary><c>Iam:ApplicationSource</c>: forwarded to <c>AuditOptions.ApplicationContext</c> when that is unset.</summary>
    internal const string ApplicationSourceKey = "ApplicationSource";

    /// <summary><c>Iam:FailureAuditTimeout</c>: forwarded to <c>AuditOptions.FailureWriteTimeout</c> while that has its default.</summary>
    internal const string FailureAuditTimeoutKey = "FailureAuditTimeout";

    /// <summary>Binds the <c>Iam</c> section without a configuration-binder dependency.</summary>
    internal static void Bind(IConfiguration configuration, IamOptions options)
    {
        var section = configuration.GetSection(SectionName);
        if (section[ApplicationSourceKey] is { Length: > 0 } applicationSource)
            options.ApplicationSource = applicationSource;
        if (section["Bootstrap:AdministratorSubject"] is { } subject)
            options.BootstrapAdministratorSubject = subject;
        if (section["Bootstrap:Nonce"] is { } nonce)
            options.BootstrapNonce = nonce;
        if (section[nameof(SystemRoleUpgrade)] is { Length: > 0 } upgrade)
            options.SystemRoleUpgrade = upgrade;

        var grants = section.GetSection("Bootstrap:Grants").GetChildren().Select(c => c.Value).OfType<string>().ToArray();
        if (grants.Length > 0)
        {
            options.BootstrapGrants.Clear();
            foreach (var grant in grants)
                options.BootstrapGrants.Add(grant);
        }

        if (section[nameof(AuditRetention)] is { } retention)
            options.AuditRetention = TimeSpan.Parse(retention, CultureInfo.InvariantCulture);
    }
}
