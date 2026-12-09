using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Abstractions;
using Xunit;

namespace Tamp.Observer.Api.Tests;

/// <summary>The issue-list query grammar (TOBS-32): parsing terms and resolving them onto entity ids.</summary>
public sealed class IssueQueryTests
{
    private static readonly Guid Project = Guid.NewGuid();

    [Fact]
    public void Empty_query_has_no_terms()
    {
        var t = IssueQueryParser.Parse("   ");

        Assert.True(t.IsValid);
        Assert.Empty(t.Statuses);
        Assert.Empty(t.Text);
        Assert.False(IssueQueryResolver.NeedsCatalog(t));
    }

    [Fact]
    public void Null_query_parses_as_empty()
    {
        var t = IssueQueryParser.Parse(null);

        Assert.True(t.IsValid);
        Assert.Empty(t.Services);
    }

    [Fact]
    public void Keys_values_and_free_text_are_separated()
    {
        var t = IssueQueryParser.Parse("is:unresolved service:api area:billing version:1.8.2 timeout Npgsql");

        Assert.True(t.IsValid);
        Assert.Equal([IssueStatus.Unresolved], t.Statuses);
        Assert.Equal(["api"], t.Services);
        Assert.Equal(["billing"], t.Areas);
        Assert.Equal(["1.8.2"], t.Versions);
        Assert.Equal(["timeout", "Npgsql"], t.Text);
        Assert.True(IssueQueryResolver.NeedsCatalog(t));
    }

    [Fact]
    public void Keys_are_case_insensitive_and_values_comma_separate()
    {
        var t = IssueQueryParser.Parse("IS:Regressed,muted SERVICE:api,web service:API");

        Assert.Equal([IssueStatus.Regressed, IssueStatus.Ignored], t.Statuses);
        Assert.Equal(["api", "web"], t.Services);
    }

    [Fact]
    public void Open_means_unresolved_and_regressed()
    {
        var t = IssueQueryParser.Parse("is:open is:unresolved");

        Assert.Equal([IssueStatus.Unresolved, IssueStatus.Regressed], t.Statuses);
    }

    [Fact]
    public void Ignored_is_an_alias_of_muted()
    {
        Assert.Equal([IssueStatus.Ignored], IssueQueryParser.Parse("is:ignored").Statuses);
        Assert.Equal([IssueStatus.Resolved], IssueQueryParser.Parse("is:resolved").Statuses);
    }

    [Fact]
    public void Unknown_status_is_an_error()
    {
        var t = IssueQueryParser.Parse("is:fixed");

        Assert.False(t.IsValid);
        Assert.Contains("is:fixed", t.Errors[0]);
    }

    [Fact]
    public void Key_without_value_is_an_error()
    {
        var t = IssueQueryParser.Parse("service:");

        Assert.False(t.IsValid);
        Assert.Equal("service: needs a value", t.Errors[0]);
    }

    [Fact]
    public void Unknown_keys_and_colons_in_messages_are_free_text()
    {
        var t = IssueQueryParser.Parse("57014: http://host/x foo:bar");

        Assert.True(t.IsValid);
        Assert.Equal(["57014:", "http://host/x", "foo:bar"], t.Text);
    }

    [Fact]
    public void Quoted_values_keep_spaces()
    {
        var t = IssueQueryParser.Parse("service:\"orders api\" \"statement timeout\"");

        Assert.Equal(["orders api"], t.Services);
        Assert.Equal(["statement timeout"], t.Text);
    }

    [Fact]
    public void A_quoted_key_is_literal_text()
    {
        var t = IssueQueryParser.Parse("\"is:open\"");

        Assert.Empty(t.Statuses);
        Assert.Equal(["is:open"], t.Text);
    }

    [Theory]
    [InlineData(null, IssueSort.LastSeen)]
    [InlineData("last", IssueSort.LastSeen)]
    [InlineData("first", IssueSort.FirstSeen)]
    [InlineData("events", IssueSort.Events)]
    [InlineData("COUNT", IssueSort.Events)]
    public void Sort_words_parse(string? word, IssueSort expected)
    {
        Assert.True(IssueQueryParser.TryParseSort(word, out var sort));
        Assert.Equal(expected, sort);
    }

    [Fact]
    public void Unknown_sort_is_refused()
    {
        Assert.False(IssueQueryParser.TryParseSort("random", out _));
    }

    // ----- Resolver -----

