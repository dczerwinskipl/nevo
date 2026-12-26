using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Messaging.Handling;
using NEvo.Authorization.Extensibility;

namespace NEvo.Messaging.Authorization;

/// <summary>
/// Startup validation of the message pipeline: every <c>[RequirePermission&lt;T&gt;]</c> on a handler-extracted message type or
/// handler method references a registered permission, and a <c>For&lt;TMessage&gt;()</c> binding of a message with
/// requirements covers every declared dimension of each required permission.
/// </summary>
internal sealed class MessageAuthorizationStartupValidator(
    IEnumerable<IMessageHandlerProvider> handlerProviders,
    IPermissionRegistry registry,
    BindingRegistry bindings) : IValidateOptions<MessageAuthorizationOptions>
{
    public ValidateOptionsResult Validate(string? name, MessageAuthorizationOptions options)
    {
        var errors = new List<string>();
        var seen = new HashSet<(Type, System.Reflection.MethodInfo?)>();

        foreach (var provider in handlerProviders)
        {
            foreach (var handler in provider.GetMessageHandlers().Values.SelectMany(h => h))
            {
                var description = handler.HandlerDescription;
                if (!seen.Add((description.MessageType, description.Method)))
                {
                    continue;
                }

                foreach (var requirement in PermissionRequirements.Collect(description.MessageType, description.Method))
                {
                    var registered = registry.Find(requirement.Id).IfNoneUnsafe((PermissionDescriptor?)null);
                    if (registered is null)
                    {
                        errors.Add($"'{description.MessageType.FullName}' ({description.HandlerType.FullName}) requires permission '{requirement.Id}', which is not registered.");
                        continue;
                    }

                    var binding = bindings.Find(description.MessageType);
                    if (binding is null)
                    {
                        continue;
                    }

                    foreach (var dimension in registered.Dimensions.Where(d => !binding.DimensionIds.Contains(d.Id)))
                    {
                        errors.Add($"The binding of '{description.MessageType.FullName}' does not cover dimension '{dimension.Id}' of required permission '{registered.Id}'.");
                    }
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new AuthorizationConfigurationException(
                "Message authorization configuration is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, errors.Distinct()));
        }

        return ValidateOptionsResult.Success;
    }
}
