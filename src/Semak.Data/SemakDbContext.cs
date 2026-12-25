using Microsoft.EntityFrameworkCore;
using Semak.Core;

namespace Semak.Data;

public class SemakDbContext : DbContext
{
    public SemakDbContext(DbContextOptions<SemakDbContext> options) : base(options)
    {
    }

    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Finding> Findings => Set<Finding>();
    public DbSet<FindingEvent> FindingEvents => Set<FindingEvent>();
    public DbSet<ExchangeRateRecord> ExchangeRates => Set<ExchangeRateRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Batch>(batch =>
        {
            batch.Property(b => b.FileName).HasMaxLength(260).IsRequired();
            batch.Property(b => b.UploadedBy).HasMaxLength(100).IsRequired();
            batch.Property(b => b.RawDocumentId).HasMaxLength(64);
            batch.Ignore(b => b.AttentionCount);
            batch.HasIndex(b => b.UploadedAtUtc);
        });

        modelBuilder.Entity<Invoice>(invoice =>
        {
            invoice.Property(i => i.InvoiceNumber).HasMaxLength(50).IsRequired();
            invoice.Property(i => i.TypeCode).HasMaxLength(10).IsRequired();
            invoice.Property(i => i.SupplierTin).HasMaxLength(30).IsRequired();
            invoice.Property(i => i.SupplierName).HasMaxLength(300).IsRequired();
            invoice.Property(i => i.SupplierMsic).HasMaxLength(10);
            invoice.Property(i => i.SupplierState).HasMaxLength(50);
            invoice.Property(i => i.BuyerTin).HasMaxLength(30).IsRequired();
            invoice.Property(i => i.BuyerName).HasMaxLength(300).IsRequired();
            invoice.Property(i => i.Currency).HasMaxLength(10).IsRequired();
            invoice.Property(i => i.OriginalInvoiceRef).HasMaxLength(100);
            invoice.Property(i => i.ExchangeRate).HasPrecision(18, 6);
            invoice.Property(i => i.TotalExcludingTax).HasPrecision(18, 2);
            invoice.Property(i => i.TotalTax).HasPrecision(18, 2);
            invoice.Property(i => i.TotalIncludingTax).HasPrecision(18, 2);
            invoice.HasOne(i => i.Batch).WithMany(b => b.Invoices).HasForeignKey(i => i.BatchId).OnDelete(DeleteBehavior.Cascade);
            invoice.HasMany(i => i.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
            invoice.HasIndex(i => new { i.BatchId, i.Sequence });
            invoice.HasIndex(i => i.InvoiceNumber);
        });

        modelBuilder.Entity<InvoiceLine>(line =>
        {
            line.Property(l => l.Classification).HasMaxLength(10).IsRequired();
            line.Property(l => l.Description).HasMaxLength(300).IsRequired();
            line.Property(l => l.TaxType).HasMaxLength(10).IsRequired();
            line.Property(l => l.TaxExemptionReason).HasMaxLength(300);
            line.Property(l => l.Quantity).HasPrecision(18, 4);
            line.Property(l => l.UnitPrice).HasPrecision(18, 4);
            line.Property(l => l.Subtotal).HasPrecision(18, 2);
            line.Property(l => l.TaxRate).HasPrecision(9, 4);
            line.Property(l => l.TaxAmount).HasPrecision(18, 2);
        });

        modelBuilder.Entity<Finding>(finding =>
        {
            finding.Property(f => f.RuleCode).HasMaxLength(20).IsRequired();
            finding.Property(f => f.Message).HasMaxLength(600).IsRequired();
            finding.Property(f => f.Field).HasMaxLength(50);
            finding.Property(f => f.ActualValue).HasMaxLength(300);
            finding.Property(f => f.ExpectedValue).HasMaxLength(300);
            finding.Ignore(f => f.Reference);
            finding.HasOne(f => f.Batch).WithMany(b => b.Findings).HasForeignKey(f => f.BatchId).OnDelete(DeleteBehavior.Cascade);
            // SQL Server refuses two cascade paths from Batch to Finding, so this one does nothing on delete.
            finding.HasOne(f => f.Invoice).WithMany().HasForeignKey(f => f.InvoiceId).OnDelete(DeleteBehavior.NoAction);
            finding.HasMany(f => f.Events).WithOne().HasForeignKey(e => e.FindingId).OnDelete(DeleteBehavior.Cascade);
            finding.HasIndex(f => new { f.BatchId, f.RuleCode });
            finding.HasIndex(f => f.Status);
        });

        modelBuilder.Entity<FindingEvent>(change =>
        {
            change.Property(e => e.Actor).HasMaxLength(100).IsRequired();
            change.Property(e => e.Note).HasMaxLength(1000);
        });

        modelBuilder.Entity<ExchangeRateRecord>(rate =>
        {
            rate.Property(r => r.Currency).HasMaxLength(10).IsRequired();
            rate.Property(r => r.RinggitPerUnit).HasPrecision(18, 8);
            rate.HasIndex(r => new { r.Currency, r.RateDate }).IsUnique();
        });
    }
}
