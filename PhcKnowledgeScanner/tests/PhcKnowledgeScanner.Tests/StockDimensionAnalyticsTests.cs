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
                colors = new { state = "used", evidence = "SX.cor preenchido em 12 linha(s)." },
                sizes = new { state = "not_used", evidence = "SX.tam sem valores · SGT vazio." },
                lots = new { state = "used", evidence = "SL.lote preenchido em 3 movimento(s)." }
            }),
            Now);

        // Fallback would say colors Used via SGC, but probe NotUsed for sizes must win.
        var sgc = Table("sgc", 50);
        var profile = StockDimensionAnalytics.Build([probe, sgc]);

        Assert.Equal(StockDimensionState.Used, profile.Colors.State);
        Assert.Equal(StockDimensionState.NotUsed, profile.Sizes.State);
        Assert.Equal(StockDimensionState.Used, profile.Lots.State);
        Assert.False(profile.Colors.RequiresRecollection);
        Assert.Contains("probe", profile.SourceNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Build_fallback_marks_colors_used_when_sgc_has_rows()
    {
        var profile = StockDimensionAnalytics.Build(
        [
            Table("sgc", 10),
            Table("sgt", 0),
            Table("sx", 100),
            Table("sl", 5000),
            Table("st", 200)
        ]);

        Assert.Equal(StockDimensionState.Used, profile.Colors.State);
        Assert.Equal(StockDimensionState.NotUsed, profile.Sizes.State);
        Assert.True(profile.Sizes.RequiresRecollection);
        Assert.Equal(StockDimensionState.Unknown, profile.Lots.State);
        Assert.True(profile.Lots.RequiresRecollection);
    }

    [Fact]
    public void Build_fallback_absent_without_stock_dimension_tables()
    {
        var profile = StockDimensionAnalytics.Build([Table("bo", 10), Table("cl", 5)]);

        Assert.Equal(StockDimensionState.Absent, profile.Colors.State);
        Assert.Equal(StockDimensionState.Absent, profile.Sizes.State);
        Assert.Equal(StockDimensionState.Absent, profile.Lots.State);
    }

    [Fact]
    public void FormatState_maps_ui_labels()
    {
        Assert.Equal("Sim", StockDimensionAnalytics.FormatState(StockDimensionState.Used));
        Assert.Equal("Não", StockDimensionAnalytics.FormatState(StockDimensionState.NotUsed));
        Assert.Equal("N/D", StockDimensionAnalytics.FormatState(StockDimensionState.Absent));
        Assert.Equal("?", StockDimensionAnalytics.FormatState(StockDimensionState.Unknown));
    }

    private static TechnicalObjectRecord Table(string name, long rowCount) =>
        new(
            $"table:dbo.{name}",
            ObjectKind.Table,
            name,
            "dbo",
            null,
            "sql.server.structure",
            null,
            JsonSerializer.Serialize(new { rowCount, columnCount = 5 }),
            Now);
}
