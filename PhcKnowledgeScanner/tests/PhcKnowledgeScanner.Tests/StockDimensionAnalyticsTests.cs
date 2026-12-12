using System.Text.Json;
using PhcKnowledgeScanner.Abstractions.Inventory;

namespace PhcKnowledgeScanner.Tests;

public class StockDimensionAnalyticsTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-11T18:00:00Z");

    [Fact]
    public void Build_prefers_probe_object_over_table_fallback()
    {
        var probe = new TechnicalObjectRecord(
            StockDimensionAnalytics.ObjectId,
            ObjectKind.PhcStockDimensions,
            "stock_dimensions",
            "dbo",
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new
            {
                sourceNote = "probe",
                colors = new { state = "detected", evidence = "SX.cor com valor não vazio." },
                sizes = new { state = "not_used", evidence = "SX.tam sem valores · SGT vazio." },
                lots = new { state = "detected", evidence = "SL.lote com valor não vazio." }
            }),
            Now);

        var sgc = Table("sgc", 50);
        var profile = StockDimensionAnalytics.Build([probe, sgc]);

        Assert.Equal(StockDimensionState.Detected, profile.Colors.State);
        Assert.Equal(StockDimensionState.NotUsed, profile.Sizes.State);
        Assert.Equal(StockDimensionState.Detected, profile.Lots.State);
        Assert.Equal("Esta instalação usa cores e lotes.", profile.UsageNotice);
    }

    [Fact]
    public void Build_legacy_used_maps_to_detected()
    {
        var probe = new TechnicalObjectRecord(
            StockDimensionAnalytics.ObjectId,
            ObjectKind.PhcStockDimensions,
            "stock_dimensions",
            "dbo",
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new
            {
                colors = new { state = "used", evidence = "legacy" },
                sizes = new { state = "not_used", evidence = "x" },
                lots = new { state = "configured", evidence = "ST.usalote" }
            }),
            Now);

        var profile = StockDimensionAnalytics.Build([probe]);
        Assert.Equal(StockDimensionState.Detected, profile.Colors.State);
        Assert.Equal(StockDimensionState.Configured, profile.Lots.State);
        Assert.Equal("Esta instalação usa cores.", profile.UsageNotice);
    }

    [Fact]
    public void Build_fallback_marks_catalog_as_configured_not_detected()
    {
        var profile = StockDimensionAnalytics.Build(
        [
            Table("sgc", 10),
            Table("sgt", 0),
            Table("sx", 100),
            Table("sl", 5000),
            Table("st", 200)
        ]);

        Assert.Equal(StockDimensionState.Configured, profile.Colors.State);
        Assert.Equal(StockDimensionState.NotUsed, profile.Sizes.State);
        Assert.Equal(StockDimensionState.Unconfirmed, profile.Lots.State);
        Assert.Equal(
            "Esta instalação tem cores configurados (utilização nos movimentos não confirmada).",
            profile.UsageNotice);
    }

    [Fact]
    public void Build_fallback_prefers_dbo_when_homonym_schemas_exist()
    {
        var profile = StockDimensionAnalytics.Build(
        [
            Table("sgc", 0, schema: "other"),
            Table("sgc", 12, schema: "dbo"),
            Table("sx", 1)
        ]);

        Assert.Equal(StockDimensionState.Configured, profile.Colors.State);
        Assert.Contains("12", profile.Colors.Evidence);
    }

    [Fact]
    public void Build_fallback_absent_without_stock_dimension_tables()
    {
        var profile = StockDimensionAnalytics.Build([Table("bo", 10), Table("cl", 5)]);

        Assert.Equal(StockDimensionState.Absent, profile.Colors.State);
        Assert.Equal(StockDimensionState.Absent, profile.Sizes.State);
        Assert.Equal(StockDimensionState.Absent, profile.Lots.State);
        Assert.Null(profile.UsageNotice);
    }

    [Theory]
    [InlineData(true, false, false, "Esta instalação usa cores.")]
    [InlineData(false, true, false, "Esta instalação usa tamanhos.")]
    [InlineData(false, false, true, "Esta instalação usa lotes.")]
    [InlineData(true, true, false, "Esta instalação usa cores e tamanhos.")]
    [InlineData(true, false, true, "Esta instalação usa cores e lotes.")]
    [InlineData(false, true, true, "Esta instalação usa tamanhos e lotes.")]
    [InlineData(true, true, true, "Esta instalação usa cores, tamanhos e lotes.")]
    [InlineData(false, false, false, null)]
    public void FormatUsageNotice_joins_detected_signals_equally(
        bool colors,
        bool sizes,
        bool lots,
        string? expected)
    {
        var profile = ProbeProfile(colors, sizes, lots);
        Assert.Equal(expected, StockDimensionAnalytics.FormatUsageNotice(profile));
        Assert.Equal(expected, profile.UsageNotice);
    }

    [Fact]
    public void FormatUsageNotice_configured_only_is_non_categorical()
    {
        var probe = new TechnicalObjectRecord(
            StockDimensionAnalytics.ObjectId,
            ObjectKind.PhcStockDimensions,
            "stock_dimensions",
            "dbo",
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new
            {
                colors = new { state = "configured", evidence = "SGC" },
                sizes = new { state = "configured", evidence = "SGT" },
                lots = new { state = "not_used", evidence = "x" }
            }),
            Now);
        var profile = StockDimensionAnalytics.Build([probe]);
        Assert.Equal(
            "Esta instalação tem cores e tamanhos configurados (utilização nos movimentos não confirmada).",
            profile.UsageNotice);
    }

    private static StockDimensionProfile ProbeProfile(bool colors, bool sizes, bool lots)
    {
        static string State(bool detected) => detected ? "detected" : "not_used";
        var probe = new TechnicalObjectRecord(
            StockDimensionAnalytics.ObjectId,
            ObjectKind.PhcStockDimensions,
            "stock_dimensions",
            "dbo",
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new
            {
                sourceNote = "probe",
                colors = new { state = State(colors), evidence = "c" },
                sizes = new { state = State(sizes), evidence = "s" },
                lots = new { state = State(lots), evidence = "l" }
            }),
            Now);
        return StockDimensionAnalytics.Build([probe]);
    }

    private static TechnicalObjectRecord Table(string name, long rowCount, string schema = "dbo") =>
        new(
            $"table:{schema}.{name}",
            ObjectKind.Table,
            name,
            schema,
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new { rowCount, columnCount = 5 }),
            Now);
}
