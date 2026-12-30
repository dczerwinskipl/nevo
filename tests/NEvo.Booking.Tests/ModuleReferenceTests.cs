using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using NEvo.Ddd;

namespace NEvo.Booking.Tests;

/// <summary>
/// AC1, read from the project files: a module knows neither its host nor a transport. A module is every
/// <c>NEvo.Booking.&lt;Module&gt;.Domain</c>, so modules added later are covered.
/// </summary>
public sealed class ModuleReferenceTests
{
    private static readonly string[] Modules = Directory
        .GetDirectories(ExampleRepository.BookingSystem(), "NEvo.Booking.*.Domain")
        .Select(d => Path.GetFileName(d)["NEvo.Booking.".Length..^".Domain".Length])
        .ToArray();

    [Fact]
    public void TheModules_AreFound() => Modules.Should().Contain(["RoomManagement", "Availability", "Reservations"]);

    [Fact]
    public void ADomain_ReferencesOnlyLanguageExt_AndAtMostNEvoDdd()
    {
        foreach (var module in Modules)
        {
            var domain = Project.Of($"NEvo.Booking.{module}.Domain")!;

            domain.Packages.Should().Equal(["LanguageExt.Core"], domain.Name);
            domain.Projects.Select(p => p.Name).Should().BeSubsetOf(["NEvo.Ddd"], domain.Name);
            domain.Frameworks.Should().BeEmpty(domain.Name);
        }
    }

    [Fact]
    public void TheDomainsWithAggregates_ReferenceNEvoDdd()
    {
        foreach (var module in (string[])["Availability", "Reservations"])
        {
            var domain = Project.Of($"NEvo.Booking.{module}.Domain")!;

            domain.Projects.Select(p => p.Name).Should().Equal(["NEvo.Ddd"], domain.Name);
        }
    }

    [Fact]
    public void RoomManagement_UsesNoDddPackage() =>
        new[] { "NEvo.Booking.RoomManagement", "NEvo.Booking.RoomManagement.Domain" }
            .SelectMany(name => Project.Of(name)!.WithEverythingItReferences())
            .SelectMany(p => p.Projects.Select(r => r.Name).Concat(p.Packages))
            .Should().NotContain(name => name.Contains("Ddd"));

    [Fact]
    public void AContractsProject_HasNoDomainEvent()
    {
        foreach (var module in Modules)
        {
            var contracts = Assembly.Load($"NEvo.Booking.{module}.Contracts");

            contracts.GetTypes().Where(typeof(IDomainEvent).IsAssignableFrom).Should().BeEmpty(contracts.GetName().Name);
        }
    }

    [Fact]
    public void AContractsProject_ReferencesNoOtherModule()
    {
        foreach (var contracts in Modules.Select(m => Project.Of($"NEvo.Booking.{m}.Contracts")).OfType<Project>())
        {
            contracts.Projects.Select(p => p.Name).Should().BeSubsetOf(["NEvo.Messaging", "NEvo.Messaging.Cqrs"], contracts.Name);
            contracts.Packages.Should().BeEmpty(contracts.Name);
            contracts.Frameworks.Should().BeEmpty(contracts.Name);
        }
    }

    [Fact]
    public void AModuleProject_ReferencesItsDomain_Contracts_AndTheFramework()
    {
        foreach (var module in Modules)
        {
            if (Project.Of($"NEvo.Booking.{module}") is not { } project)
                continue;

            foreach (var reference in project.Projects.Where(p => p.Name.StartsWith("NEvo.Booking.", StringComparison.Ordinal)))
            {
                (reference.Name == $"NEvo.Booking.{module}.Domain" || reference.Name.EndsWith(".Contracts", StringComparison.Ordinal))
                    .Should().BeTrue($"{project.Name} references {reference.Name}");
            }
        }
    }

    [Fact]
    public void AModuleProject_ReachesNoHostAndNoTransport()
    {
        foreach (var project in Modules.Select(m => Project.Of($"NEvo.Booking.{m}")).OfType<Project>())
        {
            foreach (var reached in project.WithEverythingItReferences())
            {
                var path = $"{project.Name} reaches {reached.Name}";
                reached.Frameworks.Should().BeEmpty(path);
                reached.Packages.Should().NotContain(p => p.StartsWith("Microsoft.AspNetCore") || p.StartsWith("Aspire."), path);
                reached.IsHostOrTransport().Should().BeFalse(path);
            }
        }
    }

    [Fact]
    public void TheMonolith_DoesNotReferenceWhatOnlyASplitNeeds() =>
        Project.Of("NEvo.Booking.Monolith")!.WithEverythingItReferences().Select(p => p.Name)
            .Should().NotContain("NEvo.Booking.ServiceHosting");

    [Fact]
    public void WhatOnlyASplitNeeds_KnowsNoModule() =>
        Project.Of("NEvo.Booking.ServiceHosting")!.WithEverythingItReferences().Select(p => p.Name)
            .Should().OnlyContain(name => name == "NEvo.Booking.ServiceHosting" || !name.StartsWith("NEvo.Booking."));

    [Theory]
    [InlineData("RoomManagement")]
    [InlineData("Availability")]
    [InlineData("Reservations")]
    public void AService_HostsOneModule_AndSeesOnlyTheContractsOfOthers(string module)
    {
        var references = Project.Of($"NEvo.Booking.{module}.Service")!.WithEverythingItReferences().Select(p => p.Name).ToList();

        references.Should().Contain("NEvo.Booking.ServiceHosting");
        foreach (var other in Modules.Where(m => m != module))
        {
            references.Should().NotContain(name => name == $"NEvo.Booking.{other}" || name == $"NEvo.Booking.{other}.Api"
                                                   || name == $"NEvo.Booking.{other}.Domain");
        }
    }

    private sealed class Project
    {
        private readonly XDocument _file;
        private readonly string _path;

        private Project(string path)
        {
            _path = path;
            _file = XDocument.Load(path);
        }

        public string Name => Path.GetFileNameWithoutExtension(_path);

        public IReadOnlyList<string> Packages => Included("PackageReference").ToList();

        public IReadOnlyList<string> Frameworks => Included("FrameworkReference").ToList();

        public IReadOnlyList<Project> Projects => Included("ProjectReference")
            .Select(include => new Project(Path.GetFullPath(include.Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar), Path.GetDirectoryName(_path)!)))
            .ToList();

        public static Project? Of(string name)
        {
            var path = ExampleRepository.BookingSystem(name, name + ".csproj");
            return File.Exists(path) ? new Project(path) : null;
        }

        public IEnumerable<Project> WithEverythingItReferences() =>
            new[] { this }.Concat(Projects.SelectMany(p => p.WithEverythingItReferences())).DistinctBy(p => p.Name);

        public bool IsHostOrTransport() =>
            Name is "NEvo.Web" or "NEvo.Booking.Monolith" or "NEvo.Booking.Hosting" or "NEvo.Booking.ServiceHosting"
                or "NEvo.Booking.ServiceDefaults"
            || Name.Split('.').Any(part => part is "Web" or "Api" or "Service" or "Iam");

        private IEnumerable<string> Included(string item) => _file.Descendants(item).Select(e => e.Attribute("Include")!.Value);
    }
}
