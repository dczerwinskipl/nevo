using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace NEvo.Authorization.EntityFramework.Tests;

public sealed class Company
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? Region { get; set; }
}

public sealed class Product
{
    public Guid Id { get; set; }
    public int CategoryId { get; set; }
}

public sealed class Line
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int Qty { get; set; }
}

public sealed class Flag
{
    public Guid Id { get; set; }
    public Guid InvoiceId { get; set; }
}

public sealed class InvoiceRouting
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
}

public sealed class Invoice
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid? PreviousCompanyId { get; set; }
    public int Amount { get; set; }
    public string Status { get; set; } = "New";
    public string? Note { get; set; }
    public string Number { get; set; } = "";
    public Guid OwnerCompanyId { get; set; }
    public InvoiceRouting? Routing { get; set; }
    public Guid? ParentId { get; set; }
    public Invoice? Parent { get; set; }
    public List<Line> Lines { get; set; } = [];
}

/// <summary>Conventional mapping: FK is the CLR property <c>CompanyId</c>.</summary>
public class CtxA(DbContextOptions options) : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Line> Lines => Set<Line>();
    public DbSet<Flag> Flags => Set<Flag>();

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Company>();
        modelBuilder.Entity<Product>();
        modelBuilder.Entity<Flag>();
        modelBuilder.Entity<Line>().HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId);
        modelBuilder.Ignore<InvoiceRouting>();
        modelBuilder.Entity<Invoice>(b =>
        {
            b.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.InvoiceId);
            b.HasOne(i => i.Parent).WithMany().HasForeignKey(i => i.ParentId);
            b.Ignore(i => i.Routing);
            b.Ignore(i => i.OwnerCompanyId);
            Configure(modelBuilder, b);
        });
    }

    protected virtual void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
        => invoice.HasOne(i => i.Company).WithMany().HasForeignKey(i => i.CompanyId);
}

/// <summary>The FK is the shadow property <c>CompanyKey</c>; the CLR <c>CompanyId</c> is a plain column.</summary>
public sealed class CtxB(DbContextOptions options) : CtxA(options)
{
    protected override void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
    {
        invoice.HasOne(i => i.Company).WithMany().HasForeignKey("CompanyKey");
        invoice.Property(i => i.CompanyId);
    }
}

/// <summary>Table splitting: <c>Invoice</c> and <c>InvoiceRouting</c> share <c>Invoices</c>; <c>OwnerCompanyId</c> and <c>Routing.CompanyId</c> share a column.</summary>
public sealed class CtxD(DbContextOptions options) : CtxA(options)
{
    protected override void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
    {
        invoice.Ignore(i => i.Company);
        invoice.Ignore(i => i.CompanyId);
        invoice.ToTable("Invoices");
        invoice.Property(i => i.OwnerCompanyId).HasColumnName("CompanyId");
        invoice.HasOne(i => i.Routing).WithOne().HasForeignKey<InvoiceRouting>(r => r.Id);
        invoice.Navigation(i => i.Routing).IsRequired();
        modelBuilder.Entity<InvoiceRouting>(r =>
        {
            r.ToTable("Invoices");
            r.Property(x => x.CompanyId).HasColumnName("CompanyId");
        });
    }
}

public sealed class CtxComputed(DbContextOptions options) : CtxA(options)
{
    protected override void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
    {
        base.Configure(modelBuilder, invoice);
        invoice.Property(i => i.Number).HasComputedColumnSql("'N-' || Amount");
    }
}

public sealed class CtxTrigger(DbContextOptions options) : CtxA(options)
{
    protected override void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
    {
        base.Configure(modelBuilder, invoice);
        invoice.ToTable("Invoices", t => t.HasTrigger("trg_invoices"));
    }
}

public sealed class CtxView(DbContextOptions options) : CtxA(options)
{
    protected override void Configure(ModelBuilder modelBuilder, EntityTypeBuilder<Invoice> invoice)
    {
        base.Configure(modelBuilder, invoice);
        modelBuilder.Entity<Company>().ToView("CompanyView");
    }
}

public class Shape
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public string? Label { get; set; }
    public Guid? ChildId { get; set; }
    public Shape? Child { get; set; }
}

public sealed class Circle : Shape
{
    public int Size { get; set; }
}

public sealed class Square : Shape
{
    public int Size { get; set; }
}

/// <summary>TPH with sibling types that both declare <c>Size</c> (different columns).</summary>
public sealed class CtxShapes(DbContextOptions options) : DbContext(options)
{
    public DbSet<Shape> Shapes => Set<Shape>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shape>();
        modelBuilder.Entity<Circle>();
        modelBuilder.Entity<Square>();
    }
}
