namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Utilização de dimensões de stock PHC (cores, tamanhos, lotes) na instalação.
/// Distingue configuração de utilização comprovada.
/// </summary>
public enum StockDimensionState
{
    /// <summary>Evidência suficiente de que a dimensão não está presente.</summary>
    Absent = 0,

    /// <summary>
    /// Estruturas/configuração existem (ex.: catálogo com entradas, ST.usalote),
    /// sem registos que comprovem utilização efectiva.
    /// </summary>
    Configured = 1,

    /// <summary>Há registos com valores que demonstram utilização efectiva.</summary>
    Detected = 2,

    /// <summary>Os dados recolhidos não permitem concluir.</summary>
    Unconfirmed = 3,

    /// <summary>
    /// Estruturas presentes mas vazias (sem catálogo preenchido nem valores).
    /// Compatível com JSON legado <c>not_used</c>.
    /// </summary>
    NotUsed = 4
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
    /// Frase para o dashboard: só afirma «usa» com <see cref="StockDimensionState.Detected"/>;
    /// configuração isolada usa linguagem não categórica.
    /// </summary>
    public string? UsageNotice => StockDimensionAnalytics.FormatUsageNotice(this);
}
