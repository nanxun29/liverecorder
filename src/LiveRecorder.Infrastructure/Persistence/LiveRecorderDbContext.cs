using LiveRecorder.Application.Abstractions.Persistence;
using LiveRecorder.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class LiveRecorderDbContext : DbContext, IUnitOfWork
{
    public LiveRecorderDbContext(DbContextOptions<LiveRecorderDbContext> options)
        : base(options)
    {
    }

    public DbSet<LiveRoom> LiveRooms => Set<LiveRoom>();

    public DbSet<RecordSession> RecordSessions => Set<RecordSession>();

    public DbSet<RecordTask> RecordTasks => Set<RecordTask>();

    public DbSet<RecordResult> RecordResults => Set<RecordResult>();

    public DbSet<RecordUploadJob> RecordUploadJobs => Set<RecordUploadJob>();

    public DbSet<RecordCompletionDispatch> RecordCompletionDispatches => Set<RecordCompletionDispatch>();

    public DbSet<SystemLogEntry> SystemLogEntries => Set<SystemLogEntry>();

    public DbSet<CleanupOperation> CleanupOperations => Set<CleanupOperation>();

    public DbSet<OperationJob> OperationJobs => Set<OperationJob>();

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    public DbSet<UserAccount> UserAccounts => Set<UserAccount>();

    public DbSet<UserSession> UserSessions => Set<UserSession>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LiveRoom>(builder =>
        {
            builder.ToTable("LiveRooms");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Platform).HasConversion<int>();
            builder.Property(static x => x.AvailabilityStatus).HasConversion<int>();
            builder.HasIndex(static x => new { x.Platform, x.RoomId }).IsUnique();
            builder.Property(static x => x.SourceUrl).HasMaxLength(512);
            builder.Property(static x => x.NormalizedUrl).HasMaxLength(512);
            builder.Property(static x => x.RoomId).HasMaxLength(128);
            builder.Property(static x => x.Title).HasMaxLength(256);
            builder.Property(static x => x.AnchorName).HasMaxLength(128);
            builder.Property(static x => x.AnchorId).HasMaxLength(128);
            builder.Property(static x => x.AvatarUrl).HasMaxLength(512);
            builder.Property(static x => x.CoverUrl).HasMaxLength(512);
            builder.Property(static x => x.Remark).HasMaxLength(512);
            builder.Property(static x => x.Alias).HasMaxLength(128);
            builder.Property(static x => x.PreferredQualityOverride).HasMaxLength(64);
            builder.Property(static x => x.OutputFormatOverride).HasConversion<int?>();
            builder.Property(static x => x.SaveModeOverride).HasConversion<int?>();
            builder.Property(static x => x.RecordingTemplateOverride).HasConversion<int?>();
            builder.Property(static x => x.LastAutoStartDecisionCode).HasMaxLength(64);
            builder.Property(static x => x.LastAutoStartDecisionSummary).HasMaxLength(256);
            builder.Property(static x => x.LastAutoStartDecisionDetail).HasMaxLength(2048);
            builder.Property(static x => x.IsEnabled).HasDefaultValue(true);
            builder.Property(static x => x.HasSentLiveNotificationForCurrentSession).HasDefaultValue(false);
            builder.Property(static x => x.IsPinned).HasDefaultValue(false);
            builder.Property(static x => x.IsPriority).HasDefaultValue(false);
        });

        modelBuilder.Entity<RecordTask>(builder =>
        {
            builder.ToTable("RecordTasks");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Status).HasConversion<int>();
            builder.Property(static x => x.OutputFormat).HasConversion<int>();
            builder.Property(static x => x.PreferredQuality).HasMaxLength(64);
            builder.Property(static x => x.StreamUrl).HasMaxLength(2048);
            builder.Property(static x => x.OutputFilePath).HasMaxLength(2048);
            builder.Property(static x => x.ErrorMessage).HasMaxLength(2048);
            builder.Property(static x => x.IsHiddenArtifactSource).HasDefaultValue(false);
            builder.HasIndex(static x => x.MergedIntoRecordTaskId);
            builder.HasOne(static x => x.LiveRoom)
                .WithMany(static x => x.RecordTasks)
                .HasForeignKey(static x => x.LiveRoomId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasOne(static x => x.RecordSession)
                .WithMany(static x => x.RecordTasks)
                .HasForeignKey(static x => x.RecordSessionId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasIndex(static x => new { x.RecordSessionId, x.SegmentIndex }).IsUnique();
            builder.HasIndex(static x => x.Status);
            builder.HasIndex(static x => x.CreatedAt);
        });

        modelBuilder.Entity<RecordSession>(builder =>
        {
            builder.ToTable("RecordSessions");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Status).HasConversion<int>();
            builder.Property(static x => x.OutputFormat).HasConversion<int>();
            builder.Property(static x => x.SaveMode).HasConversion<int>();
            builder.Property(static x => x.PreferredQuality).HasMaxLength(64);
            builder.Property(static x => x.StreamUrl).HasMaxLength(2048);
            builder.Property(static x => x.OutputPathPattern).HasMaxLength(2048);
            builder.Property(static x => x.ErrorMessage).HasMaxLength(2048);
            builder.HasOne(static x => x.LiveRoom)
                .WithMany()
                .HasForeignKey(static x => x.LiveRoomId)
                .OnDelete(DeleteBehavior.Cascade);
            builder.HasIndex(static x => x.LiveRoomId)
                .IsUnique()
                .HasFilter("\"Status\" IN (0, 1, 2, 3)");
            builder.HasIndex(static x => x.CreatedAt);
            builder.HasIndex(static x => x.StartedAt);
            builder.HasIndex(static x => x.Status);
        });

        modelBuilder.Entity<RecordResult>(builder =>
        {
            builder.ToTable("RecordResults");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.FinalStatus).HasConversion<int>();
            builder.Property(static x => x.UploadStatus).HasConversion<int>();
            builder.Property(static x => x.FilePath).HasMaxLength(2048);
            builder.Property(static x => x.DanmakuFilePath).HasMaxLength(2048);
            builder.Property(static x => x.ErrorMessage).HasMaxLength(2048);
            builder.Property(static x => x.LastUploadProvider).HasMaxLength(32);
            builder.Property(static x => x.RemoteVideoPath).HasMaxLength(2048);
            builder.Property(static x => x.RemoteDanmakuPath).HasMaxLength(2048);
            builder.Property(static x => x.UploadErrorMessage).HasMaxLength(2048);
            builder.HasIndex(static x => x.RecordTaskId).IsUnique();
            builder.HasIndex(static x => x.UploadStatus);
            builder.HasIndex(static x => x.CreatedAt);
            builder.HasOne(static x => x.RecordTask)
                .WithOne(static x => x.Result)
                .HasForeignKey<RecordResult>(static x => x.RecordTaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecordUploadJob>(builder =>
        {
            builder.ToTable("RecordUploadJobs");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Status).HasConversion<int>();
            builder.Property(static x => x.CurrentArtifact).HasConversion<int>();
            builder.Property(static x => x.ProviderEndpoint).HasMaxLength(2048);
            builder.Property(static x => x.SourceVideoPath).HasMaxLength(2048);
            builder.Property(static x => x.TargetVideoPath).HasMaxLength(2048);
            builder.Property(static x => x.SourceDanmakuPath).HasMaxLength(2048);
            builder.Property(static x => x.TargetDanmakuPath).HasMaxLength(2048);
            builder.Property(static x => x.ExternalTaskId).HasMaxLength(128);
            builder.Property(static x => x.ExternalTaskType).HasMaxLength(32);
            builder.Property(static x => x.TransferTargetPath).HasMaxLength(2048);
            builder.Property(static x => x.PendingCleanupVideoPath).HasMaxLength(2048);
            builder.Property(static x => x.PendingCleanupDanmakuPath).HasMaxLength(2048);
            builder.Property(static x => x.CleanupErrorMessage).HasMaxLength(4096);
            builder.Property(static x => x.ErrorMessage).HasMaxLength(4096);
            builder.HasIndex(static x => x.RecordTaskId).IsUnique();
            builder.HasIndex(static x => new { x.Status, x.NextAttemptAt, x.RequestedAt });
            builder.HasOne(static x => x.RecordTask)
                .WithOne(static x => x.UploadJob)
                .HasForeignKey<RecordUploadJob>(static x => x.RecordTaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecordCompletionDispatch>(builder =>
        {
            builder.ToTable("RecordCompletionDispatches");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.LastError).HasMaxLength(4096);
            builder.HasIndex(static x => x.RecordTaskId).IsUnique();
            builder.HasIndex(static x => new { x.CompletedAt, x.NextAttemptAt, x.CreatedAt });
            builder.HasOne(static x => x.RecordTask)
                .WithOne()
                .HasForeignKey<RecordCompletionDispatch>(static x => x.RecordTaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<SystemLogEntry>(builder =>
        {
            builder.ToTable("SystemLogEntries");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Level).HasConversion<int>();
            builder.Property(static x => x.Category).HasMaxLength(128);
            builder.Property(static x => x.Message).HasMaxLength(512);
            builder.HasIndex(static x => x.CreatedAt);
            builder.HasIndex(static x => x.RecordSessionId);
            builder.HasIndex(static x => x.RecordTaskId);
            builder.HasIndex(static x => x.LiveRoomId);
            builder.HasIndex(static x => new { x.Level, x.CreatedAt });
            builder.HasIndex(static x => new { x.Category, x.Message, x.CreatedAt });
        });

        modelBuilder.Entity<CleanupOperation>(builder =>
        {
            builder.ToTable("CleanupOperations");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Kind).HasConversion<int>();
            builder.Property(static x => x.Status).HasConversion<int>();
            builder.Property(static x => x.FiltersJson).HasColumnType("text");
            builder.Property(static x => x.WarningsJson).HasColumnType("text");
            builder.Property(static x => x.ErrorMessage).HasColumnType("text");
            builder.HasIndex(static x => new { x.Status, x.CreatedAt });
        });

        modelBuilder.Entity<OperationJob>(builder =>
        {
            builder.ToTable("OperationJobs");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Status).HasConversion<int>();
            builder.Property(static x => x.Kind).HasMaxLength(64);
            builder.Property(static x => x.PayloadJson).HasColumnType("text");
            builder.Property(static x => x.ResultJson).HasColumnType("text");
            builder.Property(static x => x.WarningsJson).HasColumnType("text");
            builder.Property(static x => x.ErrorMessage).HasColumnType("text");
            builder.Property(static x => x.Message).HasMaxLength(512);
            builder.Property(static x => x.Stage).HasMaxLength(128);
            builder.Property(static x => x.ProgressUnit).HasMaxLength(16);
            builder.Property(static x => x.ConcurrencyKey).HasMaxLength(128);
            builder.HasIndex(static x => new { x.Status, x.CreatedAt });
            builder.HasIndex(static x => new { x.ConcurrencyKey, x.Status });
        });

        modelBuilder.Entity<AppSetting>(builder =>
        {
            builder.ToTable("AppSettings");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Key).HasMaxLength(128);
            builder.HasIndex(static x => x.Key).IsUnique();
        });

        modelBuilder.Entity<UserAccount>(builder =>
        {
            builder.ToTable("UserAccounts");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Username).HasMaxLength(64);
            builder.Property(static x => x.DisplayName).HasMaxLength(64);
            builder.Property(static x => x.PasswordHash).HasMaxLength(512);
            builder.Property(static x => x.Email).HasMaxLength(256);
            builder.Property(static x => x.ExternalProvider).HasMaxLength(64);
            builder.Property(static x => x.ExternalSubject).HasMaxLength(256);
            builder.Property(static x => x.ExternalIssuer).HasMaxLength(256);
            builder.HasIndex(static x => x.Username).IsUnique();
            builder.HasIndex(static x => x.Email);
            builder.HasIndex(static x => new { x.ExternalProvider, x.ExternalSubject });
        });

        modelBuilder.Entity<UserSession>(builder =>
        {
            builder.ToTable("UserSessions");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Token).HasMaxLength(128);
            builder.HasIndex(static x => x.Token).IsUnique();
            builder.HasOne(static x => x.UserAccount)
                .WithMany()
                .HasForeignKey(static x => x.UserAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApiKey>(builder =>
        {
            builder.ToTable("ApiKeys");
            builder.HasKey(static x => x.Id);
            builder.Property(static x => x.Name).HasMaxLength(128);
            builder.Property(static x => x.KeyPrefix).HasMaxLength(32);
            builder.Property(static x => x.KeyHash).HasMaxLength(64);
            builder.Property(static x => x.Scope).HasConversion<int>();
            builder.Property(static x => x.IsEnabled).HasDefaultValue(true);
            builder.Property(static x => x.LastUsedIp).HasMaxLength(64);
            builder.HasIndex(static x => x.KeyHash).IsUnique();
            builder.HasIndex(static x => x.UserAccountId);
            builder.HasOne(static x => x.UserAccount)
                .WithMany()
                .HasForeignKey(static x => x.UserAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureCompletionDispatchesAsync(cancellationToken);
        return await base.SaveChangesAsync(cancellationToken);
    }

    private async Task EnsureCompletionDispatchesAsync(CancellationToken cancellationToken)
    {
        var terminalTasks = ChangeTracker.Entries<RecordTask>()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .Select(static entry => entry.Entity)
            .Where(static task => task.Status is Domain.Enums.RecordTaskStatus.Completed or Domain.Enums.RecordTaskStatus.Stopped)
            .Where(static task => !task.IsHiddenArtifactSource)
            .ToArray();
        if (terminalTasks.Length == 0)
        {
            return;
        }

        var localResultsByTaskId = ChangeTracker.Entries<RecordResult>()
            .Select(static entry => entry.Entity)
            .GroupBy(static item => item.RecordTaskId)
            .ToDictionary(static g => g.Key, static g => g.First());
        var missingResultTaskIds = terminalTasks
            .Where(task => task.Result is null && !localResultsByTaskId.ContainsKey(task.Id))
            .Select(static task => task.Id)
            .Distinct()
            .ToArray();
        var dbResultsByTaskId = missingResultTaskIds.Length > 0
            ? await RecordResults
                .AsNoTracking()
                .Where(item => missingResultTaskIds.Contains(item.RecordTaskId))
                .ToDictionaryAsync(static item => item.RecordTaskId, cancellationToken)
            : new Dictionary<Guid, RecordResult>();

        var localDispatchTaskIds = RecordCompletionDispatches.Local
            .Select(static item => item.RecordTaskId)
            .ToHashSet();
        var candidateTaskIds = new List<Guid>();
        foreach (var task in terminalTasks)
        {
            if (localDispatchTaskIds.Contains(task.Id))
            {
                continue;
            }

            var result = task.Result
                ?? (localResultsByTaskId.TryGetValue(task.Id, out var localResult) ? localResult : null)
                ?? (dbResultsByTaskId.TryGetValue(task.Id, out var dbResult) ? dbResult : null);
            var path = result?.FilePath;
            if (string.IsNullOrWhiteSpace(path) ||
                result?.DurationSeconds is null or <= 0 ||
                (task.OutputFormat == Domain.Enums.RecordOutputFormat.Mp4 && !path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var absolutePath = Path.IsPathRooted(path) ? path : Path.GetFullPath(path, AppContext.BaseDirectory);
            if (!File.Exists(absolutePath) || new FileInfo(absolutePath).Length <= 0)
            {
                continue;
            }

            candidateTaskIds.Add(task.Id);
        }

        if (candidateTaskIds.Count == 0)
        {
            return;
        }

        var existingDispatchTaskIds = (await RecordCompletionDispatches
            .AsNoTracking()
            .Where(item => candidateTaskIds.Contains(item.RecordTaskId))
            .Select(static item => item.RecordTaskId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var now = DateTimeOffset.UtcNow;
        foreach (var taskId in candidateTaskIds.Distinct())
        {
            if (existingDispatchTaskIds.Contains(taskId) || localDispatchTaskIds.Contains(taskId))
            {
                continue;
            }

            await RecordCompletionDispatches.AddAsync(new RecordCompletionDispatch(taskId, now), cancellationToken);
            localDispatchTaskIds.Add(taskId);
        }
    }
}
