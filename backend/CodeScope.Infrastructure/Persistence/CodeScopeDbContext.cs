using CodeScope.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CodeScope.Infrastructure.Persistence;

public sealed class CodeScopeDbContext(DbContextOptions<CodeScopeDbContext> options) : DbContext(options)
{
    public DbSet<Workspace> Workspaces => Set<Workspace>();
    public DbSet<WorkspaceMember> WorkspaceMembers => Set<WorkspaceMember>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Artifact> Artifacts => Set<Artifact>();
    public DbSet<AnalysisRun> AnalysisRuns => Set<AnalysisRun>();
    public DbSet<AnalysisStage> AnalysisStages => Set<AnalysisStage>();
    public DbSet<AnalyzedAssembly> Assemblies => Set<AnalyzedAssembly>();
    public DbSet<AnalyzedType> Types => Set<AnalyzedType>();
    public DbSet<AnalyzedMember> Members => Set<AnalyzedMember>();
    public DbSet<DependencyRecord> Dependencies => Set<DependencyRecord>();
    public DbSet<Finding> Findings => Set<Finding>();
    public DbSet<MetricRecord> Metrics => Set<MetricRecord>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<UserAccount> Users => Set<UserAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Workspace>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(1000);
            b.Property(x => x.OwnerId).HasMaxLength(120);
        });

        modelBuilder.Entity<WorkspaceMember>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne(x => x.Workspace).WithMany(x => x.Members).HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Project>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(160).IsRequired();
            b.Property(x => x.Description).HasMaxLength(1000);
            b.Property(x => x.Tags).HasMaxLength(500);
            b.HasOne(x => x.Workspace).WithMany(x => x.Projects).HasForeignKey(x => x.WorkspaceId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Artifact>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.FileName).HasMaxLength(260).IsRequired();
            b.Property(x => x.Sha256Hash).HasMaxLength(64).IsRequired();
            b.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
            b.HasIndex(x => new { x.ProjectId, x.Sha256Hash });
            b.HasOne(x => x.Project).WithMany(x => x.Artifacts).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalysisRun>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.EngineProfile).HasMaxLength(64);
            b.Property(x => x.EngineVersion).HasMaxLength(32);
            b.HasIndex(x => x.State);
            b.HasOne(x => x.Project).WithMany(x => x.AnalysisRuns).HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Artifact).WithMany(x => x.AnalysisRuns).HasForeignKey(x => x.ArtifactId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AnalysisStage>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.StageKey).HasMaxLength(64).IsRequired();
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Stages).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalyzedAssembly>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(260).IsRequired();
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Assemblies).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalyzedType>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.FullName).HasMaxLength(512).IsRequired();
            b.HasIndex(x => new { x.AssemblyId, x.Namespace });
            b.HasOne(x => x.Assembly).WithMany(x => x.Types).HasForeignKey(x => x.AssemblyId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalyzedMember>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(260).IsRequired();
            b.HasOne(x => x.Type).WithMany(x => x.Members).HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DependencyRecord>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Dependencies).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Finding>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.RuleId).HasMaxLength(64).IsRequired();
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Findings).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MetricRecord>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(128).IsRequired();
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Metrics).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Report>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
            b.HasOne(x => x.AnalysisRun).WithMany(x => x.Reports).HasForeignKey(x => x.AnalysisRunId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AuditEvent>(b =>
        {
            b.HasKey(x => x.Id);
        });

        modelBuilder.Entity<UserAccount>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Username).HasMaxLength(80).IsRequired();
            b.HasIndex(x => x.Username).IsUnique();
        });

        // SQLite does not support ORDER BY on DateTimeOffset directly.
        // Convert DateTimeOffset properties to sortable binary/long values on SQLite only.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                var props = entityType.ClrType.GetProperties()
                    .Where(p => p.PropertyType == typeof(DateTimeOffset) || p.PropertyType == typeof(DateTimeOffset?));
                foreach (var prop in props)
                {
                    modelBuilder.Entity(entityType.ClrType)
                        .Property(prop.Name)
                        .HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
                }
            }
        }
    }
}
