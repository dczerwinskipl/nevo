using NEvo.Authorization.Extensibility;
using FluentAssertions;
using Xunit;
using System.Linq.Expressions;

namespace NEvo.Authorization.Tests;

public class ProtectedPathTests
{
    public sealed class Category { public Guid Id { get; set; } }

    public sealed class Product { public Category Category { get; set; } = new(); public Guid CategoryId { get; set; } }

    public sealed class Line { public Product Product { get; set; } = new(); public int Qty { get; set; } }

    public sealed class Customer { public int RegionId { get; set; } }

    public sealed class Project { public Customer Customer { get; set; } = new(); }

    public class Doc
    {
        public Guid CompanyId { get; set; }
        public Project Project { get; set; } = new();
        public List<Line> Lines { get; set; } = [];
        public string? Name { get; set; }
    }

    public sealed class SpecialDoc : Doc { public Guid Extra { get; set; } }

    public static bool Whole(Doc doc) => doc is not null;

    private static IReadOnlyList<ProtectedPath> Analyze(Expression<Func<Doc, ConditionContext, bool>> condition)
        => ProtectedPathExtractor.Analyze(condition, "test");

    private static IReadOnlyList<ProtectedPath> AnalyzeSelector<TValue>(Expression<Func<Doc, TValue>> selector)
        => ProtectedPathExtractor.Analyze(selector, "test");

    private static string[] Segments(ProtectedPath path) => path.Segments.Select(s => s.Body.ToString()).ToArray();

    [Fact]
    public void A_single_member_is_one_path_with_one_segment()
    {
        var paths = AnalyzeSelector(d => d.CompanyId);

        paths.Should().ContainSingle();
        Segments(paths[0]).Should().Equal("d.CompanyId");
        paths[0].IsUnanalyzable.Should().BeFalse();
        paths[0].Origin.Should().Be("test");
    }

    [Fact]
    public void A_whole_navigation_chain_is_one_segment()
    {
        var paths = AnalyzeSelector(d => d.Project.Customer.RegionId);

        paths.Should().ContainSingle();
        Segments(paths[0]).Should().Equal("d.Project.Customer.RegionId");
    }

    [Fact]
    public void Each_member_a_condition_reads_is_a_path()
    {
        var paths = Analyze((d, ctx) => d.Name != ctx.Effective.Id && d.CompanyId != Guid.Empty);

        paths.Select(p => Segments(p).Single()).Should().BeEquivalentTo("d.Name", "d.CompanyId");
    }

    [Fact]
    public void A_collection_segment_continues_the_path_with_the_nested_lambda()
    {
        var category = Guid.NewGuid();
        var paths = Analyze((d, _) => d.Lines.Any(l => l.Product.CategoryId == category));

        paths.Should().ContainSingle();
        Segments(paths[0]).Should().Equal("d.Lines", "l.Product.CategoryId");
    }

    [Fact]
    public void A_collection_narrowed_by_element_preserving_operators_keeps_the_binding()
    {
        var paths = Analyze((d, _) => d.Lines.Where(l => l.Qty > 1).Any(l => l.Product.Category.Id == Guid.Empty));

        paths.Select(Segments).Should().BeEquivalentTo(new[]
        {
            new[] { "d.Lines", "l.Qty" },
            new[] { "d.Lines", "l.Product.Category.Id" }
        });
    }

    [Fact]
    public void A_collection_without_a_nested_member_is_a_path_of_its_own()
    {
        var paths = Analyze((d, _) => d.Lines.Any());

        paths.Should().ContainSingle();
        Segments(paths[0]).Should().Equal("d.Lines");
    }

    [Fact]
    public void A_nested_lambda_over_an_unrelated_source_is_unanalyzable()
    {
        var ids = new[] { Guid.NewGuid() };
        var paths = Analyze((d, _) => ids.Any(x => x == d.CompanyId));

        paths.Should().ContainSingle().Which.IsUnanalyzable.Should().BeTrue();
    }

    [Fact]
    public void Analysis_never_invokes_property_getters()
    {
        var holder = new Holder();
        Analyze((d, _) => holder.Items.Contains(d.CompanyId));
        Analyze((d, _) => d.CompanyId == holder.Id);

        holder.Invoked.Should().Be(0);
    }

    public sealed class Holder
    {
        public int Invoked;
        public IEnumerable<Guid> Items { get { Invoked++; return []; } }
        public Guid Id { get { Invoked++; return Guid.Empty; } }
    }

    [Fact]
    public void Unanalyzable_cases_become_a_single_unanalyzable_path()
    {
        var other = new[] { new Doc() }.AsQueryable();

        void Unanalyzable(Expression<Func<Doc, ConditionContext, bool>> condition, string reason)
        {
            var paths = Analyze(condition);
            paths.Should().ContainSingle();
            paths[0].IsUnanalyzable.Should().BeTrue();
            paths[0].UnanalyzableReason.Should().Contain(reason);
            paths[0].Segments.Should().BeEmpty();
        }

        Unanalyzable((d, _) => Whole(d), "other than as the start of a member chain");
        Unanalyzable((d, _) => (object)d == null, "other than as the start of a member chain");
        Unanalyzable((d, _) => ((SpecialDoc)d).Extra == Guid.Empty, "cast");
        Unanalyzable((d, _) => other.Any(o => o.CompanyId == d.CompanyId), "additional query root");
        Unanalyzable((d, _) => Helper(d.Lines).Any(l => l.Qty > 1), "not bound to a member chain");
        Unanalyzable((d, _) => d.Name!.Trim().Length > 1, "computed expression");
    }

    private static IEnumerable<Line> Helper(IEnumerable<Line> lines) => lines;
}
