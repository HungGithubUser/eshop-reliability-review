// Written for this sample (not from eShop).
using EShop.ReliabilityTests.StandIns;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EShop.ReliabilityTests;

/// <summary>
/// F3. PublishAsync returns (and the outbox marks the event Published) without the broker having confirmed it.
/// Code: src/EventBusRabbitMQ/RabbitMQEventBus.cs:40 (channel created without publisher confirms)
/// and :97-102 (mandatory: true, but no BasicReturn handler).
/// </summary>
public class F3_PublishIsNotConfirmedByTheBroker
{
    private static readonly ProductPriceChangedIntegrationEvent Evt = new(1, 12m, 10m);

    [Fact]
    public async Task F3_publish_channel_has_no_publisher_confirms()
    {
        var harness = new RabbitMQHarness((_, _) => { });

        await harness.Bus.PublishAsync(Evt);

        Assert.True(harness.PublishChannelRequested);
        // Expected: confirms on, with tracking, so BasicPublishAsync only completes once the broker
        // has taken responsibility for the message (and throws if it nacks).
        Assert.True(harness.PublishChannelOptions is not null, "the publish channel is created without CreateChannelOptions, so publisher confirmations are off (RabbitMQ.Client default)");
        Assert.True(harness.PublishChannelOptions!.PublisherConfirmationsEnabled, "publisher confirmations are not enabled");
        Assert.True(harness.PublishChannelOptions!.PublisherConfirmationTrackingEnabled, "publisher confirmation tracking is not enabled");
    }

    [Fact]
    public async Task F3_unroutable_event_is_returned_by_the_broker_but_nobody_listens()
    {
        var harness = new RabbitMQHarness((_, _) => { });

        await harness.Bus.PublishAsync(Evt);

        // The publish uses mandatory: true (RabbitMQEventBus.cs:100), so the broker sends an unroutable
        // message back as basic.return. Expected: a handler for it, or tracking, which makes the publish throw.
        var returnIsHandled = harness.PublishChannelOptions?.PublisherConfirmationTrackingEnabled == true
            || harness.PublishChannel.ReceivedCalls().Any(c => c.GetMethodInfo().Name == "add_BasicReturnAsync");
        Assert.True(returnIsHandled, "no handler is attached to BasicReturnAsync on the publish channel");
    }
}
