using Npgsql;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>Which store failures count as a lost race to create a discovered entity (TOBS-236). Fast lane.</summary>
public sealed class EntityProvisionConflictsTests
{
    [Theory]
    [InlineData("mt_doc_service")]
    [InlineData("mt_doc_deploymentenvironment")]
    [InlineData("mt_doc_serviceversion")]
    public void A_unique_violation_on_a_discovered_entity_is_a_lost_race(string table) =>
        Assert.True(EntityProvisionConflicts.IsLostRace(UniqueViolation(table, "mt_doc_x_uidx_natural_key")));

    [Fact]
    public void One_wrapped_by_the_document_store_is_too() =>
        Assert.True(EntityProvisionConflicts.IsLostRace(
            new InvalidOperationException("save failed", UniqueViolation("mt_doc_serviceversion", "mt_doc_serviceversion_uidx"))));

    [Fact]
    public void A_duplicate_version_sequence_is_not_a_race_to_retry() =>
        Assert.False(EntityProvisionConflicts.IsLostRace(UniqueViolation("mt_doc_serviceversion", "uq_service_version_sequence")));

    [Fact]
    public void A_unique_violation_elsewhere_is_not() =>
        Assert.False(EntityProvisionConflicts.IsLostRace(UniqueViolation("mt_doc_issue", "uq_issue_short_id")));

    [Fact]
    public void Another_error_on_an_entity_table_is_not() =>
        Assert.False(EntityProvisionConflicts.IsLostRace(new PostgresException(
            "not null", "ERROR", "ERROR", PostgresErrorCodes.NotNullViolation, tableName: "mt_doc_service")));

    private static PostgresException UniqueViolation(string table, string constraint) =>
        new("duplicate key value violates unique constraint", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation,
            schemaName: ObserverStoreConfiguration.SchemaName, tableName: table, constraintName: constraint);
}
