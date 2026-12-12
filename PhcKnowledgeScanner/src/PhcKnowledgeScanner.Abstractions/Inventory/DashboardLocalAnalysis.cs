namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Resultados de análise só para o Dashboard Desktop (heurísticas locais).
/// Permanecem no workspace SQLite para UI, mas <strong>não</strong> entram no pacote
/// ZIP/IKP exportado — não são evidência técnica de captura nem camada D-025.
/// </summary>
public static class DashboardLocalAnalysis
{
    /// <summary>
    /// Kinds gravados no workspace para o Dashboard e excluídos de qualquer exportação.
    /// </summary>
    public static readonly IReadOnlyList<string> ExportExcludedKinds =
    [
        ObjectKind.PhcStockDimensions
    ];

    public static bool IsExportExcluded(string? kind) =>
        !string.IsNullOrWhiteSpace(kind)
        && ExportExcludedKinds.Any(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase));

    public static bool IsExportExcluded(TechnicalObjectRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return IsExportExcluded(record.Kind)
               || string.Equals(record.ObjectId, StockDimensionAnalytics.ObjectId, StringComparison.OrdinalIgnoreCase);
    }
}
