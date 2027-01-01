using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Messaging.Web.Tests;

public sealed class ParameterlessQueryEndpointTests : IAsyncLifetime
{
    public sealed record ParameterlessQuery : Query<string>;
    public sealed record ParameterizedQuery(string Filter) : Query<string>;
    public abstract record BaseFilteredQuery(string Filter) : Query<string>;
    public sealed record InheritedPropertyQuery(string Filter) : BaseFilteredQuery(Filter);

    private readonly Mock<IQueryDispatcher> _queries = new();
    private WebApplication _app = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_queries.Object);
        _app = builder.Build();
        _app.MapQueryEndpoint<ParameterlessQuery, string>("/parameterless");
        _app.MapQueryEndpoint<ParameterizedQuery, string>("/parameterized");
        _app.MapQueryEndpoint<InheritedPropertyQuery, string>("/inherited");
        await _app.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
    }

    [Fact]
    public async Task MapQueryEndpoint_ParameterlessQuery_Returns200WithJson()
    {
        // Arrange
        ParameterlessQuery? dispatched = null;
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .Callback<Query<string>, CancellationToken>((q, _) => dispatched = q as ParameterlessQuery)
            .ReturnsAsync("ok");

        // Act
        var response = await _http.GetAsync("/parameterless");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<string>()).Should().Be("ok");
        dispatched.Should().NotBeNull();
        dispatched!.Id.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task MapQueryEndpoint_ParameterizedQuery_StillBindsParametersAndRejectsMissingRequired()
    {
        // Arrange
        ParameterizedQuery? dispatched = null;
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .Callback<Query<string>, CancellationToken>((q, _) => dispatched = q as ParameterizedQuery)
            .ReturnsAsync("filtered");

        // Act
        var missing = await _http.GetAsync("/parameterized");
        var present = await _http.GetAsync("/parameterized?filter=active");

        // Assert
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        present.StatusCode.Should().Be(HttpStatusCode.OK);
        (await present.Content.ReadFromJsonAsync<string>()).Should().Be("filtered");
        dispatched.Should().NotBeNull();
        dispatched!.Filter.Should().Be("active");
    }

    [Fact]
    public async Task MapQueryEndpoint_QueryWithInheritedOwnProperty_StillBindsParameters()
    {
        // Arrange
        InheritedPropertyQuery? dispatched = null;
        _queries.Setup(q => q.DispatchAsync(It.IsAny<Query<string>>(), It.IsAny<CancellationToken>()))
            .Callback<Query<string>, CancellationToken>((q, _) => dispatched = q as InheritedPropertyQuery)
            .ReturnsAsync("inherited");

        // Act
        var missing = await _http.GetAsync("/inherited");
        var present = await _http.GetAsync("/inherited?filter=archived");

        // Assert
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        present.StatusCode.Should().Be(HttpStatusCode.OK);
        (await present.Content.ReadFromJsonAsync<string>()).Should().Be("inherited");
        dispatched.Should().NotBeNull();
        dispatched!.Filter.Should().Be("archived");
    }
}
