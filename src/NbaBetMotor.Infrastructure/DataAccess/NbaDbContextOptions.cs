using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace NbaBetMotor.Infrastructure.DataAccess;

public static class NbaDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, NpgsqlDataSource dataSource)
    {
        options.UseNpgsql(dataSource, postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        AddDomainMappings(options);
    }

    public static void AddDomainMappings(DbContextOptionsBuilder options) =>
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new DomainMappingExtension());

    private sealed class DomainMappingExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => new ExtensionInfo(this);
        public void ApplyServices(IServiceCollection services) =>
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IRelationalTypeMappingSourcePlugin, DomainTypeMappings>());
        public void Validate(IDbContextOptions options) { }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;
            public override string LogFragment => "NbaDomains ";
            public override int GetServiceProviderHashCode() => 0;
            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;
            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Nba:Domains"] = "1";
        }
    }

    // PostgreSQL domains retain their constraints while EF uses the underlying CLR types.
    private sealed class DomainTypeMappings : IRelationalTypeMappingSourcePlugin
    {
        public RelationalTypeMapping? FindMapping(in RelationalTypeMappingInfo mappingInfo) => mappingInfo.StoreTypeName switch
        {
            "nba.stat_count" => new IntTypeMapping("nba.stat_count", DbType.Int32),
            "nba.stat_ratio" => new DecimalTypeMapping("nba.stat_ratio", DbType.Decimal),
            "nba.nonnegative_numeric" => new DecimalTypeMapping("nba.nonnegative_numeric", DbType.Decimal),
            _ => null
        };
    }
}
