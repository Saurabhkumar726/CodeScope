using CodeScope.Application.Abstractions;
using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using CodeScope.Infrastructure.Persistence;
using CodeScope.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CodeScope.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCodeScopeInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<SafeIntakeOptions>(configuration.GetSection(SafeIntakeOptions.SectionName));

        var provider = configuration["Database:Provider"] ?? "Sqlite";
        var connectionString = configuration.GetConnectionString("CodeScope");

        services.AddDbContext<CodeScopeDbContext>(options =>
        {
            if (provider.Equals("PostgreSQL", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("Npgsql", StringComparison.OrdinalIgnoreCase))
            {
                options.UseNpgsql(connectionString ?? "Host=localhost;Database=codescope;Username=codescope;Password=codescope");
            }
            else
            {
                var dbPath = connectionString ?? "Data Source=data/codescope.db";
                if (dbPath.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
                {
                    var file = dbPath["Data Source=".Length..].Trim();
                    var dir = Path.GetDirectoryName(Path.GetFullPath(file));
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                }
                options.UseSqlite(dbPath);
            }
        });

        services.AddScoped<ICodeScopeRepository, CodeScopeRepository>();
        services.AddSingleton<IArtifactStorage, LocalArtifactStorage>();
        services.AddSingleton<IArtifactIntakeService, ArtifactIntakeService>();
        services.AddSingleton<IReportGenerator, ReportGenerator>();

        return services;
    }
}
