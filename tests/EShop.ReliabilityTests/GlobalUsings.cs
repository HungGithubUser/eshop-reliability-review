// Written for this sample (not from eShop).
// The first block mirrors the global usings of eShop's Catalog.API (src/Catalog.API/GlobalUsings.cs)
// that the copied Catalog files rely on.
global using eShop.Catalog.API;
global using eShop.Catalog.API.Infrastructure;
global using eShop.Catalog.API.Infrastructure.Exceptions;
global using eShop.Catalog.API.IntegrationEvents;
global using eShop.Catalog.API.IntegrationEvents.EventHandling;
global using eShop.Catalog.API.IntegrationEvents.Events;
global using eShop.Catalog.API.Model;
global using eShop.EventBus.Abstractions;
global using eShop.EventBus.Events;
global using eShop.IntegrationEventLogEF;
global using eShop.IntegrationEventLogEF.Services;
global using eShop.IntegrationEventLogEF.Utilities;
global using Microsoft.EntityFrameworkCore;
global using Microsoft.Extensions.Logging;

global using NSubstitute;
global using Xunit;
