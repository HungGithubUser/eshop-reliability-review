# Third-party notices

## dotnet/eShop

This repository contains files copied from **dotnet/eShop** (https://github.com/dotnet/eShop),
commit `f75cb1d7f56b6a65dbe0eb578a3e8317a542d6bd` (2026-11-30).

Copyright (c) .NET Foundation and Contributors. Licensed under the MIT License; the full license text
is in [`tests/eshop-src/LICENSE`](tests/eshop-src/LICENSE), copied unchanged from the eShop repository.

The copied files are under `tests/eshop-src/` and keep eShop's folder names. The `.cs` files are unchanged
(the eShop sources carry no per-file headers; this notice and the LICENSE file are the attribution):

| Folder in this repo | From eShop | Files |
|---|---|---|
| `tests/eshop-src/EventBus/` | `src/EventBus/` | all `.cs` files |
| `tests/eshop-src/EventBusRabbitMQ/` | `src/EventBusRabbitMQ/` | `RabbitMQEventBus.cs`, `EventBusOptions.cs`, `RabbitMQTelemetry.cs`, `GlobalUsings.cs` |
| `tests/eshop-src/Shared/` | `src/Shared/` | `ActivityExtensions.cs` |
| `tests/eshop-src/IntegrationEventLogEF/` | `src/IntegrationEventLogEF/` | all `.cs` files |
| `tests/eshop-src/Catalog.API/` | `src/Catalog.API/` | `Model/CatalogItem.cs`, `Model/CatalogBrand.cs`, `Model/CatalogType.cs`, `IntegrationEvents/CatalogIntegrationEventService.cs`, `IntegrationEvents/ICatalogIntegrationEventService.cs`, `IntegrationEvents/Events/OrderStatusChangedToPaidIntegrationEvent.cs`, `IntegrationEvents/Events/OrderStockItem.cs`, `IntegrationEvents/Events/ProductPriceChangedIntegrationEvent.cs`, `IntegrationEvents/EventHandling/OrderStatusChangedToPaidIntegrationEventHandler.cs`, `Infrastructure/Exceptions/CatalogDomainException.cs` |

Written for this sample, not from eShop: the `.csproj` files under `tests/eshop-src/` (eShop's own project files
use central package management and Aspire wiring), everything under `tests/EShop.ReliabilityTests/`
(including the stand-in `CatalogContext`), and the documents in the repository root.

## Packages

The tests restore these NuGet packages (each under its own license): xunit.v3 (Apache-2.0), NSubstitute (BSD-3-Clause),
Microsoft.EntityFrameworkCore.Sqlite and Microsoft.Extensions.* (MIT), Aspire.RabbitMQ.Client (MIT), RabbitMQ.Client
(Apache-2.0 / MPL-2.0), Polly.Core (BSD-3-Clause), OpenTelemetry (Apache-2.0), Pgvector (MIT).
