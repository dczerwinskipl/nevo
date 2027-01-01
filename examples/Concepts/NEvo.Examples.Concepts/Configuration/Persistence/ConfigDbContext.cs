using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using Shop.Configuration.Domain;

namespace Shop.Configuration.Persistence;

public sealed class ConfigDbContext(DbContextOptions<ConfigDbContext> options) : DbContext(options)
{
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();
    public DbSet<SettingDraft> SettingDrafts => Set<SettingDraft>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Setting>().HasKey(s => s.Key);
        modelBuilder.Entity<FeatureFlag>().HasKey(f => f.Name);
        modelBuilder.Entity<SettingDraft>().HasKey(d => d.Id);
        modelBuilder.ApplyNevoAudit(schema: "config");                 // append-only audit table in this context
    }
}
