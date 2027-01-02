using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FluentAssertions;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using Shop.Accounts.Domain;
using Shop.Accounts.Persistence;
using Shop.Hosts;
using Shop.Refunds.Authorization;
using Shop.Refunds.Contracts;
using Shop.Refunds.Domain;
using Shop.Refunds.Persistence;
using Shop.Refunds.UseCases;
using Xunit;
using static LanguageExt.Prelude;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>
/// ApproveRefund and RenameShop in examples/Concepts, over HTTP on the composition of its host.
/// </summary>
public sealed class RefundTests
{
    private static readonly Guid ShopA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid ShopB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    [Fact]
    public async Task ApproveRefund_ValidRequest_ApprovesOrderWritesOneAccountEntryAndOneAuditRecord()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        var operationId = Guid.CreateVersion7();

        // Act
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId,
            amount = 40m,
            version = seenVersion,
            operationId
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await response.Content.ReadFromJsonAsync<ApprovedRefund>();
        approved.Should().NotBeNull();
        approved!.Version.Should().NotBe(Guid.Empty).And.NotBe(seenVersion);

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeTrue();
        order.RefundedAmount.Should().Be(40m);
        entries.Should().ContainSingle(e => e.ShopId == ShopA && e.OrderId == orderId && e.Amount == 40m);
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task ApproveRefund_SameOperationSentTwice_ExecutesOnceReturnsIdenticalResponseAndWritesOneAccountEntryAndOneAuditRecord()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount = 40m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        };

        // Act
        var first = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);
        var second = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstJson = await first.Content.ReadAsStringAsync();
        var secondJson = await second.Content.ReadAsStringAsync();
        secondJson.Should().Be(firstJson);

        var (_, entries, audits) = await host.ReadStateAsync(orderId);
        entries.Should().ContainSingle();
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task ApproveRefund_StaleVersion_ReturnsConflictAndStoresRefusal()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, staleVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        await host.UpdateOrderNoteAsync(orderId, "Updated by colleague");
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount = 40m,
            version = staleVersion,
            operationId = Guid.CreateVersion7()
        };

        // Act
        var first = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);
        var replay = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        first.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadNevoCodeAsync(first)).Should().Be("concurrency-conflict");
        replay.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadNevoCodeAsync(replay)).Should().Be("concurrency-conflict");

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task ApproveRefund_AmountExceedsPaid_ReturnsRefusalAndChangesNothing()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 50m);
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount = 75m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        };

        // Act
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadNevoCodeAsync(response)).Should().Be("refund.more-than-paid");

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Failed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task ApproveRefund_AmountNotPositive_ReturnsInvalidAmountRefusalAndChangesNothing(decimal amount)
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 50m);
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        };

        // Act
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadNevoCodeAsync(response)).Should().Be("refund.invalid-amount");

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task ApproveRefund_OrderAlreadyApproved_ReturnsRefusalAndWritesNoSecondAccountEntry()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, initialVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        var first = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId,
            amount = 25m,
            version = initialVersion,
            operationId = Guid.CreateVersion7()
        });
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = (await first.Content.ReadFromJsonAsync<ApprovedRefund>())!;

        // Act
        var secondOperation = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId,
            amount = 10m,
            version = approved.Version,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        secondOperation.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadNevoCodeAsync(secondOperation)).Should().Be("refund.already-approved");

        var (_, entries, audits) = await host.ReadStateAsync(orderId);
        entries.Should().ContainSingle();
        audits.Should().HaveCount(2);
        audits.Count(a => a.Outcome == AuditOutcome.Succeeded).Should().Be(1);
        audits.Count(a => a.Outcome == AuditOutcome.Failed).Should().Be(1);
    }

    [Fact]
    public async Task ApproveRefund_CallerWithoutPermission_ReturnsForbiddenAndRecordsNoOperation()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);

        // Act
        var response = await host.PostAsUserAsync("bob", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId,
            amount = 20m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        (await host.OperationCountAsync()).Should().Be(0);
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task ApproveRefund_OrderBelongsToAnotherShop_ReturnsNotFoundAndChangesNothing()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderInShopB, seenVersion) = await host.SeedOrderAsync(ShopB, paidAmount: 100m);

        // Act — alice has permission for ShopA, not ShopB, and names ShopA with an order belonging to ShopB
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId = orderInShopB,
            amount = 20m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var (order, entries, _) = await host.ReadStateAsync(orderInShopB);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        (await host.OperationCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ApproveRefund_CallerAuthorizedForBothShopsButNamesWrongShop_ReturnsNotFoundAndChangesNothing()
    {
        // Arrange
        var grants = new MutableShopGrants();
        grants.Grant("alice", ShopA);
        grants.Grant("alice", ShopB);
        await using var host = await RefundTestHost.StartAsync(mutableGrants: grants);
        var (orderInShopB, seenVersion) = await host.SeedOrderAsync(ShopB, paidAmount: 100m);

        // Act — alice holds grants for both ShopA and ShopB, but names ShopA with an order belonging to ShopB
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId = orderInShopB,
            amount = 20m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var (order, entries, _) = await host.ReadStateAsync(orderInShopB);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        (await host.OperationCountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ApproveRefund_CallerNamesShopWithoutPermission_ReturnsForbidden()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderInShopB, seenVersion) = await host.SeedOrderAsync(ShopB, paidAmount: 100m);

        // Act — alice names ShopB directly, for which she holds no grant
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopB,
            orderId = orderInShopB,
            amount = 20m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (order, entries, audits) = await host.ReadStateAsync(orderInShopB);
        order.IsRefundApproved.Should().BeFalse();
        entries.Should().BeEmpty();
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Denied);
    }

    [Fact]
    public async Task ApproveRefund_PermissionRevokedBeforeReplay_ReturnsForbiddenAndRecordsDeniedAudit()
    {
        // Arrange
        var grants = new MutableShopGrants();
        grants.Grant("alice", ShopA);
        await using var host = await RefundTestHost.StartAsync(mutableGrants: grants);
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount = 30m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        };

        var first = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        grants.Revoke("alice", ShopA);

        // Act
        var replay = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        replay.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var (_, entries, audits) = await host.ReadStateAsync(orderId);
        entries.Should().ContainSingle();
        audits.Should().HaveCount(2);
        audits.Count(a => a.Outcome == AuditOutcome.Succeeded).Should().Be(1);
        audits.Count(a => a.Outcome == AuditOutcome.Denied).Should().Be(1);
    }

    [Fact]
    public async Task ApproveRefund_OrderChangedAfterApproval_ReplayReturnsOriginalResponseWithoutReExecuting()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        var (orderId, initialVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);
        var body = new
        {
            shopId = ShopA,
            orderId,
            amount = 35m,
            version = initialVersion,
            operationId = Guid.CreateVersion7()
        };

        var first = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstJson = await first.Content.ReadAsStringAsync();

        await host.UpdateOrderNoteAsync(orderId, "Checked by finance");

        // Act
        var replay = await host.PostAsUserAsync("alice", "/api/refunds/approve", body);

        // Assert
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        (await replay.Content.ReadAsStringAsync()).Should().Be(firstJson);

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.Note.Should().Be("Checked by finance");
        entries.Should().ContainSingle();
        audits.Should().ContainSingle(a => a.Outcome == AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task ApproveRefund_EventHandlerFails_RollsBackOrderAccountEntryAndOperation()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync(failEventHandler: true);
        var (orderId, seenVersion) = await host.SeedOrderAsync(ShopA, paidAmount: 100m);

        // Act
        var response = await host.PostAsUserAsync("alice", "/api/refunds/approve", new
        {
            shopId = ShopA,
            orderId,
            amount = 40m,
            version = seenVersion,
            operationId = Guid.CreateVersion7()
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        var (order, entries, audits) = await host.ReadStateAsync(orderId);
        order.IsRefundApproved.Should().BeFalse();
        order.RefundedAmount.Should().BeNull();
        entries.Should().BeEmpty();
        (await host.OperationCountAsync()).Should().Be(0);
        audits.Should().ContainSingle(a => a.Operation == "refunds.approve" && a.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task RenameShop_OrdinaryCommand_UpdatesShopWithoutVersionOperationIdOrResult()
    {
        // Arrange
        await using var host = await RefundTestHost.StartAsync();
        await host.SeedShopAsync(ShopA, "Old Name");

        // Act
        var response = await host.PostAsUserAsync("alice", "/api/shops/rename", new
        {
            shopId = ShopA,
            name = "New Name"
        });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("{}");
        (await host.ReadShopNameAsync(ShopA)).Should().Be("New Name");
        (await host.OperationCountAsync()).Should().Be(0);
    }

    private static async Task<string?> ReadNevoCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("nevoCode", out var code) ? code.GetString() : null;
    }

    private sealed class RefundTestHost : IAsyncDisposable
    {
        private readonly SqliteConnection _keeper;
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private RefundTestHost(SqliteConnection keeper, WebApplication app, HttpClient client)
        {
            _keeper = keeper;
            _app = app;
            _client = client;
        }

        public static async Task<RefundTestHost> StartAsync(
            MutableShopGrants? mutableGrants = null,
            bool failEventHandler = false)
        {
            var keeper = new SqliteConnection($"Data Source=refunds-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=5");
            await keeper.OpenAsync();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();

            builder.Services.AddAuthentication("Test")
                .AddScheme<AuthenticationSchemeOptions, HeaderUserAuthHandler>("Test", _ => { });
            builder.Services.AddAuthorization();

            RefundsHost.Configure(
                builder,
                _ => new SqliteConnection(keeper.ConnectionString),
                (options, connection) => options.UseSqlite(connection)
                    // Every test builds a host of its own, and EF counts them across the test run.
                    .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)),
                auth =>
                {
                    if (mutableGrants is not null)
                    {
                        builder.Services.AddSingleton(mutableGrants);
                        auth.UseAccessProvider<MutableShopAccessProvider>();
                    }
                    else
                    {
                        auth.UseLocalRoles(roles =>
                        {
                            roles.Role("shop-manager").Grants<ApproveRefunds>();
                            roles.Assign(new Principal(PrincipalKind.User, "alice"), "shop-manager",
                                a => a.Scope(ShopScope.Shop, ShopA));
                        });
                    }
                });

            if (failEventHandler)
            {
                builder.Services.Configure<MessageHandlerExtractorConfiguration>(o =>
                    o.Handlers.Add(typeof(FailingRefundApprovedHandler)));
            }

            var app = builder.Build();
            RefundsHost.Map(app);

            await using (var scope = app.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<RefundsDbContext>().Database.EnsureCreatedAsync();
                // The second DbContext of the same database: EnsureCreated would find the database and do nothing.
                await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().GetService<IRelationalDatabaseCreator>()
                    .CreateTablesAsync();
            }

            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses.Single();

            var client = new HttpClient { BaseAddress = new Uri(address) };
            return new RefundTestHost(keeper, app, client);
        }

        public async Task<(Guid OrderId, Guid Version)> SeedOrderAsync(Guid shopId, decimal paidAmount)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            var order = RefundOrder.Paid(Guid.NewGuid(), shopId, paidAmount);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            return (order.Id, db.VersionOf(order));
        }

        public async Task SeedShopAsync(Guid shopId, string name)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            var shop = new Shop.Refunds.Domain.Shop { Id = shopId };
            shop.Rename(name);
            db.Shops.Add(shop);
            await db.SaveChangesAsync();
        }

        public async Task UpdateOrderNoteAsync(Guid orderId, string note)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            var order = await db.Orders.SingleAsync(x => x.Id == orderId);
            order.UpdateNote(note);
            await db.SaveChangesAsync();
        }

        public Task<HttpResponseMessage> PostAsUserAsync(string user, string route, object payload)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, route)
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Add("X-User", user);
            return _client.SendAsync(request);
        }

        public async Task<(RefundOrder Order, List<AccountEntry> Entries, List<AuditRecord> Audits)> ReadStateAsync(Guid orderId)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            var order = await db.Orders.AsNoTracking().SingleAsync(x => x.Id == orderId);
            var entries = await scope.ServiceProvider.GetRequiredService<AccountsDbContext>().AccountEntries.AsNoTracking().Where(x => x.OrderId == orderId).ToListAsync();
            var audits = await db.AuditRecords().AsNoTracking().ToListAsync();
            return (order, entries, audits);
        }

        public async Task<string> ReadShopNameAsync(Guid shopId)
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            return (await db.Shops.AsNoTracking().SingleAsync(x => x.Id == shopId)).Name;
        }

        public async Task<int> OperationCountAsync()
        {
            await using var scope = _app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RefundsDbContext>();
            return await db.Operations.CountAsync();
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
            await _keeper.DisposeAsync();
        }
    }

    private sealed class HeaderUserAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-User", out var user) || string.IsNullOrWhiteSpace(user))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim("sub", user.ToString())], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class FailingRefundApprovedHandler : IEventHandler<RefundWasApproved>
    {
        public Task<Either<Exception, Unit>> HandleAsync(
            RefundWasApproved message, IMessageContext context, CancellationToken cancellationToken) =>
            Task.FromResult<Either<Exception, Unit>>(new InvalidOperationException("Accounts ledger unavailable."));
    }

    private sealed class MutableShopGrants
    {
        private readonly System.Collections.Generic.HashSet<(string User, Guid ShopId)> _grants = [];

        public void Grant(string user, Guid shopId) => _grants.Add((user, shopId));
        public void Revoke(string user, Guid shopId) => _grants.Remove((user, shopId));

        public System.Collections.Generic.HashSet<string> ShopsFor(string user) => _grants
            .Where(x => x.User == user)
            .Select(x => x.ShopId.ToString("D"))
            .ToHashSet(StringComparer.Ordinal);
    }

    private sealed class MutableShopAccessProvider(MutableShopGrants store) : IAccessProvider
    {
        public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants;

        public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
        {
            var shops = store.ShopsFor(request.Identity.Effective.Id);

            Grant[] grants = shops.Count == 0
                ? []
                : [new Grant(ApproveRefunds.Descriptor.Id, new Dictionary<string, ScopeConstraint>
                {
                    [ShopScope.Shop.Id] = new ScopeConstraint.Values(shops)
                })];

            return Task.FromResult<Either<Exception, AccessSource>>(new AccessSource([], [], grants, null));
        }
    }
}
