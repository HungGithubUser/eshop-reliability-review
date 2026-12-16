// Written for this sample (not from eShop).
// A minimal stand-in for eShop's Catalog.API CatalogContext (src/Catalog.API/Infrastructure/CatalogContext.cs),
// so the copied Catalog files compile unchanged. It keeps the two things the copied code uses:
// the CatalogItems set and the IntegrationEventLog table (modelBuilder.UseIntegrationEventLogs()).
// It runs on SQLite instead of PostgreSQL so the tests need no Docker.
using eShop.Catalog.API.Model;
using eShop.IntegrationEventLogEF;
using Microsoft.EntityFrameworkCore;

namespace eShop.Catalog.API.Infrastructure;

public class CatalogContext(DbContextOptions<CatalogContext> options) : DbContext(options)
{
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<CatalogItem>(b =>
        {
            b.Ignore(i => i.Embedding);      // pgvector column, PostgreSQL only
            b.Ignore(i => i.CatalogBrand);
            b.Ignore(i => i.CatalogType);
        });
        builder.UseIntegrationEventLogs();
    }
}
