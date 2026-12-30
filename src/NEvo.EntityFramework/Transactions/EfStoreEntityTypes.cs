using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Transactions;

namespace NEvo.EntityFramework.Transactions;

/// <summary>The entity types of every context that takes part in NEvo transactions.</summary>
internal sealed class EfStoreEntityTypes(EfStoreRegistry registry, IServiceProvider services) : ITransactionalStoreEntityTypes
{
    public IReadOnlyCollection<(Type StoreType, IReadOnlyCollection<Type> EntityTypes)> Read()
    {
        var stores = new List<(Type, IReadOnlyCollection<Type>)>();

        // A coordinator-enlisted context resolves a connection scope which is only IAsyncDisposable. Nothing was opened, so
        // disposal completes at once.
        var scope = services.CreateAsyncScope();
        try
        {
            foreach (var contextType in registry.ContextTypes)
            {
                // A context can take part in transactions without being a service; there is no model to read then.
                if (scope.ServiceProvider.GetService(contextType) is DbContext context)
                {
                    stores.Add((contextType, context.Model.GetEntityTypes().Select(entity => entity.ClrType).Distinct().ToArray()));
                }
            }
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        return stores;
    }
}
