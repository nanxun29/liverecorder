using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LiveRecorder.Infrastructure.Persistence;

public sealed class LiveRecorderDesignTimeDbContextFactory : IDesignTimeDbContextFactory<LiveRecorderDbContext>
{
    public LiveRecorderDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<LiveRecorderDbContext>();
        optionsBuilder.UseNpgsql(
            "Host=localhost;Port=5432;Database=live_recorder;Username=postgres;Password=postgres");

        return new LiveRecorderDbContext(optionsBuilder.Options);
    }
}
