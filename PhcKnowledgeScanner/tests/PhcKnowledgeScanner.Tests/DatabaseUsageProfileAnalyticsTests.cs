using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class DatabaseUsageProfileAnalyticsTests
{
    [Fact]
    public void Build_ranks_dossiers_above_faturacao_when_bo_bi_dominate()
    {
        var now = DateTimeOffset.UtcNow;
        var objects = new List<TechnicalObjectRecord>
        {
            Table("bo", 2_000_000, 80_000, now),
            Table("bi", 8_000_000, 200_000, now),
            Table("ft", 50_000, 8_000, now),
            Table("fi", 120_000, 12_000, now),
            Table("st", 30_000, 5_000, now),
            Table("ml", 0, 100, now),
            new(
                "phc.event:1",
                ObjectKind.PhcEvent,
                "e1",
                null,
                null,
                "test",
                null,
                """{"estado":"Activo"}""",
                now)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(objects);

        Assert.Contains("Dossiers", profile.Headline, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(profile.Modules, m => m.Area == "Dossiers internos" && m.Signal == ModuleUsageSignal.Active);
        Assert.Contains(profile.Modules, m => m.Area == "Faturação" && m.Signal == ModuleUsageSignal.Active);
        Assert.Contains(profile.Modules, m => m.Area == "Contabilidade" && m.Signal == ModuleUsageSignal.PresentEmpty);
        Assert.Contains(profile.TopByRows, t => t.Table == "bi");
        Assert.NotEmpty(profile.Signals);
        Assert.Contains("dossiers", profile.Narrative, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_alerts_when_fi2_has_more_rows_than_fi()
    {
        var now = DateTimeOffset.UtcNow;
        var coverages = new[]
        {
            new OperationCoverage(
                KnownOperations.SqlTablesInventory,
                KnownOperations.Version,
                true,
                OperationExecutionResult.Succeeded,
                SourceAvailability.Present,
                ContentAvailability.Available,
                4,
                Array.Empty<string>())
        };
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("fi", 99_032, 250_000, now),
            Table("fi2", 112_152, 50_000, now),
            Table("bo", 100, 10, now),
            Table("bo2", 100, 10, now)
        ], coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.ParentTable == "fi"
            && a.ChildTable == "fi2"
            && a.Severity == ConsistencyAlertSeverity.Warning
            && a.Code.Contains("rowcount_indication", StringComparison.Ordinal)
            && a.Detail.Contains("indício", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Severity == ConsistencyAlertSeverity.Error);
        Assert.DoesNotContain(profile.ConsistencyAlerts, a => a.ParentTable == "bo" && a.ChildTable == "bo2");
        Assert.Contains("alerta", profile.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_ignores_backup_and_infrastructure_tables_in_volumes()
    {
        var now = DateTimeOffset.UtcNow;
        var objects = new[]
        {
            Table("BackUpbo300003", 9_000_000, 100_000, now),
            Table("dic", 451_559, 140_000, now),
            Table("nlog", 98_000, 40_000, now),
            Table("cp_3", 230_000, 37_000, now),
            Table("bo", 10, 10, now),
            Table("bi", 100, 20, now)
        };

        var profile = DatabaseUsageProfileAnalytics.Build(objects);
        Assert.DoesNotContain(profile.TopByRows, t => t.Table.StartsWith("BackUp", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(profile.TopByRows, t => t.Table is "dic" or "nlog" or "cp_3");
        Assert.Contains(profile.TopByRows, t => t.Table == "bi");
        Assert.True(DatabaseUsageProfileAnalytics.IsInfrastructureOrMetadataTable("dic"));
    }

    [Fact]
    public void Build_alerts_when_physical_u_column_missing_from_campos()
    {
        var now = DateTimeOffset.UtcNow;
        var coverages = CompleteUserFieldsCoverage(observedCount: 4);
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Table("st", 100, 10, now),
            Campo("st", "cor", "1 — Só Tabela", now),
            UserField("st", "u_cor", now),
            UserField("st", "u_extra", now),
            UserField("cl", "u_fantasma", now)
        ], coverages);

        Assert.Contains(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos"
            && a.Severity == ConsistencyAlertSeverity.Warning
            && a.ChildRows == 2
            && a.Detail.Contains("u_extra", StringComparison.OrdinalIgnoreCase)
            && a.Detail.Contains("u_fantasma", StringComparison.OrdinalIgnoreCase)
            && !a.Detail.Contains("u_cor,", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Campos do Utilizador", profile.ConsistencyAlerts[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_does_not_alert_when_all_physical_u_columns_are_in_campos()
    {
        var now = DateTimeOffset.UtcNow;
        var coverages = CompleteUserFieldsCoverage(observedCount: 5);
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Campo("st", "cor", "1 — Só Tabela", now),
            Campo("cl", "obs", "3 — Tabela e lista", now),
            Campo("st", "calc", "2 — Virtual", now),
            UserField("st", "u_cor", now),
            UserField("cl", "u_obs", now)
        ], coverages);

        Assert.DoesNotContain(profile.ConsistencyAlerts, a => a.Code == "user_fields.physical_without_campos");
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete");
    }

    [Fact]
    public void Build_ignores_backup_table_user_fields_in_orphan_alert()
    {
        var now = DateTimeOffset.UtcNow;
        var coverages = CompleteUserFieldsCoverage(observedCount: 3);
        var profile = DatabaseUsageProfileAnalytics.Build(
        [
            Campo("bo", "x", "1 — Só Tabela", now),
            UserField("bo", "u_x", now),
            UserField("BackUpbo300003", "u_lixo", now)
        ], coverages);

        Assert.DoesNotContain(profile.ConsistencyAlerts, a => a.Code == "user_fields.physical_without_campos");
        Assert.DoesNotContain(profile.ConsistencyAlerts, a =>
            a.Code == "user_fields.physical_without_campos.coverage_incomplete");
    }

    private static OperationCoverage[] CompleteUserFieldsCoverage(int observedCount = 1) =>
    [
        new(
            KnownOperations.PhcUserFields,
            KnownOperations.Version,
            true,
            OperationExecutionResult.Succeeded,
            SourceAvailability.Present,
            ContentAvailability.Available,
            Math.Max(1, observedCount / 2),
            Array.Empty<string>(),
            new Dictionary<string, string> { ["source"] = "dbo.campos" }),
        new(
            KnownOperations.PhcUserFields,
            KnownOperations.Version,
            true,
            OperationExecutionResult.Succeeded,
            SourceAvailability.Present,
            ContentAvailability.Available,
            Math.Max(1, observedCount - observedCount / 2),
            Array.Empty<string>())
    ];

    private static TechnicalObjectRecord Table(string name, long rows, long sizeKb, DateTimeOffset now) =>
        new(
            $"table:dbo.{name}",
            ObjectKind.Table,
            name,
            "dbo",
            null,
            "test",
            null,
            $$"""{"isMsShipped":false,"classification":"application_or_unknown","columnCount":10,"userFieldCount":0,"rowCount":{{rows}},"sizeKb":{{sizeKb}}}""",
            now);

    private static TechnicalObjectRecord Campo(string tabela, string nomecampo, string destino, DateTimeOffset now) =>
        new(
            $"phc.campo:{tabela}.{nomecampo}",
            ObjectKind.PhcCampoDefinition,
            $"{tabela}.{nomecampo}",
            tabela,
            null,
            "test",
            null,
            $$"""{"source":"campos","tabela":"{{tabela}}","nomecampo":"{{nomecampo}}","destino":"{{destino}}"}""",
            now);

    private static TechnicalObjectRecord UserField(string table, string column, DateTimeOffset now) =>
        new(
            $"phc.user_field:dbo.{table}.{column}",
            ObjectKind.PhcUserField,
            column,
            $"dbo.{table}",
            $"table:dbo.{table}",
            "test",
            null,
            $$"""{"source":"sys.columns","schema":"dbo","table":"{{table}}","column":"{{column}}"}""",
            now);
}
