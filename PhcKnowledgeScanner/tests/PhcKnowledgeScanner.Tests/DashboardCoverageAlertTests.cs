using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class DashboardCoverageAlertTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void One_to_one_alert_is_inconclusive_when_tables_inventory_partial()
    {
        var coverages = new[]
        {
            new OperationCoverage(
                KnownOperations.SqlTablesInventory,
                KnownOperations.Version,
                true,
                OperationExecutionResult.Partial,
                SourceAvailability.Present,
                ContentAvailability.Partial,
                2,
                Array.Empty<string>())
        };

        var profile = DatabaseUsageProfileAnalytics.Build(
            [Table("fi", 10), Table("fi2", 20)],
            coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Inconclusive
            && a.Code.Contains("coverage_incomplete", StringComparison.Ordinal));
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Error
            && a.Code.Contains("orphan_surplus", StringComparison.Ordinal));
    }

    [Fact]
    public void One_to_one_uses_dbo_when_homonym_exists_in_other_schema()
    {
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("fi", 10, schema: "dbo"),
            Table("fi2", 20, schema: "dbo"),
            Table("fi", 1_000_000, schema: "archive"),
            Table("fi2", 1, schema: "archive")
        ]);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.ParentTable == "fi"
            && a.ChildTable == "fi2"
            && a.ParentRows == 10
            && a.ChildRows == 20);
    }

    [Fact]
    public void Orphan_u_alert_inconclusive_when_campos_table_has_rows_but_no_definitions()
    {
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("campos", 50),
            Table("st", 10),
            UserField("st", "u_extra")
        ]);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Fact]
    public void Orphan_u_alert_inconclusive_when_phc_campos_issue_present()
    {
        var issues = new[]
        {
            new CollectionIssue(
                CollectionIssueSeverity.Error,
                "phc.campos",
                "Não foi possível recolher dbo.campos.",
                null,
                "permission",
                null,
                KnownOperations.PhcUserFields)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(
            [UserField("st", "u_extra"), Campo("st", "cor")],
            coverages: null,
            issues);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Inconclusive
            && a.Code.Contains("coverage_incomplete", StringComparison.Ordinal));
    }

    [Fact]
    public void Usage_profile_keeps_homonym_modules_on_dbo_markers()
    {
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("bo", 100, schema: "dbo"),
            Table("bi", 200, schema: "dbo"),
            Table("bo", 9_000_000, schema: "bak"),
            Table("bi", 9_000_000, schema: "bak")
        ]);

        Assert.Contains(profile.Modules, m =>
            m.Area == "Dossiers internos"
            && m.RowCount == 300);
        Assert.Contains(profile.TopByRows, t => t.Table == "bi" && t.RowCount == 200);
    }

    private static TechnicalObjectRecord Table(string name, long rows, string schema = "dbo") =>
        new(
            $"table:{schema}.{name}",
            ObjectKind.Table,
            name,
            schema,
            null,
            "test",
            null,
            $$"""{"isMsShipped":false,"rowCount":{{rows}},"sizeKb":10}""",
            Now);

    private static TechnicalObjectRecord Campo(string tabela, string nomecampo) =>
        new(
            $"phc.campo:{tabela}.{nomecampo}",
            ObjectKind.PhcCampoDefinition,
            $"{tabela}.{nomecampo}",
            tabela,
            null,
            "test",
            null,
            $$"""{"source":"campos","tabela":"{{tabela}}","nomecampo":"{{nomecampo}}","destino":"1 — Só Tabela"}""",
            Now);

    private static TechnicalObjectRecord UserField(string table, string column) =>
        new(
            $"phc.user_field:dbo.{table}.{column}",
            ObjectKind.PhcUserField,
            column,
            $"dbo.{table}",
            $"table:dbo.{table}",
            "test",
            null,
            $$"""{"source":"sys.columns","schema":"dbo","table":"{{table}}","column":"{{column}}"}""",
            Now);
}
