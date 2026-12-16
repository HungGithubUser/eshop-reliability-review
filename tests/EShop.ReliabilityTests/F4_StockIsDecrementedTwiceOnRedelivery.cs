// Written for this sample (not from eShop).
using EShop.ReliabilityTests.StandIns;

namespace EShop.ReliabilityTests;

/// <summary>
/// F4. Catalog's OrderStatusChangedToPaid handler is not idempotent: the same message delivered twice
/// removes the stock twice.
/// Code: src/Catalog.API/IntegrationEvents/EventHandling/OrderStatusChangedToPaidIntegrationEventHandler.cs:8-21.
/// Runs eShop's real handler and CatalogItem on SQLite.
/// </summary>
public class F4_StockIsDecrementedTwiceOnRedelivery : IDisposable
{
    private readonly CatalogDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task F4_redelivered_paid_event_removes_stock_twice()
    {
        await using (var ctx = _db.NewContext())
        {
            ctx.CatalogItems.Add(new CatalogItem("Mug") { Id = 1, Price = 10m, AvailableStock = 10 });
            await ctx.SaveChangesAsync();
        }

        var paid = new OrderStatusChangedToPaidIntegrationEvent(OrderId: 42, OrderStockItems: [new OrderStockItem(ProductId: 1, Units: 2)]);

        // First delivery: handler commits (line 20), then the process dies before the ack
        // (RabbitMQEventBus.cs:180). RabbitMQ redelivers the unacked message to the next consumer.
        await HandleInNewScope(paid);
        await HandleInNewScope(paid);   // the redelivery: same message, same event Id

        await using var check = _db.NewContext();
        var stock = (await check.CatalogItems.SingleAsync(i => i.Id == 1)).AvailableStock;

        // Expected: one order of 2 units leaves 8 in stock, however often the message is delivered.
        Assert.Equal(8, stock);
    }

    private async Task HandleInNewScope(OrderStatusChangedToPaidIntegrationEvent e)
    {
        // RabbitMQEventBus creates a new DI scope (and so a new CatalogContext) per message (RabbitMQEventBus.cs:190).
        await using var ctx = _db.NewContext();
        var handler = new OrderStatusChangedToPaidIntegrationEventHandler(
            ctx, Microsoft.Extensions.Logging.Abstractions.NullLogger<OrderStatusChangedToPaidIntegrationEventHandler>.Instance);
        await handler.Handle(e);
    }
}
