using System.IO.Compression;
using System.Text;
using System.Text.Json;
using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;
using PhcKnowledgeScanner.Abstractions.Manifest;
using PhcKnowledgeScanner.Export.Ikp;
using PhcKnowledgeScanner.Export.ObjectIndex;
using PhcKnowledgeScanner.Workspace;

namespace PhcKnowledgeScanner.Tests;

public sealed class DashboardLocalAnalysisExportTests
{
    [Fact]
    public void Stock_dimensions_kind_is_export_excluded_junk_is_not_persisted_kind()
    {
        Assert.True(DashboardLocalAnalysis.IsExportExcluded(ObjectKind.PhcStockDimensions));
        Assert.False(DashboardLocalAnalysis.IsExportExcluded(ObjectKind.Table));
        Assert.False(DashboardLocalAnalysis.IsExportExcluded(ObjectKind.PhcDataDictionary));
        // Junk/health are computed at Dashboard render time — no ObjectKind to export.
        Assert.DoesNotContain(
            DashboardLocalAnalysis.ExportExcludedKinds,
            k => k.Contains("junk", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ObjectIndex_reader_and_ikp_export_omit_stock_dimensions_keep_tables()
    {
        var root = Path.Combine(Path.GetTempPath(), "phc-dash-export-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await using var workspace = await SqliteScanWorkspace.CreateAsync(root, CancellationToken.None);
            var captureId = Guid.NewGuid().ToString("D");
            await workspace.InitializeAsync(Guid.NewGuid().ToString("N"), "server/demo", CancellationToken.None);

            var capabilities = new[]
            {
                new DeclaredCapability(
                    "sql.server.structure.tables",
                    KnownOperations.SqlTablesInventory,
                    KnownOperations.Version,
                    "sql.server.structure",
                    true)
            };
            var coverages = new[]
            {
                new OperationCoverage(
                    KnownOperations.SqlTablesInventory,
                    KnownOperations.Version,
                    true,
                    OperationExecutionResult.Succeeded,
                    SourceAvailability.Present,
                    ContentAvailability.Available,
                    1,
                    Array.Empty<string>())
            };
            await workspace.SaveCaptureCoverageAsync(captureId, capabilities, coverages, CancellationToken.None);

            var now = DateTimeOffset.UtcNow;
            await workspace.UpsertObjectsAsync(
            [
                new TechnicalObjectRecord(
                    "table:dbo.sx",
                    ObjectKind.Table,
                    "sx",
                    "dbo",
                    null,
                    "sql.server.structure",
                    null,
                    """{"rowCount":10,"columnCount":5}""",
                    now),
                new TechnicalObjectRecord(
                    StockDimensionAnalytics.ObjectId,
                    ObjectKind.PhcStockDimensions,
                    "stock_dimensions",
                    "dbo",
                    null,
                    "sql.server.structure",
                    null,
                    """{"colors":{"state":"used","evidence":"SX.cor com valor não vazio."},"sizes":{"state":"not_used","evidence":"x"},"lots":{"state":"not_used","evidence":"y"}}""",
                    now)
            ],
            CancellationToken.None);

            var input = await new ObjectIndexProjectionInputReader()
                .ReadAsync(workspace, CancellationToken.None);
            Assert.True(input.IsReady);
            Assert.Contains(input.Objects, o => o.Kind == ObjectKind.Table && o.Name == "sx");
            Assert.DoesNotContain(input.Objects, o => DashboardLocalAnalysis.IsExportExcluded(o));

            var projection = new ObjectIndexProjector().Project(input);
            Assert.True(projection.IsSuccess, string.Join("; ", projection.Diagnostics.Select(d => d.Message)));

            var scanManifest = new ScanManifest(
                captureId,
                "server/demo",
                now.AddMinutes(-1),
                now,
                ScanMode.Full,
                "test-version",
                capabilities,
                coverages,
                Array.Empty<CollectorResult>());

            var zipPath = Path.Combine(root, "package.ikp.zip");
            await new IkpPackageExporter().ExportAsync(
                workspace,
                scanManifest,
                new IkpOriginDescriptor("DEMO"),
                zipPath,
                CancellationToken.None);

            await using var zip = File.OpenRead(zipPath);
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
            var indexEntry = archive.GetEntry("object-index.json")
                ?? archive.Entries.First(e => e.FullName.EndsWith("object-index.json", StringComparison.OrdinalIgnoreCase));
            await using var indexStream = indexEntry.Open();
            using var doc = await JsonDocument.ParseAsync(indexStream);
            var json = doc.RootElement.GetRawText();
            Assert.Contains("\"sx\"", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("stock_dimensions", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("phc.stock_dimensions", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Esta instalação usa", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }
}
