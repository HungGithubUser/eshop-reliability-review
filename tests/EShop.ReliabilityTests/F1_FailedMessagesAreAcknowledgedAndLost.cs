// Written for this sample (not from eShop).
using EShop.ReliabilityTests.StandIns;
using Microsoft.Extensions.DependencyInjection;

namespace EShop.ReliabilityTests;

/// <summary>
/// F1. A message whose handler fails is acknowledged and removed from the queue.
/// Code: RabbitMQEventBus.OnMessageReceived, src/EventBusRabbitMQ/RabbitMQEventBus.cs:159-180.
/// </summary>
public class F1_FailedMessagesAreAcknowledgedAndLost
{
    private static readonly OrderStatusChangedToPaidIntegrationEvent PaidEvent =
        new(OrderId: 42, OrderStockItems: [new OrderStockItem(ProductId: 1, Units: 2)]);

    [Fact]
    public async Task F1_message_is_acked_and_lost_when_the_handler_fails()
    {
        // The handler fails the way any handler does when its database is briefly unavailable.
        var harness = new RabbitMQHarness((services, subscriptions) =>
        {
            services.AddKeyedTransient<IIntegrationEventHandler, HandlerWithDatabaseDown>(typeof(OrderStatusChangedToPaidIntegrationEvent));
            subscriptions.EventTypes[nameof(OrderStatusChangedToPaidIntegrationEvent)] = typeof(OrderStatusChangedToPaidIntegrationEvent);
        });

        await harness.DeliverAsync(nameof(OrderStatusChangedToPaidIntegrationEvent), RabbitMQHarness.Serialize(PaidEvent));

        // Expected: the message stays recoverable: nacked/rejected (to a dead-letter exchange or a retry queue), never acked.
        var calls = harness.ConsumerChannelCalls();
        Assert.DoesNotContain("BasicAckAsync", calls);
        Assert.Contains(calls, c => c is "BasicNackAsync" or "BasicRejectAsync");
    }

    [Fact]
    public async Task F1_poison_message_is_acked_and_dropped_without_a_trace_on_the_broker()
    {
        var harness = new RabbitMQHarness((services, subscriptions) =>
        {
            services.AddKeyedTransient<IIntegrationEventHandler, RecordingHandler>(typeof(OrderStatusChangedToPaidIntegrationEvent));
            subscriptions.EventTypes[nameof(OrderStatusChangedToPaidIntegrationEvent)] = typeof(OrderStatusChangedToPaidIntegrationEvent);
        });

        // A message that cannot be deserialized (e.g. from a publisher on a newer contract version).
        await harness.DeliverAsync(nameof(OrderStatusChangedToPaidIntegrationEvent), "{ \"OrderId\": \"not-a-number\" }");

        // Expected: parked in a dead-letter queue where someone can see and replay it.
        var calls = harness.ConsumerChannelCalls();
        Assert.DoesNotContain("BasicAckAsync", calls);
        Assert.Contains(calls, c => c is "BasicNackAsync" or "BasicRejectAsync");
    }

    [Fact]
    public async Task Control_successfully_handled_message_is_acked()
    {
        RecordingHandler.Handled.Clear();
        var harness = new RabbitMQHarness((services, subscriptions) =>
        {
            services.AddKeyedTransient<IIntegrationEventHandler, RecordingHandler>(typeof(OrderStatusChangedToPaidIntegrationEvent));
            subscriptions.EventTypes[nameof(OrderStatusChangedToPaidIntegrationEvent)] = typeof(OrderStatusChangedToPaidIntegrationEvent);
        });

        await harness.DeliverAsync(nameof(OrderStatusChangedToPaidIntegrationEvent), RabbitMQHarness.Serialize(PaidEvent));

        Assert.Single(RecordingHandler.Handled);
        Assert.Contains("BasicAckAsync", harness.ConsumerChannelCalls());
    }

    private sealed class HandlerWithDatabaseDown : IIntegrationEventHandler<OrderStatusChangedToPaidIntegrationEvent>
    {
        public Task Handle(OrderStatusChangedToPaidIntegrationEvent @event) =>
            throw new TimeoutException("Simulated: database did not respond within 30s");
    }

    private sealed class RecordingHandler : IIntegrationEventHandler<OrderStatusChangedToPaidIntegrationEvent>
    {
        public static List<Guid> Handled { get; } = [];

        public Task Handle(OrderStatusChangedToPaidIntegrationEvent @event)
        {
            Handled.Add(@event.Id);
            return Task.CompletedTask;
        }
    }
}