    private static readonly Service Api = new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceName = "api", Namespace = "billing" };
    private static readonly Service OrdersApi = new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceName = "orders-api", Namespace = "orders" };
    private static readonly Service Worker = new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceName = "worker", Namespace = "billing" };
    private static readonly Service[] Services = [Api, OrdersApi, Worker];

    private static readonly ServiceVersion[] Versions =
    [
        new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Api.Id, VersionString = "1.8.2", Sequence = 4 },
        new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Worker.Id, VersionString = "1.8.2", Sequence = 2 },
        new() { Id = Guid.NewGuid(), ProjectId = Project, ServiceId = Api.Id, VersionString = "1.8.1", Sequence = 3 },
    ];

    private static IssueFilter Resolve(string q, IssueStatus? status = null, Guid? service = null) =>
        IssueQueryResolver.Resolve(Project, IssueQueryParser.Parse(q), Services, Versions, status, service);

    [Fact]
    public void No_terms_means_no_constraints()
    {
        var f = Resolve("");

        Assert.Equal(Project, f.ProjectId);
        Assert.Null(f.Statuses);
        Assert.Null(f.ServiceIds);
        Assert.Null(f.Versions);
        Assert.Null(f.Text);
        Assert.False(f.MatchesNothing);
    }

    [Fact]
    public void Status_parameter_applies_when_query_has_no_is_term()
    {
        Assert.Equal([IssueStatus.Resolved], Resolve("", IssueStatus.Resolved).Statuses);
    }

    [Fact]
    public void Is_term_wins_over_status_parameter()
    {
        Assert.Equal([IssueStatus.Regressed], Resolve("is:regressed", IssueStatus.Resolved).Statuses);
    }

    [Fact]
    public void Exact_service_name_beats_substring()
    {
        Assert.Equal([Api.Id], Resolve("service:api").ServiceIds);
    }

    [Fact]
    public void Service_substring_applies_when_no_exact_name()
    {
        Assert.Equal([OrdersApi.Id], Resolve("service:orders").ServiceIds);
    }

    [Fact]
    public void Unknown_service_matches_nothing()
    {
        var f = Resolve("service:nope");

        Assert.Empty(f.ServiceIds!);
        Assert.True(f.MatchesNothing);
    }

    [Fact]
    public void Area_selects_services_in_that_namespace()
    {
        var ids = Resolve("area:BILLING").ServiceIds!;

        Assert.Equal(2, ids.Count);
        Assert.Contains(Api.Id, ids);
        Assert.Contains(Worker.Id, ids);
    }

    [Fact]
    public void Service_and_area_intersect()
    {
        Assert.Equal([Worker.Id], Resolve("area:billing service:worker").ServiceIds);
        Assert.Empty(Resolve("area:orders service:worker").ServiceIds!);
    }

    [Fact]
    public void Service_parameter_intersects_with_terms()
    {
        Assert.Equal([Api.Id], Resolve("area:billing", service: Api.Id).ServiceIds);
        Assert.Equal([Api.Id], Resolve("", service: Api.Id).ServiceIds);
    }

    [Fact]
    public void Version_resolves_to_per_service_sequences()
    {
        var refs = Resolve("version:1.8.2").Versions!;

        Assert.Equal(2, refs.Count);
        Assert.Contains(new IssueVersionRef(Api.Id, 4), refs);
        Assert.Contains(new IssueVersionRef(Worker.Id, 2), refs);
    }

    [Fact]
    public void Version_is_narrowed_by_service()
    {
        Assert.Equal([new IssueVersionRef(Worker.Id, 2)], Resolve("version:1.8.2 service:worker").Versions);
    }

    [Fact]
    public void Unknown_version_matches_nothing()
    {
        Assert.True(Resolve("version:9.9.9").MatchesNothing);
    }

    [Fact]
    public void Free_text_carries_through_with_sort_and_clamped_limit()
    {
        var f = IssueQueryResolver.Resolve(
            Project, IssueQueryParser.Parse("timeout"), [], [], sort: IssueSort.Events, limit: 50_000);

        Assert.Equal(["timeout"], f.Text);
        Assert.Equal(IssueSort.Events, f.Sort);
        Assert.Equal(1000, f.Limit);
        Assert.Equal(100, IssueQueryResolver.Resolve(Project, IssueQueryParser.Parse(""), [], [], limit: 0).Limit);
    }
}
