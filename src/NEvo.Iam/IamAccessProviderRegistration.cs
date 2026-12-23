using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Iam;

/// <summary>The <c>IAccessProvider</c> registration made by <c>UseNevoIam()</c>.</summary>
internal sealed record IamAccessProviderRegistration(ServiceDescriptor Descriptor);
