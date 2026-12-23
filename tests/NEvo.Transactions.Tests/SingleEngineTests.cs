using System.Reflection;
using System.Text.RegularExpressions;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Transactions.Engine;

namespace NEvo.Transactions.Tests;

/// <summary>F10: no second coordinator and no second engine.</summary>
public sealed class SingleEngineTests
{
    private static readonly string Root = FindRepositoryRoot();

    [Fact]
    public void OnlyTheEfTransactionCoordinator_BeginsOrCommitsEfTransactions()
    {
        var offenders = SourceFiles()
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\.(BeginTransaction(Async)?|CommitAsync|Commit)\("))
            .Select(Relative)
            .ToArray();

        offenders.Should().BeEquivalentTo(["src/NEvo.EntityFramework/Transactions/EfTransactionCoordinator.cs"]);
    }

    [Fact]
    public void OnlyTheEngine_DrivesATransactionProvider()
    {
        // ExecuteInTransactionAsync is called on an ITransactionProvider only by the engine; NEvo.EntityFramework implements the
        // provider on the coordinator, and NEvo.Iam's audit-only fallback uses the coordinator directly.
        var callers = SourceFiles()
            .Where(f => File.ReadAllText(f).Contains(".ExecuteInTransactionAsync("))
            .Select(Relative)
            .Where(f => !f.StartsWith("src/NEvo.EntityFramework/", StringComparison.Ordinal) && !f.StartsWith("src/NEvo.Iam/", StringComparison.Ordinal))
            .ToArray();

        callers.Should().BeEquivalentTo(["src/NEvo.Transactions/Engine/TransactionEngine.cs"]);
    }

    [Fact]
    public async Task BothPaths_UseTheSingleEngineInstance()
    {
        await using var harness = new Harness();
        await using var scope = harness.Start().CreateAsyncScope();
        var services = scope.ServiceProvider;
        var engine = services.GetRequiredService<TransactionEngine>();

        EngineOf(services.GetRequiredService<ITransactionalExecutor>()).Should().BeSameAs(engine);
        EngineOf(services.GetRequiredService<TransactionMessageProcessingMiddleware>()).Should().BeSameAs(engine);
        EngineOf(services.GetRequiredService<TransactionHandlerMiddleware>()).Should().BeSameAs(engine);
        EngineOf(services.GetRequiredService<TransactionRetryMessageProcessingMiddleware>()).Should().BeSameAs(engine);
        typeof(TransactionMessageProcessingMiddleware).Assembly.GetTypes()
            .Should().NotContain(t => t.Name == "TransactionBoundaryRunner" || t.Name == "TransactionExecutionContext");
    }

    private static object? EngineOf(object instance)
        => instance.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(f => f.FieldType == typeof(TransactionEngine))
            .GetValue(instance);

    private static IEnumerable<string> SourceFiles()
        => Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NEvo.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root (NEvo.sln) not found.");
    }
}
