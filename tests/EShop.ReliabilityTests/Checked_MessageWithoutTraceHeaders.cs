// Written for this sample (not from eShop).
using EShop.ReliabilityTests.StandIns;
using Microsoft.Extensions.DependencyInjection;

namespace EShop.ReliabilityTests;

/// <summary>
/// Suspicion checked: ExtractTraceContextFromBasicProperties (RabbitMQEventBus.cs:134-142) calls
/// props.Headers.TryGetValue without a null check, outside the try block. A message published without
/// headers could then throw before the ack and stay unacknowledged.
/// This test runs with the OpenTelemetry SDK's default propagator (trace context + baggage), as eShop does.
/// </summary>
public class Checked_MessageWithoutTraceHeaders
{
    [Fact]
    public async Task Message_without_headers_is_still_processed_and_acked()
    {
        _ = OpenTelemetry.Sdk.SuppressInstrumentation;   // runs the SDK's static setup, which installs the default propagator
        Assert.NotEqual("NoopTextMapPropagator", OpenTelemetry.Context.Propagation.Propagators.DefaultTextMapPropagator.GetType().Name);

        var handled = 0;
        var harness = new RabbitMQHarness((services, subscriptions) =>
        {
            services.AddKeyedSingleton<IIntegrationEventHandler>(typeof(ProductPriceChangedIntegrationEvent),
                new CountingHandler(() => handled++));
            subscriptions.EventTypes[nameof(ProductPriceChangedIntegrationEvent)] = typeof(ProductPriceChangedIntegrationEvent);
        });

        var ex = await Record.ExceptionAsync(() => harness.DeliverAsync(
            nameof(ProductPriceChangedIntegrationEvent),
            RabbitMQHarness.Serialize(new ProductPriceChangedIntegrationEvent(1, 12m, 10m)),
            withHeaders: false));

        Assert.Null(ex);
        Assert.Equal(1, handled);
        Assert.Contains("BasicAckAsync", harness.ConsumerChannelCalls());
    }

    private sealed class CountingHandler(Action onHandle) : IIntegrationEventHandler<ProductPriceChangedIntegrationEvent>
    {
        public Task Handle(ProductPriceChangedIntegrationEvent @event)
        {
            onHandle();
            return Task.CompletedTask;
        }
    }
}
