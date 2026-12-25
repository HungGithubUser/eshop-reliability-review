# Message-processing reliability review: dotnet/eShop (sample)

**System reviewed:** [dotnet/eShop](https://github.com/dotnet/eShop) at commit `f75cb1d` (2026-11-30), .NET 11, RabbitMQ, PostgreSQL.
**Scope:** the messaging path. `src/EventBus`, `src/EventBusRabbitMQ`, `src/IntegrationEventLogEF`, and the integration-event publish and handle code in Ordering.API, OrderProcessor, PaymentProcessor, Basket.API and Catalog.API.
**Method:** code reading against the ways messages get lost, duplicated, reordered or stuck; then one failing test per finding, run against eShop's own classes (copied unchanged) with fakes and in-memory SQLite, so the proof runs with `dotnet test` and no Docker.

> **About this sample.** eShop is Microsoft's reference application. It shows how the pieces of a .NET microservice system fit together; it is not meant to be run as a shop, and its authors say so in the code. One gap below (F1) is acknowledged in eShop's own comments, and this report credits it there. This sample shows the review method on public code. It is not a criticism of the eShop team.

## 1. Summary

The foundations are good. Business changes and their outgoing events are saved in one database transaction, messages are published as persistent, consumer queues are durable, and the consumer uses manual acknowledgement. Almost all order status changes are guarded, so late or repeated status events are ignored (section 3 names the exception).

The risks are in what happens **after** something fails: a failed handler throws the message away, an event whose publish failed is never sent again, and "published" does not mean the broker has the message. One handler also changes stock twice if its message is delivered twice.

| # | Finding | Severity | Business impact in plain words | Proof test (red = bug present) | Suggested fix | Effort |
|---|---|---|---|---|---|---|
| F1 | A message whose handler fails is acknowledged and deleted | High | A database blip during a handler loses that step for good. Example: an order is paid but never marked paid, and stock is never reduced. Nobody is told; the broker shows nothing. | `F1_message_is_acked_and_lost_when_the_handler_fails`, `F1_poison_message_is_acked_and_dropped_without_a_trace_on_the_broker` | Nack failed messages to a dead-letter exchange, with a delayed retry queue for transient errors | about 8 h |
| F2 | The outbox never re-sends an event whose first publish did not complete | High | If RabbitMQ is unreachable for a moment, or the service restarts at the wrong time, the event stays in the database and is never sent. Orders stop in "awaiting validation"; webhook subscribers never hear about price changes. | `F2_event_that_failed_to_publish_is_never_picked_up_again`, `F2_event_left_in_progress_by_a_crash_is_never_picked_up_again` | A background relay that publishes every unsent event by state and age, not by transaction id | about 8 h |
| F3 | "Published" is recorded before the broker confirms it has the message | Medium | An event can be marked as sent and still be lost: during a broker restart, or when no queue is bound yet for it. The outbox then reports success for something nobody received. | `F3_publish_channel_has_no_publisher_confirms`, `F3_unroutable_event_is_returned_by_the_broker_but_nobody_listens` | Turn on publisher confirms with tracking, which also reports unroutable events | 2–4 h |
| F4 | A redelivered "order paid" message reduces stock twice | Medium | If Catalog restarts between saving and acknowledging, the order's items are taken out of stock twice. Products show as sold out while they are still on the shelf. | `F4_redelivered_paid_event_removes_stock_twice` | Record processed event ids per handler in the same transaction as the stock change | 2–4 h |

**Recommendation:** fix F1 and F2 first, together: F2's relay will re-send events, so consumers must survive duplicates, which is F4 (and the same check for any other non-idempotent handler). F3 is small and can go in the same change as F2. Total for F1–F4: about 24 h, including tests.

**Test run** (actual output in [`test-output.txt`](test-output.txt)): 10 tests, **7 fail as intended** (one or two per finding), 3 pass (two controls that show the test setup is sound, and one suspicion that turned out to be handled; see section 3).

## 2. Findings

### F1. A message whose handler fails is acknowledged and deleted — High

**Where:** `src/EventBusRabbitMQ/RabbitMQEventBus.cs:159-180` (`OnMessageReceived`), queue declared without dead-letter arguments at `:258-263`.

**What happens.** The consumer runs the handlers inside a `try`. If a handler throws, or the message cannot be deserialized, the `catch` logs a warning (`:170-175`). Then, outside the `try`, the message is acknowledged in every case (`:180`), and RabbitMQ deletes it. The queue has no dead-letter exchange (`arguments: null`, `:263`), so there is no copy anywhere.

eShop says this itself, right above the ack:

```csharp
// Even on exception we take the message off the queue.
// in a REAL WORLD app this should be handled with a Dead Letter Exchange (DLX).
```

Credit to the authors for flagging it. This review adds what it costs in this system. Every handler in scope is affected. Examples:

- Ordering's `OrderPaymentSucceededIntegrationEventHandler` fails because the database stays unavailable for longer than EF Core's retries last: the order stays in `StockConfirmed` forever. Catalog never gets `OrderStatusChangedToPaid`, so stock is never reduced.
- PaymentProcessor's handler publishes directly (`OrderStatusChangedToStockConfirmedIntegrationEventHandler.cs:32`). If that publish throws, the payment result is lost and the order waits forever.
- A message from a publisher on a newer contract version that fails to deserialize is dropped. Nobody can see it or replay it.

The only trace is a warning in one service's log. Nothing on the broker side (queue depth, dead-letter count) shows that anything went wrong.

**How the test proves it.** `F1_FailedMessagesAreAcknowledgedAndLost` builds eShop's real `RabbitMQEventBus` with fake RabbitMQ `IConnection`/`IChannel` objects (NSubstitute) and delivers one message to `OnMessageReceived`:

- with a handler that throws `TimeoutException` (database down): the channel receives `BasicAckAsync`; no nack or reject. **Fails.**
- with a body that cannot be deserialized: same result. **Fails.**
- Control: a handler that succeeds gets the message acked. **Passes.**

**Fix sketch.**

1. Declare each service queue with `x-dead-letter-exchange` pointing to a `<queue>.dlx` exchange and a parking queue.
2. In `OnMessageReceived`: ack only on success. On a transient failure, republish to a retry queue with a TTL (for example 10 s, 1 min, 10 min, counted in a header), then ack the original. On a permanent failure (deserialization, validation), or after the last retry, `BasicNackAsync(requeue: false)` so it lands in the parking queue.
3. Alert on parking-queue depth, and give operators a small replay command.

RabbitMQ refuses to redeclare an existing queue with other arguments. For queues that already exist, set the dead-letter exchange with a policy, or create new queues and move over.

With retries in place, handlers will see the same message more than once. That makes F4 a prerequisite.

---

### F2. The outbox never re-sends an event whose first publish did not complete — High

**Where:** `src/IntegrationEventLogEF/Services/IntegrationEventLogService.cs:19-32` (the only "pending" query, filter on `:22`); callers `src/Catalog.API/IntegrationEvents/CatalogIntegrationEventService.cs:11-26` and `src/Ordering.API/Application/IntegrationEvents/OrderingIntegrationEventService.cs:13-34`.

**What is already right.** The event row is written in the same transaction as the business change: `CatalogIntegrationEventService.cs:34-39` uses `ResilientTransaction`, and Ordering saves events inside the transaction opened by `TransactionBehavior`. A change is never committed without its event. This is the hard half of an outbox, and eShop has it.

**What is missing is the other half: a relay.** Events are published once, inline, right after the commit (`TransactionBehavior.cs:47` commit, `:52` publish; `CatalogApi.cs:402` save, `:405` publish). If that one attempt does not finish, nothing tries again:

- **Broker unreachable or publish throws.** The `catch` marks the event `PublishedFailed` (`CatalogIntegrationEventService.cs:21-25`, `OrderingIntegrationEventService.cs:27-32`). Nothing in the code base reads `PublishedFailed` again. The only query, `RetrieveEventLogsPendingToPublishAsync`, selects `State == NotPublished` only.
- **Process killed between "in progress" and "published"** (deploy, out of memory, node drain). The row stays `InProgress` forever, for the same reason.
- **Process killed between commit and publish.** The row stays `NotPublished`, but the query is also filtered by `TransactionId` (`:22`). Only the request that wrote the row knows that id, and the request died with the process. There is no hosted service that publishes leftover events: the only hosted services in scope are the RabbitMQ consumer itself and OrderProcessor's grace-period loop.

`RabbitMQEventBus.PublishAsync` wraps the publish in a retry for `BrokerUnreachableException` and `SocketException` (`RabbitMQEventBus.cs:302-320`), but calls it with Polly's synchronous `Execute` (`:57`). That returns the unfinished task, so a failed publish is not retried. `ExecuteAsync` would fix that; it would still not survive a restart. (Corrected on 23 December 2026: an earlier version of this report said that these retries work.)

**Business impact.** When Ordering's `OrderStatusChangedToAwaitingValidation` event is lost, Catalog never checks stock and the order stays in "awaiting validation". When Catalog's `ProductPriceChanged` event is lost, Webhooks.API never notifies subscribers of the new price. In both cases the event is still in the database, so it can be recovered, but only by hand, and only if someone notices.

**How the test proves it.** `F2_OutboxNeverRetriesUnpublishedEvents` runs eShop's real `CatalogIntegrationEventService` and `IntegrationEventLogService` on SQLite, with a fake event bus:

- The bus throws on publish. The event ends up `PublishedFailed`. The bus recovers, and the service's own pending query does not return the event. **Fails.**
- The process "dies" right after `MarkEventAsInProgressAsync` (the line before the publish). After a restart, the pending query does not return the event. **Fails.**
- Control: an event saved with the transaction is pending until published, then marked `Published`. **Passes.**

**Fix sketch.** Add a hosted `OutboxRelay` per service that runs every few seconds:

```sql
SELECT ... FROM "IntegrationEventLog"
WHERE "State" IN (0 /*NotPublished*/, 1 /*InProgress*/, 3 /*PublishedFailed*/)
  AND "CreationTime" < now() - interval '30 seconds'
ORDER BY "CreationTime"
LIMIT 100
FOR UPDATE SKIP LOCKED;
```

Publish each event (with confirms, see F3) and mark it `Published`. Keep the inline publish as the fast path; the relay is the safety net. Add a `TimesSent` limit and an alert for rows older than N minutes. The relay can send an event twice (for example, when the publish succeeds but marking it `Published` fails), so consumers must be idempotent; see F4.

---

### F3. "Published" is recorded before the broker confirms it has the message — Medium

**Where:** `src/EventBusRabbitMQ/RabbitMQEventBus.cs:40` (publish channel created with no options), `:97-102` (`BasicPublishAsync` with `mandatory: true`).

**What happens.** In RabbitMQ.Client 7, `CreateChannelAsync()` without `CreateChannelOptions` gives a channel without publisher confirms. `BasicPublishAsync` then completes as soon as the frame is written to the socket. It does not wait for the broker to accept the message. Right after that returns, the outbox marks the event `Published` (`CatalogIntegrationEventService.cs:19`, `OrderingIntegrationEventService.cs:25`). Two ways to lose an event that is marked as sent:

1. The connection drops, or the broker restarts, after the write and before the broker stores the message. `DeliveryMode = Persistent` (`:75-78`) only protects messages the broker has already accepted.
2. The message cannot be routed: no queue is bound for that routing key yet. Queues are declared and bound by the *consumers* at their startup (`:258-285`). So on a first deployment, or after a queue is deleted, events published before the consumer starts go nowhere. `mandatory: true` asks the broker to send them back (`basic.return`), but no `BasicReturnAsync` handler is attached, so the return is ignored.

The impact is the same as F2, with one difference: the outbox row says `Published`, so even a future relay would not re-send it.

**How the test proves it.** `F3_PublishIsNotConfirmedByTheBroker` calls eShop's real `PublishAsync` against a fake `IConnection`:

- It records the `CreateChannelOptions` passed for the publish channel. They are `null`, so confirms are off. **Fails.**
- It checks whether anything subscribed to `BasicReturnAsync` on the publish channel. Nothing did. **Fails.**

**Fix sketch.**

```csharp
var channel = await _rabbitMQConnection.CreateChannelAsync(
    new CreateChannelOptions(publisherConfirmationsEnabled: true,
                             publisherConfirmationTrackingEnabled: true));
```

With tracking on, `BasicPublishAsync` waits for the broker's ack. It throws on a nack, and also when a `mandatory` message comes back as unroutable (checked with RabbitMQ.Client 7.0.0 and RabbitMQ 4.1), so the outbox marks `Published` only when the broker really has the message. Reuse one publish channel (or a small pool) instead of creating one per message. Also declare the consumer queues and bindings at deploy time, not only at consumer startup.

---

### F4. A redelivered "order paid" message reduces stock twice — Medium

**Where:** `src/Catalog.API/IntegrationEvents/EventHandling/OrderStatusChangedToPaidIntegrationEventHandler.cs:8-21`; `src/Catalog.API/Model/CatalogItem.cs:62-79`.

**What happens.** The handler calls `RemoveStock(units)` for each line (`:17`) and saves (`:20`). It does not record that this event was already handled. RabbitMQ delivers at least once: the message is acked only after the handler returns (`RabbitMQEventBus.cs:180`). If Catalog stops after the save and before the ack (a deploy, a crash, a lost connection), RabbitMQ delivers the same message again and the stock is removed a second time. Each delivery runs in a fresh DI scope (`RabbitMQEventBus.cs:190`), so nothing in memory catches the repeat.

Today this window is small. It grows once F1 and F2 are fixed, because retries and a relay both deliver duplicates by design.

**How the test proves it.** `F4_StockIsDecrementedTwiceOnRedelivery` runs eShop's real handler and `CatalogItem` on SQLite. An item has 10 in stock; the same paid event (same event id, 2 units) is handled twice, each time in a new context. Expected 8 left; actual **6**. **Fails.**

**Fix sketch.** Add a `ProcessedIntegrationEvents (EventId, Handler)` table with a primary key on both columns. In the handler, insert the row and change the stock in the same transaction; on a key violation, skip. Write this once as a decorator around `IIntegrationEventHandler`, and every handler gets it. Alternatively, keep per-order stock movements keyed by order id, which also gives an audit trail.

## 3. Checked and fine

Suspicions that the code, or a test, showed to be handled. They are listed because knowing what *not* to fix is part of the result.

- **Out-of-order or repeated order status events (Ordering).** Each status change is guarded by the current status (`Order.cs:97-126`: `SetAwaitingValidationStatus`, `SetStockConfirmedStatus`, `SetPaidStatus` change state only from the expected previous state). A late or repeated `OrderStockConfirmed`, `OrderPaymentSucceeded` or `GracePeriodConfirmed` is a no-op. The flow is also causal (each step is triggered by the previous one), so real reordering between steps cannot happen.
  *Minor observation, not tested:* `SetCancelledStatus` (`Order.cs:140-151`) does not skip an order that is already cancelled. A repeated `OrderPaymentFailed` therefore raises a second `OrderCancelledDomainEvent`, and a second `OrderStatusChangedToCancelled` notification reaches the WebApp. That is harmless today.
- **Grace-period confirmation (OrderProcessor).** `GracePeriodManagerService` publishes without an outbox (`GracePeriodManagerService.cs:54-61`), but it re-reads all orders still in `Submitted` on every cycle (`GracePeriodOrdersRepository.cs:24-28`). A lost `GracePeriodConfirmed` is re-sent on the next cycle, and duplicates are absorbed by the guard above. This loop heals itself.
- **Basket clean-up on order start (Basket.API).** `OrderStartedIntegrationEventHandler.cs:14` deletes the buyer's basket. Doing that twice has the same effect as doing it once.
- **Stock validation (Catalog.API).** A repeated `OrderStatusChangedToAwaitingValidation` makes Catalog re-check stock and publish a second confirmed or rejected event (`OrderStatusChangedToAwaitingValidationIntegrationEventHandler.cs:9-33`). Ordering ignores the second one because of the status guard. No data is changed twice.
- **Message without trace headers.** `ExtractTraceContextFromBasicProperties` (`RabbitMQEventBus.cs:134-142`) calls `props.Headers.TryGetValue` without a null check, outside the `try`. It looked like a message from another publisher, without headers, could throw before the ack and stay unacknowledged. The test `Message_without_headers_is_still_processed_and_acked` runs it with the OpenTelemetry SDK's default propagator (as eShop does): the propagator catches the exception, and the message is handled and acked. **Passes.** A null check would still be cleaner, but nothing breaks.
- **Payment (PaymentProcessor).** The handler re-runs the simulated payment on redelivery (`OrderStatusChangedToStockConfirmedIntegrationEventHandler.cs:21-32`). That is fine for a simulation, and Ordering absorbs the duplicate result. If a real payment gateway is called here, pass the order id as the gateway's idempotency key.

## 4. Not covered in this sample

These are part of a full review but were left out to keep this sample short: consumer prefetch and throughput (no `BasicQos` is set, so a consumer takes every message in its queue at once), outbox table growth (published rows are never deleted), and monitoring of queue depth and outbox backlog. Security is not part of the review.

## Appendix: how to run the proof

```
dotnet test --solution SampleReview.slnx
```

No Docker needed. See [README.md](README.md). Each test name starts with its finding number; red means the finding is present. The README says how to check a fix.
