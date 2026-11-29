using Microsoft.EntityFrameworkCore;
using SmartLightingIoT.Models;
namespace SmartLightingIoT.Persistence;
public sealed class LightingDb(DbContextOptions<LightingDb> options) : DbContext(options)
{
    public DbSet<LightingZone> Zones => Set<LightingZone>();
    public DbSet<ObservationRow> Observations => Set<ObservationRow>();
    public DbSet<DecisionRow> Decisions => Set<DecisionRow>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<AuditRow> Audit => Set<AuditRow>();
    public DbSet<ExperimentRow> Experiments => Set<ExperimentRow>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ObservationRow>().HasIndex(x => new { x.SensorId, x.EventId }).IsUnique();
        b.Entity<ObservationRow>().HasIndex(x => new { x.ZoneId, x.ReceivedAt });
        b.Entity<DecisionRow>().HasIndex(x => new { x.ZoneId, x.Timestamp });
    }
}
public sealed class ObservationRow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventId { get; set; } = "";
    public string SensorId { get; set; } = "";
    public string ZoneId { get; set; } = "";
    public long ReceivedAt { get; set; }
    public string Payload { get; set; } = "";
}
public sealed class DecisionRow
{
    public Guid Id { get; set; }
    public string ZoneId { get; set; } = "";
    public long Timestamp { get; set; }
    public string Payload { get; set; } = "";
}
public sealed class Device
{
    public string Id { get; set; } = "";
    public string ZoneId { get; set; } = "";
    public string Type { get; set; } = "";
}
public sealed class Account
{
    public string Id { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "User";
}
public sealed class AuditRow
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Actor { get; set; } = "system";
    public string Action { get; set; } = "";
}
public sealed class ExperimentRow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    public string Payload { get; set; } = "";
}
