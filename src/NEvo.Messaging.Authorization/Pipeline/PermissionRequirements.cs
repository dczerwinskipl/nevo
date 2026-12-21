using System.Collections.Concurrent;
using System.Reflection;
using NEvo.Authorization;

namespace NEvo.Messaging.Authorization;

/// <summary>Collects <c>[RequirePermission&lt;T&gt;]</c> from a message type and a handler method (combined with AND).</summary>
internal static class PermissionRequirements
{
    private static readonly ConcurrentDictionary<(Type, MethodInfo?), IReadOnlyList<PermissionDescriptor>> Cache = new();

    public static IReadOnlyList<PermissionDescriptor> Collect(Type messageType, MethodInfo? handlerMethod)
        => Cache.GetOrAdd((messageType, handlerMethod), static key =>
        {
            var found = new List<PermissionDescriptor>();
            foreach (var attribute in key.Item1.GetCustomAttributes(inherit: true).OfType<IRequirePermission>())
                Add(found, attribute.Permission);
            if (key.Item2 is not null)
                foreach (var attribute in key.Item2.GetCustomAttributes(inherit: true).OfType<IRequirePermission>())
                    Add(found, attribute.Permission);
            return found;
        });

    private static void Add(List<PermissionDescriptor> found, PermissionDescriptor descriptor)
    {
        if (found.All(d => d.Id != descriptor.Id))
            found.Add(descriptor);
    }
}
