using Microsoft.EntityFrameworkCore;
using Vsd.Domain.Services;
using Vsd.Infrastructure.Audit;
using Vsd.Infrastructure.Deployment;

namespace Vsd.Infrastructure.Persistence;

/// <summary>
/// Designer database. Provider-neutral model: strings with max lengths, Guids, bools, ints/longs and
/// DateTimeOffset (never ordered on in queries; ordering uses Seq columns).
/// </summary>
public class VsdDbContext(DbContextOptions<VsdDbContext> options) : DbContext(options)
{
    public DbSet<ServiceRecord> Services => Set<ServiceRecord>();
    public DbSet<ServiceVersionRecord> ServiceVersions => Set<ServiceVersionRecord>();
    public DbSet<DeploymentEnvironmentRecord> Environments => Set<DeploymentEnvironmentRecord>();
    public DbSet<DeploymentJobRecord> DeploymentJobs => Set<DeploymentJobRecord>();
    public DbSet<DeploymentLogRecord> DeploymentLogs => Set<DeploymentLogRecord>();
    public DbSet<SimulatedComponentRecord> SimulatedComponents => Set<SimulatedComponentRecord>();
    public DbSet<AuditRecord> Audit => Set<AuditRecord>();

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

        b.Entity<DeploymentEnvironmentRecord>(e =>
        {
            e.ToTable("DeploymentEnvironments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Key).HasMaxLength(50).IsRequired();
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(20).IsRequired();
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Connection).HasMaxLength(100);
        });

        b.Entity<DeploymentJobRecord>(e =>
        {
            e.ToTable("DeploymentJobs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.ServiceKey, x.EnvironmentKey });
            e.HasIndex(x => x.Seq);
            e.Property(x => x.ServiceKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.Version).HasMaxLength(20).IsRequired();
            e.Property(x => x.EnvironmentKey).HasMaxLength(50).IsRequired();
            e.Property(x => x.Type).HasMaxLength(20).IsRequired();
            e.Property(x => x.Status).HasMaxLength(20).IsRequired();
            e.Property(x => x.RequestedBy).HasMaxLength(200);
            e.Property(x => x.PlanFingerprint).HasMaxLength(64);
            e.Property(x => x.Error).HasMaxLength(4000);
            e.HasMany(x => x.Logs).WithOne().HasForeignKey(l => l.JobId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DeploymentLogRecord>(e =>
        {
            e.ToTable("DeploymentLogs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.JobId, x.Seq });
            e.Property(x => x.Level).HasMaxLength(20).IsRequired();
            e.Property(x => x.Message).HasMaxLength(4000).IsRequired();
        });

        b.Entity<SimulatedComponentRecord>(e =>
        {
            e.ToTable("SimulatedComponents");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.EnvironmentKey, x.ComponentId }).IsUnique();
            e.Property(x => x.EnvironmentKey).HasMaxLength(50).IsRequired();
            e.Property(x => x.ComponentId).HasMaxLength(450).IsRequired();
            e.Property(x => x.Kind).HasMaxLength(50).IsRequired();
            e.Property(x => x.Key).HasMaxLength(400).IsRequired();
            e.Property(x => x.SpecJson).IsRequired();
        });

        b.Entity<AuditRecord>(e =>
        {
            e.ToTable("AuditTrail");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.ServiceKey, x.Seq });
            e.Property(x => x.Actor).HasMaxLength(200).IsRequired();
            e.Property(x => x.ServiceKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.Version).HasMaxLength(20);
            e.Property(x => x.Action).HasMaxLength(50).IsRequired();
            e.Property(x => x.Details).HasMaxLength(4000);
        });
    }
}
