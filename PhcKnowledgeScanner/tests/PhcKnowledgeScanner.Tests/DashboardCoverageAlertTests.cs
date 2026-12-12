using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class DashboardCoverageAlertTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Tables_inventory_absent_coverage_is_not_complete()
    {
        Assert.False(DashboardSourceCompleteness.TablesInventoryCompleteEnough(null));
        Assert.False(DashboardSourceCompleteness.TablesInventoryCompleteEnough([]));
    }

    [Fact]
    public void Tables_inventory_partial_or_failed_is_not_complete()
    {
        Assert.False(DashboardSourceCompleteness.TablesInventoryCompleteEnough(
            [TablesCoverage(OperationExecutionResult.Partial, ContentAvailability.Partial)]));
        Assert.False(DashboardSourceCompleteness.TablesInventoryCompleteEnough(
            [TablesCoverage(OperationExecutionResult.Failed, ContentAvailability.Unavailable)]));
    }

    [Fact]
    public void Tables_inventory_succeeded_available_is_complete()
    {
        Assert.True(DashboardSourceCompleteness.TablesInventoryCompleteEnough(
            [TablesCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available)]));
    }

    [Fact]
    public void One_to_one_alert_is_inconclusive_when_tables_inventory_coverage_absent()
    {
        var profile = DatabaseUsageProfileAnalytics.Build(
            [Table("fi", 10), Table("fi2", 20)],
            coverages: null);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Inconclusive
            && a.Code.Contains("coverage_incomplete", StringComparison.Ordinal)
            && a.ParentTable == "fi"
            && a.ChildTable == "fi2");
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code.Contains("rowcount_indication", StringComparison.Ordinal)
            || a.Code.Contains("orphan_surplus", StringComparison.Ordinal));
    }

    [Fact]
    public void One_to_one_alert_is_inconclusive_when_tables_inventory_partial()
    {
        var coverages = new[]
        {
            TablesCoverage(OperationExecutionResult.Partial, ContentAvailability.Partial, observedCount: 2)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(
            [Table("fi", 10), Table("fi2", 20)],
            coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Inconclusive
            && a.Code.Contains("coverage_incomplete", StringComparison.Ordinal));
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Error);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code.Contains("rowcount_indication", StringComparison.Ordinal));
    }

    [Fact]
    public void One_to_one_rowcount_diff_is_warning_indication_not_proven_orphans()
    {
        var coverages = new[]
        {
            TablesCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, observedCount: 2)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(
            [Table("fi", 99_032), Table("fi2", 112_152), Table("bo", 100), Table("bo2", 100)],
            coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.ParentTable == "fi"
            && a.ChildTable == "fi2"
            && a.Severity == ConsistencyAlertSeverity.Warning
            && a.Code.Contains("rowcount_indication", StringComparison.Ordinal)
            && a.Detail.Contains("indício", StringComparison.OrdinalIgnoreCase)
            && a.Detail.Contains("não prova órfãos", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Error);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.ParentTable == "bo" && a.ChildTable == "bo2");
    }

    [Fact]
    public void One_to_one_uses_dbo_when_homonym_exists_in_other_schema()
    {
        var coverages = new[]
        {
            TablesCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, observedCount: 4)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("fi", 10, schema: "dbo"),
            Table("fi2", 20, schema: "dbo"),
            Table("fi", 1_000_000, schema: "archive"),
            Table("fi2", 1, schema: "archive")
        ], coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.ParentTable == "fi"
            && a.ChildTable == "fi2"
            && a.ParentRows == 10
            && a.ChildRows == 20
            && a.Severity == ConsistencyAlertSeverity.Warning);
    }

    [Fact]
    public void Campos_absent_with_incomplete_tables_inventory_is_not_proven()
    {
        var objects = new[] { UserField("st", "u_extra") };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages: null, issues: null));
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects,
            [TablesCoverage(OperationExecutionResult.Partial, ContentAvailability.Partial)],
            issues: null));
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects,
            [TablesCoverage(OperationExecutionResult.Failed, ContentAvailability.Unavailable)],
            issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages: null);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Fact]
    public void Campos_proven_absent_without_physical_coverage_is_inconclusive()
    {
        var coverages = new[]
        {
            TablesCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, observedCount: 1)
        };
        var objects = new[] { Table("st", 10), UserField("st", "u_extra") };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages, issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Theory]
    [InlineData(OperationExecutionResult.Succeeded, ContentAvailability.Available, true)]
    [InlineData(OperationExecutionResult.Succeeded, ContentAvailability.Empty, true)]
    [InlineData(OperationExecutionResult.Succeeded, ContentAvailability.Partial, false)]
    [InlineData(OperationExecutionResult.Succeeded, ContentAvailability.Unavailable, false)]
    [InlineData(OperationExecutionResult.SucceededWithWarnings, ContentAvailability.Available, true)]
    [InlineData(OperationExecutionResult.SucceededWithWarnings, ContentAvailability.Partial, false)]
    [InlineData(OperationExecutionResult.Failed, ContentAvailability.Available, false)]
    [InlineData(OperationExecutionResult.Partial, ContentAvailability.Available, false)]
    [InlineData(OperationExecutionResult.Skipped, ContentAvailability.Available, false)]
    [InlineData(OperationExecutionResult.NotAttempted, ContentAvailability.Available, false)]
    public void PhcUserFields_coverage_matrix_gates_orphan_conclusion(
        OperationExecutionResult result,
        ContentAvailability content,
        bool expectedComplete)
    {
        var objects = new[]
        {
            Table("campos", 2),
            Campo("st", "cor"),
            UserField("st", "u_cor"),
            UserField("st", "u_extra")
        };
        var coverages = new[]
        {
            UserFieldsCoverage(result, content, observedCount: 2, sourceScope: "dbo.campos"),
            UserFieldsCoverage(result, content, observedCount: 1)
        };

        Assert.Equal(
            expectedComplete,
            DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
                objects, coverages, issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages);
        if (expectedComplete)
        {
            Assert.Contains(profile.ConsistencyAlerts, a =>
                a.Code == "user_fields.physical_without_campos"
                && a.Severity == ConsistencyAlertSeverity.Warning);
            Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
                a.Code == "user_fields.physical_without_campos.coverage_incomplete");
        }
        else
        {
            Assert.Contains(profile.ConsistencyAlerts, a =>
                a.Code == "user_fields.physical_without_campos.coverage_incomplete"
                && a.Severity == ConsistencyAlertSeverity.Inconclusive);
            Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
                a.Code == "user_fields.physical_without_campos");
        }
    }

    [Fact]
    public void Campo_definitions_with_partial_user_fields_coverage_are_incomplete()
    {
        var objects = new[] { Campo("st", "cor"), UserField("st", "u_extra") };
        var coverages = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Partial)
        };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages, issues: null));
    }

    [Fact]
    public void Campo_definitions_with_unavailable_user_fields_coverage_are_incomplete()
    {
        var objects = new[] { Campo("st", "cor"), UserField("st", "u_extra") };
        var coverages = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Unavailable)
        };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages, issues: null));
    }

    [Fact]
    public void Campo_definitions_without_user_fields_coverage_are_incomplete()
    {
        var objects = new[] { Campo("st", "cor"), UserField("st", "u_extra") };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages: null, issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages: null);
        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Fact]
    public void Campos_proven_empty_without_physical_coverage_is_inconclusive()
    {
        var objects = new[]
        {
            Table("campos", 0),
            Table("st", 10),
            UserField("st", "u_extra")
        };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages: null, issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages: null);
        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Fact]
    public void Orphan_u_alert_inconclusive_when_campos_table_has_rows_but_no_definitions()
    {
        var coverages = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available)
        };
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("campos", 50),
            Table("st", 10),
            UserField("st", "u_extra")
        ], coverages);

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            [Table("campos", 50), Table("st", 10), UserField("st", "u_extra")],
            coverages,
            issues: null));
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

        var coverages = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available)
        };
        var profile = DatabaseUsageProfileAnalytics.Build(
            [UserField("st", "u_extra"), Campo("st", "cor")],
            coverages,
            issues);

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            [UserField("st", "u_extra"), Campo("st", "cor")],
            coverages,
            issues));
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

    [Fact]
    public void PhcUserFields_requires_both_scoped_and_physical_coverages()
    {
        var objects = new[]
        {
            Table("campos", 2),
            Campo("st", "cor"),
            UserField("st", "u_cor"),
            UserField("st", "u_extra")
        };

        var bothComplete = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, sourceScope: "dbo.campos"),
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available)
        };
        Assert.True(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, bothComplete, issues: null));

        var physicalPartial = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, sourceScope: "dbo.campos"),
            UserFieldsCoverage(OperationExecutionResult.Partial, ContentAvailability.Partial)
        };
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, physicalPartial, issues: null));

        var physicalFailed = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available, sourceScope: "dbo.campos"),
            UserFieldsCoverage(OperationExecutionResult.Failed, ContentAvailability.Unavailable)
        };
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, physicalFailed, issues: null));

        var camposPartial = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Partial, sourceScope: "dbo.campos"),
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available)
        };
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, camposPartial, issues: null));
    }

 
    [Fact]
    public void PhcUserFields_metadata_visibility_unknown_makes_physical_coverage_inconclusive()
    {
        var objects = new[]
        {
            Table("campos", 2),
            Campo("st", "cor"),
            UserField("st", "u_cor"),
            UserField("st", "u_extra")
        };
        var coverages = new[]
        {
            UserFieldsCoverage(
                OperationExecutionResult.Succeeded,
                ContentAvailability.Available,
                sourceScope: "dbo.campos"),
            UserFieldsCoverage(
                OperationExecutionResult.Partial,
                ContentAvailability.Partial,
                metadataCompleteness: "unknown")
        };

        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages, issues: null));

        var profile = DatabaseUsageProfileAnalytics.Build(objects, coverages);
        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete"
            && a.Severity == ConsistencyAlertSeverity.Inconclusive);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos");
    }

    [Fact]
    public void PhcUserFields_metadata_visibility_complete_allows_physical_coverage()
    {
        var objects = new[]
        {
            Table("campos", 2),
            Campo("st", "cor"),
            UserField("st", "u_cor"),
            UserField("st", "u_extra")
        };
        var coverages = new[]
        {
            UserFieldsCoverage(
                OperationExecutionResult.Succeeded,
                ContentAvailability.Available,
                sourceScope: "dbo.campos"),
            UserFieldsCoverage(
                OperationExecutionResult.Succeeded,
                ContentAvailability.Available,
                metadataCompleteness: "complete")
        };

        Assert.True(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, coverages, issues: null));
    }

    [Fact]
    public void PhcUserFields_rejects_missing_or_unrecognized_physical_scope()
    {
        var objects = new[] { Table("campos", 0), UserField("st", "u_extra") };
        var onlyCampos = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Empty, sourceScope: "dbo.campos")
        };
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, onlyCampos, issues: null));

        var ambiguous = new[]
        {
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Empty, sourceScope: "dbo.campos"),
            UserFieldsCoverage(OperationExecutionResult.Succeeded, ContentAvailability.Available),
            new OperationCoverage(
                KnownOperations.PhcUserFields,
                KnownOperations.Version,
                true,
                OperationExecutionResult.Succeeded,
                SourceAvailability.Present,
                ContentAvailability.Available,
                1,
                Array.Empty<string>(),
                new Dictionary<string, string> { ["source"] = "unknown.scope" })
        };
        Assert.False(DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(
            objects, ambiguous, issues: null));
    }

    private static OperationCoverage TablesCoverage(
        OperationExecutionResult result,
        ContentAvailability content,
        int observedCount = 1) =>
        new(
            KnownOperations.SqlTablesInventory,
            KnownOperations.Version,
            true,
            result,
            SourceAvailability.Present,
            content,
            observedCount,
            Array.Empty<string>());

    private static OperationCoverage UserFieldsCoverage(
        OperationExecutionResult result,
        ContentAvailability content,
        int observedCount = 1,
        string? sourceScope = null,
        string? metadataCompleteness = null)
    {
        var scope = new Dictionary<string, string>
        {
            ["source"] = sourceScope ?? "sys.columns"
        };
        if (metadataCompleteness is not null)
        {
            scope["completeness"] = metadataCompleteness;
        }

        return new OperationCoverage(
            KnownOperations.PhcUserFields,
            KnownOperations.Version,
            true,
            result,
            SourceAvailability.Present,
            content,
            observedCount,
            Array.Empty<string>(),
            scope);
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
