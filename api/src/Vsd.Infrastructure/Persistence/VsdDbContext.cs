using Microsoft.EntityFrameworkCore;
using Vsd.Domain.Services;

namespace Vsd.Infrastructure.Persistence;

public class VsdDbContext(DbContextOptions<VsdDbContext> options) : DbContext(options)
{
    public DbSet<ServiceRecord> Services => Set<ServiceRecord>();
    public DbSet<ServiceVersionRecord> ServiceVersions => Set<ServiceVersionRecord>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ServiceRecord>(e =>
        {
            e.ToTable("Services");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(100).IsRequired();
            e.Property(x => x.Code).HasMaxLength(50).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(200).IsRequired();
            e.Property(x => x.NameAr).HasMaxLength(200);
            e.HasMany(x => x.Versions).WithOne(v => v.Service!).HasForeignKey(v => v.ServiceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ServiceVersionRecord>(e =>
        {
            e.ToTable("ServiceVersions");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.ServiceId, x.Version }).IsUnique();
            e.Property(x => x.Version).HasMaxLength(20).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            // Unbounded text: TEXT on SQLite, nvarchar(max) on SQL Server.
            e.Property(x => x.DefinitionJson).IsRequired();
            e.Property(x => x.CreatedBy).HasMaxLength(200);
        });
    }
}
