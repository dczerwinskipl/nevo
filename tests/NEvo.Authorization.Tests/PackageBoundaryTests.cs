using System.Xml.Linq;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace NEvo.Authorization.Tests;

/// <summary>
/// AC11: the package boundaries, read from the project files under <c>src</c>. The lists hold direct references; a new reference is a
/// decision about the boundary, so it must be added here deliberately.
/// </summary>
public class PackageBoundaryTests
{
    private static readonly Dictionary<string, SourceProject> Projects = Load();

    private static readonly string[] AuthorizationPackages =
    [
        "NEvo.Authorization", "NEvo.Authorization.EntityFramework", "NEvo.Messaging.Authorization", "NEvo.Web.Authorization",
        "NEvo.Iam", "NEvo.Iam.Web", "NEvo.Iam.Identity"
    ];

    [Fact]
    public void Every_project_named_by_these_rules_exists()
        => Projects.Keys.Should().Contain([.. AuthorizationPackages, "NEvo.Transactions", "NEvo.EntityFramework", "NEvo.Audit",
            "NEvo.Audit.EntityFramework", "NEvo.Messaging.Audit", "NEvo.Messaging.Web", "NEvo.Messaging.EntityFramework"]);

    // NEvo.Audit names NEvo.Core, which both of its other references bring anyway.
    [Theory]
    [InlineData("NEvo.Authorization", "NEvo.Core")]
    [InlineData("NEvo.Transactions", "NEvo.Core")]
    [InlineData("NEvo.Audit", "NEvo.Core", "NEvo.Transactions", "NEvo.Authorization")]
    [InlineData("NEvo.Audit.EntityFramework", "NEvo.Audit", "NEvo.EntityFramework")]
    [InlineData("NEvo.Messaging.Audit", "NEvo.Audit", "NEvo.Messaging")]
    public void Core_packages_reference_only_their_own_layer(string project, params string[] allowed)
        => Projects[project].Projects.Should().BeEquivalentTo(allowed);

    [Theory]
    [InlineData("NEvo.Authorization")]
    [InlineData("NEvo.Transactions")]
    [InlineData("NEvo.Audit", "Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions")]
    public void Core_packages_use_only_abstractions(string project, params string[] additional)
    {
        string[] allowed =
        [
            "Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.Hosting.Abstractions",
            "Microsoft.Extensions.Logging.Abstractions", "Microsoft.Extensions.Options", .. additional
        ];
        Projects[project].Packages.Should().BeSubsetOf(allowed);
        Projects[project].Frameworks.Should().BeEmpty();
    }

    [Theory]
    [InlineData("NEvo.Transactions", "NEvo.Messaging")]
    [InlineData("NEvo.EntityFramework", "NEvo.Messaging")]
    [InlineData("NEvo.Audit", "NEvo.Messaging")]
    [InlineData("NEvo.Audit", "NEvo.EntityFramework")]
    [InlineData("NEvo.Audit", "NEvo.Web")]
    [InlineData("NEvo.Messaging.Web", "NEvo.Authorization")]
    [InlineData("NEvo.Messaging.Web", "NEvo.Web.Authorization")]
    [InlineData("NEvo.Messaging.Web", "NEvo.Messaging.Authorization")]
    [InlineData("NEvo.Messaging.EntityFramework", "NEvo.Authorization")]
    [InlineData("NEvo.Messaging.EntityFramework", "NEvo.Messaging.Authorization")]
    public void A_package_never_reaches_the_other_one_not_even_transitively(string project, string family)
        => Closure(project).Where(p => IsIn(p, family)).Should().BeEmpty();

    [Fact]
    public void Nothing_outside_iam_references_iam()
        => Projects.Where(p => !IsIn(p.Key, "NEvo.Iam")).Where(p => p.Value.Projects.Any(r => IsIn(r, "NEvo.Iam")))
            .Select(p => p.Key).Should().BeEmpty();

    [Fact]
    public void Among_the_authorization_packages_each_technology_stays_in_its_adapter()
    {
        Using(p => p.Packages.Any(r => r.Contains("EntityFrameworkCore", StringComparison.Ordinal)))
            .Should().BeSubsetOf(["NEvo.Authorization.EntityFramework", "NEvo.Iam", "NEvo.Iam.Web", "NEvo.Iam.Identity"]);
        Using(p => p.Frameworks.Contains("Microsoft.AspNetCore.App") || p.Packages.Any(r => IsIn(r, "Microsoft.AspNetCore")))
            .Should().BeEquivalentTo("NEvo.Web.Authorization", "NEvo.Iam.Web", "NEvo.Iam.Identity");
        Projects.Where(p => p.Value.Packages.Any(r => IsIn(r, "OpenIddict") || IsIn(r, "Microsoft.AspNetCore.Identity")))
            .Select(p => p.Key).Should().BeEquivalentTo("NEvo.Iam.Identity");
    }

    /// <summary>
    /// Level 1: this test project references only NEvo.Authorization, so there is no IAM, access database, Redis or broker to start.
    /// </summary>
    [Fact]
    public async Task A_level_1_application_starts_and_decides_without_any_infrastructure()
    {
        var anna = new Principal(PrincipalKind.User, "anna");
        using var provider = new ServiceCollection()
            .AddNevoAuthorization(authorization => authorization
                .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
                .UseLocalRoles(roles =>
                {
                    roles.Role("reporter").Grants<ExportReports>();
                    roles.Assign(anna, "reporter");
                }))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        foreach (var validator in provider.GetServices<IStartupValidator>())
            validator.Validate();
        foreach (var hosted in provider.GetServices<IHostedService>())
            await hosted.StartAsync(CancellationToken.None);

        (await DecideAsync(anna)).Should().BeTrue();
        (await DecideAsync(new Principal(PrincipalKind.User, "bob"))).Should().BeFalse();
        Closure("NEvo.Authorization").Should().BeEquivalentTo("NEvo.Core");

        async Task<bool> DecideAsync(Principal principal)
        {
            using var identity = provider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(principal));
            using var scope = provider.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<IAuthorizer>().For<ExportReports>().EnsureGrantedAsync(default)).IsRight;
        }
    }

    private static IEnumerable<string> Using(Func<SourceProject, bool> technology)
        => AuthorizationPackages.Where(name => technology(Projects[name]));

    private static bool IsIn(string name, string family)
        => name == family || name.StartsWith(family + ".", StringComparison.Ordinal);

    private static HashSet<string> Closure(string project)
    {
        var reached = new HashSet<string>();
        var open = new Queue<string>([project]);
        while (open.TryDequeue(out var next))
            foreach (var reference in Projects[next].Projects.Where(reached.Add))
                open.Enqueue(reference);
        return reached;
    }

    private static Dictionary<string, SourceProject> Load()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NEvo.sln")))
            root = root.Parent;
        root.Should().NotBeNull("the tests run inside the repository");
        return Directory.EnumerateFiles(Path.Combine(root!.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetFileNameWithoutExtension(f), f =>
            {
                var document = XDocument.Load(f);
                return new SourceProject(
                    [.. Includes(document, "ProjectReference").Select(r => Path.GetFileNameWithoutExtension(r.Replace('\\', '/')))],
                    Includes(document, "PackageReference"),
                    Includes(document, "FrameworkReference"));
            });
    }

    private static string[] Includes(XDocument document, string element)
        => [.. document.Descendants(element).Select(e => (string)e.Attribute("Include")!)];

    private sealed record SourceProject(string[] Projects, string[] Packages, string[] Frameworks);
}
