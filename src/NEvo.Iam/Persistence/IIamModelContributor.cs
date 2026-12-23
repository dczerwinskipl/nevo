using Microsoft.EntityFrameworkCore;

namespace NEvo.Iam;

/// <summary>
/// Contributes entity configuration to <see cref="IamDbContext"/> (schema <c>iam</c>). Implemented by NEvo.Iam modules only;
/// not a host extension point. The model cache key includes the set of registered contributors.
/// </summary>
public interface IIamModelContributor
{
    void Configure(ModelBuilder modelBuilder);
}
