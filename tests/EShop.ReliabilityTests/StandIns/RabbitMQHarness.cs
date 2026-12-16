// Written for this sample (not from eShop).
using System.Reflection;
using System.Text;
using System.Text.Json;
using eShop.EventBusRabbitMQ;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EShop.ReliabilityTests.StandIns;

/// <summary>
/// Drives eShop's real RabbitMQEventBus without a broker. The RabbitMQ.Client IConnection and IChannel
/// interfaces are replaced by NSubstitute fakes, so each test can see exactly which broker calls
/// (ack, nack, channel options, event subscriptions) the event bus makes.
/// </summary>
public sealed class RabbitMQHarness
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    public IConnection Connection { get; } = Substitute.For<IConnection>();
    public IChannel ConsumerChannel { get; } = Substitute.For<IChannel>();
    public IChannel PublishChannel { get; } = Substitute.For<IChannel>();
    public CreateChannelOptions? PublishChannelOptions { get; private set; }
    public bool PublishChannelRequested { get; private set; }
    public RabbitMQEventBus Bus { get; }

    public RabbitMQHarness(Action<IServiceCollection, EventBusSubscriptionInfo> registerHandlers)
    {
        var services = new ServiceCollection();
        var subscriptions = new EventBusSubscriptionInfo();
        registerHandlers(services, subscriptions);

        Connection.IsOpen.Returns(true);
        Connection.CreateChannelAsync(Arg.Any<CreateChannelOptions?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                PublishChannelRequested = true;
                PublishChannelOptions = call.ArgAt<CreateChannelOptions?>(0);
                return Task.FromResult(PublishChannel);
            });

        Bus = new RabbitMQEventBus(
            NullLogger<RabbitMQEventBus>.Instance,
            services.BuildServiceProvider(),
            Options.Create(new EventBusOptions { SubscriptionClientName = "Catalog.API" }),
            Options.Create(subscriptions),
            new RabbitMQTelemetry());

        // StartAsync would set these two fields after connecting to a broker (RabbitMQEventBus.cs:235 and :246).
        typeof(RabbitMQEventBus).GetField("_rabbitMQConnection", Private)!.SetValue(Bus, Connection);
        typeof(RabbitMQEventBus).GetField("_consumerChannel", Private)!.SetValue(Bus, ConsumerChannel);
    }

    /// <summary>Delivers one message to RabbitMQEventBus.OnMessageReceived, as the RabbitMQ consumer would.</summary>
    public Task DeliverAsync(string routingKey, string body, ulong deliveryTag = 1, bool withHeaders = true)
    {
        var properties = new BasicProperties();
        if (withHeaders)
        {
            properties.Headers = new Dictionary<string, object?>();
        }

        var args = new BasicDeliverEventArgs(
            consumerTag: "ctag",
            deliveryTag: deliveryTag,
            redelivered: false,
            exchange: "eshop_event_bus",
            routingKey: routingKey,
            properties: properties,
            body: Encoding.UTF8.GetBytes(body));

        var onMessageReceived = typeof(RabbitMQEventBus).GetMethod("OnMessageReceived", Private)!;
        return (Task)onMessageReceived.Invoke(Bus, [this, args])!;
    }

    public static string Serialize(IntegrationEvent e) => JsonSerializer.Serialize(e, e.GetType());

    /// <summary>Names of the broker calls made on the consumer channel, e.g. "BasicAckAsync".</summary>
    public IReadOnlyList<string> ConsumerChannelCalls() =>
        ConsumerChannel.ReceivedCalls().Select(c => c.GetMethodInfo().Name).ToList();
}
