using NEvo.Iam.Tests;
using Xunit.Abstractions;

namespace NEvo.Iam.Identity.Tests;

public sealed class SqliteRevocationTests(ITestOutputHelper output)
{
    [Fact]
    public Task EveryRevocationSucceedsInsideAnOperation() => RevocationScenarios.EveryRevocationSucceedsInsideAnOperation(null);

    [Fact]
    public Task ARevocationWithoutItsRecordIsRolledBack() => RevocationScenarios.ARevocationWithoutItsRecordIsRolledBack(null);

    [Fact]
    public Task DeletingAnAuthorizationAndAnApplicationJoinsTheOperation()
        => RevocationScenarios.DeletingAnAuthorizationAndAnApplicationJoinsTheOperation(null);

    [Fact]
    public Task PruningRemovesExpiredRows() => RevocationScenarios.PruningRemovesExpiredRows(null);

    [Fact]
    public Task AConcurrentChangeIsNotOverwritten() => RevocationScenarios.AConcurrentChangeIsNotOverwritten(null);

    [Fact]
    public Task UnauthorizedBulkCommandsAreRejected() => RevocationScenarios.UnauthorizedBulkCommandsAreRejected(null);

    [Fact]
    public async Task RevokingAThousandTokensOfOneSubject()
        => output.WriteLine($"1000 tokens revoked in {await RevocationScenarios.RevokingManyTokensOfOneSubject(null, 1000)}");
}

[Trait("Category", "SqlServer")]
public sealed class SqlServerRevocationTests(ITestOutputHelper output)
{
    [SqlServerFact]
    public Task ProtocolFlowsWork() => On(RevocationScenarios.ProtocolFlowsWork);

    [SqlServerFact]
    public Task EveryRevocationSucceedsInsideAnOperation() => On(RevocationScenarios.EveryRevocationSucceedsInsideAnOperation);

    [SqlServerFact]
    public Task ARevocationWithoutItsRecordIsRolledBack() => On(RevocationScenarios.ARevocationWithoutItsRecordIsRolledBack);

    [SqlServerFact]
    public Task DeletingAnAuthorizationAndAnApplicationJoinsTheOperation()
        => On(RevocationScenarios.DeletingAnAuthorizationAndAnApplicationJoinsTheOperation);

    [SqlServerFact]
    public Task PruningRemovesExpiredRows() => On(RevocationScenarios.PruningRemovesExpiredRows);

    [SqlServerFact]
    public Task AConcurrentChangeIsNotOverwritten() => On(RevocationScenarios.AConcurrentChangeIsNotOverwritten);

    [SqlServerFact]
    public Task UnauthorizedBulkCommandsAreRejected() => On(RevocationScenarios.UnauthorizedBulkCommandsAreRejected);

    [SqlServerFact]
    public Task RevokingAThousandTokensOfOneSubject()
        => On(async connection =>
            output.WriteLine($"1000 tokens revoked in {await RevocationScenarios.RevokingManyTokensOfOneSubject(connection, 1000)}"));

    private static async Task On(Func<string?, Task> scenario)
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await scenario(database.ConnectionString);
    }
}
