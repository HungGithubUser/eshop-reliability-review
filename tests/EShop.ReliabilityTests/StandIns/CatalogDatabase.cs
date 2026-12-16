// Written for this sample (not from eShop).
using Microsoft.Data.Sqlite;

namespace EShop.ReliabilityTests.StandIns;

/// <summary>
/// An in-memory SQLite database that lives as long as this object. Each <see cref="NewContext"/> call
/// is a fresh CatalogContext on the same data, which is how a new request (or a restarted process)
/// would see the database.
/// </summary>
public sealed class CatalogDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public CatalogDatabase()
    {
        _connection.Open();
        using var ctx = NewContext();
        ctx.Database.EnsureCreated();
    }

    public CatalogContext NewContext() =>
        new(new DbContextOptionsBuilder<CatalogContext>().UseSqlite(_connection).Options);

    public void Dispose() => _connection.Dispose();
}

/// <summary>An IEventBus that records what was published and can be told to fail.</summary>
public sealed class FakeEventBus : IEventBus
{
    public List<IntegrationEvent> Published { get; } = [];
    public Exception? FailWith { get; set; }

    public Task PublishAsync(IntegrationEvent @event)
    {
        if (FailWith is not null) throw FailWith;
        Published.Add(@event);
        return Task.CompletedTask;
    }
}
