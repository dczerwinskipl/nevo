using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>A mutable <c>Name</c> with a stable primary key: the rename-reclassification fixture of A19.</summary>
public sealed class Setting
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public bool IsSecret { get; set; }
}

/// <summary>An unrecorded, expiring entity (row 6/7 fixtures).</summary>
public sealed class SettingDraft
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class FeatureFlag
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; }
}

/// <summary>Store-generated integer key (A20, A23).</summary>
public sealed class Counter
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
}

/// <summary>An entity with a version check, for real concurrency conflicts.</summary>
public sealed class Versioned
{
    public int Id { get; set; }
    public int Version { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>Composite key (A20).</summary>
public sealed class TenantItem
{
    public string TenantId { get; set; } = "";
    public string Code { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class ConfigDbContext(DbContextOptions<ConfigDbContext> options) : DbContext(options)
{
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<FeatureFlag> FeatureFlags => Set<FeatureFlag>();
    public DbSet<SettingDraft> SettingDrafts => Set<SettingDraft>();
    public DbSet<Counter> Counters => Set<Counter>();
    public DbSet<TenantItem> TenantItems => Set<TenantItem>();
    public DbSet<Versioned> Versioned => Set<Versioned>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Setting>().HasKey(s => s.Id);
        modelBuilder.Entity<Setting>().Property(s => s.Id).ValueGeneratedNever();
        modelBuilder.Entity<FeatureFlag>().HasKey(f => f.Name);
        modelBuilder.Entity<SettingDraft>().HasKey(d => d.Id);
        modelBuilder.Entity<SettingDraft>().Property(d => d.Id).ValueGeneratedNever();
        modelBuilder.Entity<Counter>().HasKey(c => c.Id);
        modelBuilder.Entity<TenantItem>().HasKey(t => new { t.TenantId, t.Code });
        modelBuilder.Entity<Versioned>().Property(v => v.Version).IsConcurrencyToken();
        modelBuilder.ApplyNevoAudit();
    }
}

/// <summary>The second store of A5: its own context, store key and log.</summary>
public sealed class Note
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public sealed class OtherDbContext(DbContextOptions<OtherDbContext> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Note>().HasKey(n => n.Id);
        modelBuilder.ApplyNevoAudit();
    }
}
