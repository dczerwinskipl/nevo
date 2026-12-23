using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Iam.Persistence;

/// <summary>Carries the contributor set into <see cref="IamDbContext"/>; its key is part of the model cache key.</summary>
internal sealed class IamModelExtension : IDbContextOptionsExtension
{
    public IamModelExtension(IReadOnlyList<IIamModelContributor> contributors)
    {
        Contributors = contributors;
        Key = string.Join("|", contributors.Select(c => c.GetType().AssemblyQualifiedName).Order(StringComparer.Ordinal));
        Info = new ExtensionInfo(this);
    }

    public IReadOnlyList<IIamModelContributor> Contributors { get; }

    public string Key { get; }

    public DbContextOptionsExtensionInfo Info { get; }

    public void ApplyServices(IServiceCollection services)
    {
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IamModelExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        private new IamModelExtension Extension => (IamModelExtension)base.Extension;

        public override bool IsDatabaseProvider => false;

        public override string LogFragment => $"IamModel={Extension.Key} ";

        public override int GetServiceProviderHashCode() => StringComparer.Ordinal.GetHashCode(Extension.Key);

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
            => other is ExtensionInfo info && info.Extension.Key == Extension.Key;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["NEvo.Iam:Model"] = Extension.Key;
    }
}

/// <summary>Model cache key including the contributor set, so hosts with different modules get different models.</summary>
internal sealed class IamModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime)
        => context is IamDbContext iam
            ? (context.GetType(), iam.ModelKey, designTime)
            : (object)(context.GetType(), designTime);
}
