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

    private static readonly Area BillingArea = new() { Id = Guid.NewGuid(), ProjectId = Project, Name = "billing" };
    private static readonly Area AuthArea = new() { Id = Guid.NewGuid(), ProjectId = Project, Name = "auth" };
    private static readonly Area[] Areas = [BillingArea, AuthArea];

    private static IssueFilter Resolve(string q, IssueStatus? status = null, Guid? service = null) =>
        IssueQueryResolver.Resolve(Project, IssueQueryParser.Parse(q), Services, Versions, status, service, areas: Areas);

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
    public void Area_resolves_to_the_vocabulary_and_the_namespace_fallback()
    {
        var f = Resolve("area:BILLING");

        // The tag side: the vocabulary Area of that name. The fallback side: the services in that namespace.
        Assert.Equal([BillingArea.Id], f.Areas!.AreaIds);
        Assert.Equal(2, f.Areas.NamespaceServiceIds.Count);
        Assert.Contains(Api.Id, f.Areas.NamespaceServiceIds);
        Assert.Contains(Worker.Id, f.Areas.NamespaceServiceIds);
        // area: no longer narrows the service set itself: a tag can place an issue in an Area from any service.
        Assert.Null(f.ServiceIds);
        Assert.False(f.MatchesNothing);
    }

    [Fact]
    public void Area_that_is_only_a_tag_has_no_namespace_fallback()
    {
        var f = Resolve("area:auth");

        Assert.Equal([AuthArea.Id], f.Areas!.AreaIds);
        Assert.Empty(f.Areas.NamespaceServiceIds);
        Assert.False(f.MatchesNothing);
    }

    [Fact]
    public void Area_that_is_only_a_namespace_still_matches_through_the_fallback()
    {
        var f = Resolve("area:orders");

        Assert.Empty(f.Areas!.AreaIds);
        Assert.Equal([OrdersApi.Id], f.Areas.NamespaceServiceIds);
        Assert.False(f.MatchesNothing);
    }

    [Fact]
    public void Area_values_or_together()
    {
        var f = Resolve("area:auth,orders");

        Assert.Equal([AuthArea.Id], f.Areas!.AreaIds);
        Assert.Equal([OrdersApi.Id], f.Areas.NamespaceServiceIds);
    }

    [Fact]
    public void Unknown_area_matches_nothing()
    {
        var f = Resolve("area:nowhere");

        Assert.Empty(f.Areas!.AreaIds);
        Assert.Empty(f.Areas.NamespaceServiceIds);
        Assert.True(f.MatchesNothing);
    }

    [Fact]
    public void Area_without_a_vocabulary_falls_back_to_namespaces_alone()
    {
        var f = IssueQueryResolver.Resolve(Project, IssueQueryParser.Parse("area:billing"), Services, Versions);

        Assert.Empty(f.Areas!.AreaIds);
        Assert.Equal(2, f.Areas.NamespaceServiceIds.Count);
    }

    [Fact]
    public void No_area_term_means_no_area_constraint()
    {
        Assert.Null(Resolve("service:api").Areas);
    }

    [Fact]
    public void Service_and_area_are_separate_constraints()
    {
        var f = Resolve("area:orders service:worker");

        // Both constraints reach the store, which ANDs them per issue.
        Assert.Equal([Worker.Id], f.ServiceIds);
        Assert.Equal([OrdersApi.Id], f.Areas!.NamespaceServiceIds);
    }

    [Fact]
    public void Service_parameter_intersects_with_terms()
    {
        Assert.Equal([Api.Id], Resolve("service:api", service: Api.Id).ServiceIds);
        Assert.Empty(Resolve("service:worker", service: Api.Id).ServiceIds!);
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

    [Fact]
    public void Short_ids_parse_from_bare_iss_terms_and_id_values()
    {
        var t = IssueQueryParser.Parse("ISS-1042 iss-7 id:12,ISS-0997 id:1042 timeout");

        Assert.True(t.IsValid);
        Assert.Equal([1042L, 7L, 12L, 997L], t.ShortIds);
        Assert.Equal(["timeout"], t.Text);
        Assert.False(IssueQueryResolver.NeedsCatalog(t));
    }

    [Theory]
    [InlineData("\"ISS-1042\"")]  // quoted: literal text, like any quoted term
    [InlineData("ISS-")]
    [InlineData("ISS-12a")]
    [InlineData("1042")]          // a bare number is ordinary text (it may be part of an error message)
    public void Things_that_are_not_short_ids_stay_text(string q)
    {
        var t = IssueQueryParser.Parse(q);

        Assert.True(t.IsValid);
        Assert.Empty(t.ShortIds);
        Assert.Single(t.Text);
    }

    [Theory]
    [InlineData("id:abc")]
    [InlineData("id:0")]
    [InlineData("id:-4")]
    [InlineData("id:ISS-")]
    public void A_malformed_id_value_is_an_error(string q)
    {
        var t = IssueQueryParser.Parse(q);

        Assert.False(t.IsValid);
        Assert.Contains(t.Errors, e => e.Contains("not an issue number"));
    }

    [Fact]
    public void Short_ids_resolve_onto_the_filter_and_override_the_tab_status()
    {
        var f = Resolve("ISS-1042", status: IssueStatus.Unresolved);

        Assert.Equal([1042L], f.ShortIds);
        Assert.Null(f.Statuses);
        Assert.False(f.MatchesNothing);

        // An explicit is: term still applies alongside the number.
        Assert.Equal([IssueStatus.Resolved], Resolve("ISS-1042 is:resolved", status: IssueStatus.Unresolved).Statuses);
        // Without a number, the tab stays in force and no id constraint is set.
        Assert.Null(Resolve("timeout", status: IssueStatus.Unresolved).ShortIds);
    }

    // ----- env: and the filter bar's scope (TOBS-141) -----

    private static readonly DeploymentEnvironment Staging = new() { Id = Guid.NewGuid(), ProjectId = Project, Name = "staging" };
    private static readonly DeploymentEnvironment Prod = new() { Id = Guid.NewGuid(), ProjectId = Project, Name = "prod" };
    private static readonly DeploymentEnvironment[] Environments = [Staging, Prod];

    [Fact]
    public void Env_terms_parse_as_environment_names_and_need_the_catalog()
    {
        var t = IssueQueryParser.Parse("env:staging,QA ENV:staging timeout");

        Assert.True(t.IsValid);
        Assert.Equal(["staging", "QA"], t.Environments);
        Assert.Equal(["timeout"], t.Text);
        Assert.True(IssueQueryResolver.NeedsCatalog(t));
        Assert.False(IssueQueryParser.Parse("env:").IsValid);
    }

    [Fact]
    public void Env_names_resolve_case_insensitively_and_an_unknown_name_resolves_to_nothing()
    {
        Assert.Null(IssueQueryResolver.EnvironmentIds(IssueQueryParser.Parse("timeout"), Environments));
        Assert.Equal([Staging.Id], IssueQueryResolver.EnvironmentIds(IssueQueryParser.Parse("env:STAGING"), Environments));
        Assert.Equal([Staging.Id, Prod.Id], IssueQueryResolver.EnvironmentIds(IssueQueryParser.Parse("env:staging,prod"), Environments));
        Assert.Empty(IssueQueryResolver.EnvironmentIds(IssueQueryParser.Parse("env:nowhere"), Environments)!);
    }

    private static FakeObservabilityStore Occurrences()
    {
        var store = new FakeObservabilityStore();
        store.EnvironmentFingerprints[Staging.Id] = ["fp-a", "fp-b"];
        store.EnvironmentFingerprints[Prod.Id] = ["fp-b", "fp-c"];
        return store;
    }

    [Fact]
    public async Task Env_terms_or_together_and_the_filter_bar_environment_ands_with_them()
    {
        var store = Occurrences();
        var base_ = Resolve("");

        var terms = await IssueQueryResolver.ScopeAsync(base_, [Staging.Id, Prod.Id], ReadScope.All, store, default);
        Assert.Equal(["fp-a", "fp-b", "fp-c"], terms.Fingerprints);

        var both = await IssueQueryResolver.ScopeAsync(base_, [Prod.Id], new ReadScope(Staging, null), store, default);
        Assert.Equal(["fp-b"], both.Fingerprints);

        var barOnly = await IssueQueryResolver.ScopeAsync(base_, null, new ReadScope(Prod, null), store, default);
        Assert.Equal(["fp-b", "fp-c"], barOnly.Fingerprints);
    }

    [Fact]
    public async Task The_scoped_events_are_the_filter_bar_environments_or_else_the_env_terms_together()
    {
        // TOBS-161: the counts the scoped list shows in place of each Issue's all-environment total.
        var store = Occurrences();
        store.EnvironmentFingerprints[Prod.Id].Add("fp-b");

        var terms = await IssueQueryResolver.ScopeWithCountsAsync(Resolve(""), [Staging.Id, Prod.Id], ReadScope.All, store, default);
        Assert.Equal("fp-a=1,fp-b=3,fp-c=1", Flat(terms.Counts));

        var bar = await IssueQueryResolver.ScopeWithCountsAsync(Resolve(""), [Staging.Id, Prod.Id], new ReadScope(Prod, null), store, default);
        Assert.Equal("fp-b=2,fp-c=1", Flat(bar.Counts));
        Assert.Equal(["fp-b", "fp-c"], bar.Filter.Fingerprints);

        Assert.Null((await IssueQueryResolver.ScopeWithCountsAsync(Resolve(""), null, ReadScope.All, store, default)).Counts);
    }

    private static string Flat(IReadOnlyDictionary<string, long>? counts) =>
        string.Join(",", counts!.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}"));

    [Fact]
    public async Task An_env_term_that_matched_nothing_keeps_the_list_empty()
    {
        var scoped = await IssueQueryResolver.ScopeAsync(Resolve(""), [], new ReadScope(Staging, null), Occurrences(), default);

        Assert.Empty(scoped.Fingerprints!);
        Assert.True(scoped.MatchesNothing);
    }

    [Fact]
    public async Task No_scope_leaves_the_filter_as_resolved()
    {
        var f = Resolve("is:open version:1.8.2");

        Assert.Equal(f, await IssueQueryResolver.ScopeAsync(f, null, ReadScope.All, Occurrences(), default));
    }

    [Fact]
    public async Task The_filter_bar_version_must_affect_the_issue_on_top_of_any_version_terms()
    {
        var v = Versions[2]; // api 1.8.1
        var scoped = await IssueQueryResolver.ScopeAsync(Resolve("version:1.8.2"), null, new ReadScope(null, v), Occurrences(), default);

        Assert.Equal(new IssueVersionRef(Api.Id, 3), scoped.AffectedBy);
        Assert.Equal(2, scoped.Versions!.Count); // the version: term still ORs across both services' 1.8.2
        Assert.Null(scoped.Fingerprints);
    }
}
