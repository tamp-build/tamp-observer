using System.Net.Http.Json;
using Tamp.Observer.Domain;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>
/// The issue stack-trace panel against a real database names an exception by the type its Issue was grouped by
/// (TOBS-120), not by the raw stored <c>exception.type</c>: the OTel .NET log exporter stores the short
/// <c>Type.Name</c> and states the full name only at the head of the stack trace.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresApiCollection.Name)]
public sealed class IssueStackTraceTypeTests(PostgresApiFixture fx)
{
    [Fact]
    public async Task A_log_exporter_exception_is_shown_by_its_full_type_name()
    {
        var project = await fx.NewProjectAsync();
        var serviceId = Guid.NewGuid();
        var version = new ServiceVersion { Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, VersionString = "1.0.0", Sequence = 1 };
        var fingerprint = Guid.NewGuid().ToString("N");
        var issue = new Issue
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, Fingerprint = fingerprint,
            Title = "App.Errors.BoomException", ErrorType = "App.Errors.BoomException",
            FirstSeenAtUtc = DateTimeOffset.UtcNow, LastSeenAtUtc = DateTimeOffset.UtcNow,
            FirstSeenVersionSequence = 1, LastSeenVersionSequence = 1,
        };
        var log = new IngestedLog
        {
            Id = Guid.NewGuid(), ProjectId = project.Id, ServiceId = serviceId, VersionId = version.Id,
            TimeUnixNano = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1_000_000, SeverityNumber = 17,
            SeverityText = "Error", Body = "Placing the order failed", Fingerprint = fingerprint,
            ReceiptId = Guid.NewGuid().ToString("N"), ReceivedAt = DateTimeOffset.UtcNow,
            Attributes = new()
            {
                ["exception.type"] = "BoomException",
                ["exception.message"] = "it broke",
                ["exception.stacktrace"] = "App.Errors.BoomException: it broke\n   at App.Orders.Place() in /src/Orders.cs:line 7",
            },
        };
        await fx.StoreAsync(new Service { Id = serviceId, ProjectId = project.Id, ServiceName = "orders" }, version, issue, log);
        using var viewer = fx.As(PostgresApiFixture.ViewerEmail);

        var view = (await viewer.GetFromJsonAsync<StackTraceView>($"/api/projects/{project.Id}/issues/{issue.Id}/stacktrace"))!;

        Assert.Equal("App.Errors.BoomException", view.ErrorType);
        Assert.Equal("it broke", view.Message);
        Assert.Equal("App.Orders.Place()", Assert.Single(view.Frames).Function);
    }
}
