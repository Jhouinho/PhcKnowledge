namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Utilização de dimensões de stock PHC (cores, tamanhos, lotes) na instalação.
/// </summary>
public enum StockDimensionState
{
    /// <summary>Estrutura ausente ou módulo de stock sem estas dimensões.</summary>
    Absent = 0,

    /// <summary>Estrutura presente mas sem evidência de utilização.</summary>
    NotUsed = 1,

    /// <summary>Há evidência de utilização (catálogo ou movimentos com valor preenchido).</summary>
    Used = 2,

    /// <summary>Não foi possível concluir (recolha antiga ou probe incompleto).</summary>
    Unknown = 3
}

public sealed record StockDimensionIndicator(
    string Key,
    string Label,
    StockDimensionState State,
    string Evidence,
    bool RequiresRecollection);

public sealed record StockDimensionProfile(
    StockDimensionIndicator Colors,
    StockDimensionIndicator Sizes,
    StockDimensionIndicator Lots,
    string SourceNote)
{
    /// <summary>
    /// Frase única para o dashboard (só sinais <see cref="StockDimensionState.Used"/>), ou <c>null</c> se nenhum.
    /// </summary>
    public string? UsageNotice => StockDimensionAnalytics.FormatUsageNotice(this);
}
