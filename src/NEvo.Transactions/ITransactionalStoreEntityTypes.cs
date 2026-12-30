namespace NEvo.Transactions;

/// <summary>
/// What the transactional stores of the application keep, for a start-up check of a package that does not know the store.
/// A storage package registers it.
/// </summary>
internal interface ITransactionalStoreEntityTypes
{
    IReadOnlyCollection<(Type StoreType, IReadOnlyCollection<Type> EntityTypes)> Read();
}
