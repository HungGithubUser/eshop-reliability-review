// Written for this sample (not from eShop).
using EShop.ReliabilityTests.StandIns;

namespace EShop.ReliabilityTests;

/// <summary>
/// F2. The integration event log (outbox) stores events atomically with the business change,
/// but nothing ever re-sends an event whose first publish attempt did not complete.
/// Code: src/IntegrationEventLogEF/Services/IntegrationEventLogService.cs:19-32 (the only "pending" query),
/// src/Catalog.API/IntegrationEvents/CatalogIntegrationEventService.cs:11-26,
/// src/Ordering.API/Application/IntegrationEvents/OrderingIntegrationEventService.cs:13-34.
/// Runs eShop's real CatalogIntegrationEventService and IntegrationEventLogService on SQLite.
/// </summary>
public class F2_OutboxNeverRetriesUnpublishedEvents : IDisposable
{
    private readonly CatalogDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task F2_event_that_failed_to_publish_is_never_picked_up_again()
    {
        var evt = new ProductPriceChangedIntegrationEvent(ProductId: 1, NewPrice: 12m, OldPrice: 10m);
        var bus = new FakeEventBus { FailWith = new IOException("Simulated: broker connection reset") };

        // Request: save price change + event atomically, then publish (CatalogApi.cs:402-405).
        Guid transactionId;
        await using (var ctx = _db.NewContext())
        {
            ctx.CatalogItems.Add(new CatalogItem("Mug") { Id = 1, Price = 12m, AvailableStock = 5 });
            var log = new IntegrationEventLogService<CatalogContext>(ctx);
            var service = new CatalogIntegrationEventService(Logger<CatalogIntegrationEventService>(), bus, ctx, log);

            await service.SaveEventAndCatalogContextChangesAsync(evt);
            transactionId = ctx.Set<IntegrationEventLogEntry>().AsNoTracking().Single().TransactionId;

            await service.PublishThroughEventBusAsync(evt);   // broker fails; the error is caught and logged
        }

        Assert.Empty(bus.Published);
        Assert.Equal(EventStateEnum.PublishedFailed, StateOf(evt.Id));   // the event is safely stored...

        // ...the broker comes back. The code base's only query for events still to publish:
        bus.FailWith = null;
        await using (var ctx = _db.NewContext())
        {
            var log = new IntegrationEventLogService<CatalogContext>(ctx);
            var pending = await log.RetrieveEventLogsPendingToPublishAsync(transactionId);

            // Expected: a failed event is still "pending" so a retry can send it.
            Assert.Contains(pending, e => e.EventId == evt.Id);
        }
    }

    [Fact]
    public async Task F2_event_left_in_progress_by_a_crash_is_never_picked_up_again()
    {
        var evt = new ProductPriceChangedIntegrationEvent(ProductId: 1, NewPrice: 12m, OldPrice: 10m);
        var bus = new FakeEventBus();

        Guid transactionId;
        await using (var ctx = _db.NewContext())
        {
            ctx.CatalogItems.Add(new CatalogItem("Mug") { Id = 1, Price = 12m, AvailableStock = 5 });
            var log = new IntegrationEventLogService<CatalogContext>(ctx);
            var service = new CatalogIntegrationEventService(Logger<CatalogIntegrationEventService>(), bus, ctx, log);
            await service.SaveEventAndCatalogContextChangesAsync(evt);
            transactionId = ctx.Set<IntegrationEventLogEntry>().AsNoTracking().Single().TransactionId;

            // First line of PublishThroughEventBusAsync (CatalogIntegrationEventService.cs:17) runs,
            // then the process is killed (deploy, OOM, node drain) before the publish on line 18.
            await log.MarkEventAsInProgressAsync(evt.Id);
        }

        Assert.Equal(EventStateEnum.InProgress, StateOf(evt.Id));

        await using (var ctx = _db.NewContext())   // the restarted process
        {
            var log = new IntegrationEventLogService<CatalogContext>(ctx);
            var pending = await log.RetrieveEventLogsPendingToPublishAsync(transactionId);

            // Expected: an event that was never confirmed as sent is still pending after a restart.
            Assert.Contains(pending, e => e.EventId == evt.Id);
        }
    }

    [Fact]
    public async Task Control_event_saved_with_the_transaction_is_pending_until_published()
    {
        var evt = new ProductPriceChangedIntegrationEvent(ProductId: 1, NewPrice: 12m, OldPrice: 10m);
        var bus = new FakeEventBus();

        await using var ctx = _db.NewContext();
        ctx.CatalogItems.Add(new CatalogItem("Mug") { Id = 1, Price = 12m, AvailableStock = 5 });
        var log = new IntegrationEventLogService<CatalogContext>(ctx);
        var service = new CatalogIntegrationEventService(Logger<CatalogIntegrationEventService>(), bus, ctx, log);

        await service.SaveEventAndCatalogContextChangesAsync(evt);
        var transactionId = ctx.Set<IntegrationEventLogEntry>().AsNoTracking().Single().TransactionId;

        // The business row and the event row were committed together.
        Assert.Equal(1, _db.NewContext().CatalogItems.Count());
        var pending = await log.RetrieveEventLogsPendingToPublishAsync(transactionId);
        Assert.Contains(pending, e => e.EventId == evt.Id);

        await service.PublishThroughEventBusAsync(evt);
        Assert.Single(bus.Published);
        Assert.Equal(EventStateEnum.Published, StateOf(evt.Id));
    }

    private EventStateEnum StateOf(Guid eventId)
    {
        using var ctx = _db.NewContext();
        return ctx.Set<IntegrationEventLogEntry>().AsNoTracking().Single(e => e.EventId == eventId).State;
    }

    private static ILogger<T> Logger<T>() => Microsoft.Extensions.Logging.Abstractions.NullLogger<T>.Instance;
}
