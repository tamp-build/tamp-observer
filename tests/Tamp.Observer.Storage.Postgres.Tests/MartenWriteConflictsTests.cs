using Marten;
using Marten.Schema;
using Npgsql;
using Tamp.Observer.Domain;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>Which Marten failures count as a lost optimistic-concurrency race (TOBS-26, TOBS-73), including a lost race
/// to create an Issue (TOBS-238). Fast lane.</summary>
public sealed class MartenWriteConflictsTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void A_stale_version_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new JasperFx.ConcurrencyException(typeof(Issue), Id)));

    [Fact]
    public void A_lost_race_to_create_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new JasperFx.DocumentAlreadyExistsException(typeof(Issue), Id)));

    [Fact]
    public void An_aggregate_of_only_conflicts_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new AggregateException(
            new JasperFx.ConcurrencyException(typeof(Issue), Id),
            new JasperFx.DocumentAlreadyExistsException(typeof(Issue), Id))));

    [Fact]
    public void An_aggregate_with_any_other_failure_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new AggregateException(
            new JasperFx.ConcurrencyException(typeof(Issue), Id), new InvalidOperationException())));

    [Fact]
    public void An_empty_aggregate_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new AggregateException()));

    [Fact]
    public void Any_other_failure_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new InvalidOperationException()));

    // Marten reports a unique violation on inserting an Issue this way, with the violation inside (TOBS-238).
    private static JasperFx.DocumentAlreadyExistsException AlreadyExists(PostgresException inner) => new(inner, typeof(Issue), Id);

    [Fact]
    public void A_second_issue_for_the_same_fingerprint_is_a_conflict() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(AlreadyExists(IssueUniqueViolation(MartenWriteConflicts.IssueFingerprintIndex))));

    [Fact]
    public void So_is_one_not_translated_by_the_document_store() =>
        Assert.True(MartenWriteConflicts.IsWriteConflict(new InvalidOperationException("save failed",
            IssueUniqueViolation(MartenWriteConflicts.IssueFingerprintIndex))));

    [Fact]
    public void A_duplicate_issue_short_number_is_not_even_when_reported_as_already_existing()
    {
        Assert.False(MartenWriteConflicts.IsWriteConflict(AlreadyExists(IssueUniqueViolation("uq_issue_short_id"))));
        Assert.False(MartenWriteConflicts.IsWriteConflict(IssueUniqueViolation("uq_issue_short_id")));
        Assert.False(MartenWriteConflicts.IsIssueCreateRace(IssueUniqueViolation("uq_issue_short_id")));
    }

    [Fact]
    public void A_lost_race_to_create_by_id_is_not_the_natural_key_race() =>
        Assert.False(MartenWriteConflicts.IsIssueCreateRace(new JasperFx.DocumentAlreadyExistsException(typeof(Issue), Id)));

    [Fact]
    public void A_unique_violation_on_another_table_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new PostgresException(
            "duplicate key value violates unique constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            schemaName: ObserverStoreConfiguration.SchemaName, tableName: "mt_doc_service",
            constraintName: MartenWriteConflicts.IssueFingerprintIndex)));

    [Fact]
    public void Another_error_on_the_fingerprint_index_is_not() =>
        Assert.False(MartenWriteConflicts.IsWriteConflict(new PostgresException(
            "exclusion", "ERROR", "ERROR", PostgresErrorCodes.ExclusionViolation,
            schemaName: ObserverStoreConfiguration.SchemaName, tableName: VersionSequences.IssueTable,
            constraintName: MartenWriteConflicts.IssueFingerprintIndex)));

    [Fact]
    public void The_fingerprint_index_name_is_the_one_the_store_configuration_gives_it()
    {
        // No database: the mapping is built from the configuration alone.
        var options = new StoreOptions();
        ObserverStoreConfiguration.Configure(options, "Host=localhost;Database=unused");
        var mapping = Assert.IsAssignableFrom<DocumentMapping>(((IReadOnlyStoreOptions)options).FindOrResolveDocumentType(typeof(Issue)));
        Assert.Equal(VersionSequences.IssueTable, mapping.TableName.Name);
        Assert.Contains(MartenWriteConflicts.IssueFingerprintIndex, mapping.Indexes.Select(i => i.Name));
        var index = mapping.Indexes.Single(i => i.Name == MartenWriteConflicts.IssueFingerprintIndex);
        Assert.True(index.IsUnique);
        // Over the natural key, and nothing else.
        Assert.Equal(3, index.Columns!.Length);
        Assert.All(new[] { "ProjectId", "ServiceId", "Fingerprint" }, key => Assert.Contains(index.Columns, c => c.Contains($"'{key}'")));
    }

    private static PostgresException IssueUniqueViolation(string constraint) =>
        new("duplicate key value violates unique constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            schemaName: ObserverStoreConfiguration.SchemaName, tableName: VersionSequences.IssueTable, constraintName: constraint);
}
