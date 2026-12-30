using System.Reflection;

namespace NEvo.Ddd.EventSourcing.Evolving;

public static class AggregateEvolverExtractor
{
    public static IEnumerable<(Type EventType, Type DeclaringType, Delegate Decider)> ExtractEvolvers(Type aggregateType)
    {
        // Ensure the type implements IAggregateRoot<>
        var aggregateRootInterface = aggregateType
            .GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAggregateRoot<>));

        if (aggregateRootInterface == null)
        {
            return [];
        }

        var genericArguments = aggregateRootInterface.GetGenericArguments();
        var idType = genericArguments[0];
        var internalExtractEvolvers = InternalExtractEvolversMethod.MakeGenericMethod(aggregateType, idType);

        return (IEnumerable<(Type, Type, Delegate)>)internalExtractEvolvers.Invoke(null, null)!;
    }

    private static bool IsEvent(this Type type)
        => type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAggregateEvent<,>));

    private static IEnumerable<Type> GetAllAggregateImplementations(Type aggregateType)
        => aggregateType.Assembly.GetTypes()
            .Where(aggregateType.IsAssignableFrom);

    private static IEnumerable<MethodInfo> WithValidReturnType(this IEnumerable<MethodInfo> methods, Type aggregateType)
        => methods
            .Where(m => aggregateType.IsAssignableFrom(m.ReturnType));

    private static IEnumerable<(MethodInfo Method, Type EventType)> WithEventInputParameter(this IEnumerable<MethodInfo> methods)
        => methods.Where(m => m.GetParameters().Length == 1)
            .Where(m => m.GetParameters()[0].ParameterType.IsEvent())
            .Select(m => (m, m.GetParameters()[0].ParameterType));

    private static readonly MethodInfo InternalExtractEvolversMethod = typeof(AggregateEvolverExtractor)
            .GetMethod(nameof(InternalExtractEvolvers), BindingFlags.Static | BindingFlags.NonPublic)!;

    private static IEnumerable<(Type EventType, Type DeclaringType, Delegate Decider)> InternalExtractEvolvers<TAggregate, TId>()
        where TAggregate : IAggregateRoot<TId>
        where TId : notnull
        // DeclaredOnly: every assignable type is already its own entry in
        // GetAllAggregateImplementations, so an inherited instance method would
        // otherwise be re-extracted once per subclass, producing duplicate candidates
        // that all report the same (base) DeclaringType — a spurious same-type tie for
        // most-specific-wins resolution once a state type is three or more levels deep.
        => FindEventMethods(typeof(TAggregate))
            .Select(input => ToEvolver<TAggregate, TId>(input.Method, input.EventType));

    /// <summary>The <c>Apply</c> methods of the aggregate and its state types, with the event type each takes.</summary>
    internal static IEnumerable<(MethodInfo Method, Type EventType)> FindEventMethods(Type aggregateType)
        => GetAllAggregateImplementations(aggregateType)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .WithValidReturnType(aggregateType)
            .WithEventInputParameter();

    private static (Type EventType, Type DeclaringType, Delegate Decider) ToEvolver<TAggregate, TId>(MethodInfo method, Type eventType)
        where TAggregate : IAggregateRoot<TId>
        where TId : notnull
    {
        if (MessageEvents.IsMessage(eventType))
        {
            throw new DomainEventConfigurationException(MessageEvents.Refusal(method, eventType));
        }

        var createEvolver = CreateDecideMethod.MakeGenericMethod([typeof(TAggregate), typeof(TId)]);
        var evolver = (Delegate)createEvolver.Invoke(null, [method])!;
        return (eventType, method.DeclaringType!, evolver);
    }

    private static readonly MethodInfo CreateDecideMethod = typeof(AggregateEvolverExtractor)
                .GetMethod(nameof(CreateEvolve), BindingFlags.Static | BindingFlags.NonPublic)!;
    private static AggregateEvolver.EvolveDelegate<TAggregate, TId> CreateEvolve<TAggregate, TId>(MethodInfo methodInfo)
        where TAggregate : IAggregateRoot<TId>
        where TId : notnull => (aggregateOption, @event)
        => methodInfo.IsStatic ?
                aggregateOption.Match<Either<Exception, TAggregate>>(
                    Some: aggregate => new InvalidOperationException($"Aggregate {aggregate.GetType().Name} already exists"),
                    None: () => (TAggregate)methodInfo.Invoke(null, [@event])!
                ) :
                aggregateOption.Match<Either<Exception, TAggregate>>(
                    Some: aggregate => (TAggregate)methodInfo.Invoke(aggregate, [@event])!,
                    None: () => new InvalidOperationException("Aggregate doesn't exist")
                );
}