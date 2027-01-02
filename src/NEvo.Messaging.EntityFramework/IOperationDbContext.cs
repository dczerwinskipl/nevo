namespace NEvo.Messaging.EntityFramework;

public interface IOperationDbContext : IDbContext
{
    DbSet<OperationRow> Operations { get; }
}
