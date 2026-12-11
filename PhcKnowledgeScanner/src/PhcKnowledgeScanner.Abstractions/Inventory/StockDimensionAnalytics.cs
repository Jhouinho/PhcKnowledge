using System.Text.Json;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Indicadores por instalação: cores, tamanhos e lotes.
/// Preferência: objecto <see cref="ObjectKind.PhcStockDimensions"/> da recolha;
/// fallback: inventário de tabelas (SGC/SGT/SX/SL) com confiança reduzida.
/// </summary>
public static class StockDimensionAnalytics
{
    public const string ObjectId = "phc.stock_dimensions:installation";

    public static StockDimensionProfile Build(IEnumerable<TechnicalObjectRecord> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var list = objects as IList<TechnicalObjectRecord> ?? objects.ToList();

        var probe = list.FirstOrDefault(o =>
            string.Equals(o.Kind, ObjectKind.PhcStockDimensions, StringComparison.OrdinalIgnoreCase)
            || string.Equals(o.ObjectId, ObjectId, StringComparison.OrdinalIgnoreCase));

        if (probe is not null && TryReadProbe(probe.SummaryJson, out var fromProbe))
        {
            return fromProbe;
        }

        return BuildFallbackFromTables(list as IReadOnlyList<TechnicalObjectRecord> ?? list.ToList());
    }

    private static bool TryReadProbe(string? summaryJson, out StockDimensionProfile profile)
    {
        profile = null!;
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            var root = doc.RootElement;

            var colors = ReadDimension(root, "colors", "Cores", "cor");
            var sizes = ReadDimension(root, "sizes", "Tamanhos", "tamanho");
            var lots = ReadDimension(root, "lots", "Lotes", "lote");
            var note = root.TryGetProperty("sourceNote", out var sn) && sn.ValueKind == JsonValueKind.String
                ? sn.GetString() ?? "Probe de dimensões de stock (recolha)."
                : "Probe de dimensões de stock (recolha).";

            profile = new StockDimensionProfile(colors, sizes, lots, note);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static StockDimensionIndicator ReadDimension(
        JsonElement root,
        string property,
        string label,
        string key)
    {
        if (!root.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Object)
        {
            return new StockDimensionIndicator(key, label, StockDimensionState.Unknown, "Probe incompleto.", false);
        }

        var state = ParseState(el.TryGetProperty("state", out var st) ? st.GetString() : null);
        var evidence = el.TryGetProperty("evidence", out var ev) && ev.ValueKind == JsonValueKind.String
            ? ev.GetString() ?? ""
            : "";
        return new StockDimensionIndicator(key, label, state, evidence, RequiresRecollection: false);
    }

    private static StockDimensionState ParseState(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "used" or "yes" or "true" => StockDimensionState.Used,
            "notused" or "not_used" or "no" or "false" => StockDimensionState.NotUsed,
            "absent" => StockDimensionState.Absent,
            _ => StockDimensionState.Unknown
        };

    private static StockDimensionProfile BuildFallbackFromTables(IReadOnlyList<TechnicalObjectRecord> objects)
    {
        var tables = objects
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .Select(ParseTable)
            .Where(t => t is not null)
            .Select(t => t!)
            .ToDictionary(t => t.Name, t => t, StringComparer.OrdinalIgnoreCase);

        var colors = InferCatalog(
            tables,
            key: "cor",
            label: "Cores",
            catalog: "sgc",
            grid: "sx",
            catalogRole: "catálogo de cores (SGC)",
            gridRole: "grelha SX");
        var sizes = InferCatalog(
            tables,
            key: "tamanho",
            label: "Tamanhos",
            catalog: "sgt",
            grid: "sx",
            catalogRole: "catálogo de tamanhos (SGT)",
            gridRole: "grelha SX");
        var lots = InferLots(tables);

        return new StockDimensionProfile(
            colors,
            sizes,
            lots,
            "Estimativa a partir do inventário de tabelas. Para lotes (e confirmação de grelha por valor), execute uma nova recolha.");
    }

    private static StockDimensionIndicator InferCatalog(
        IReadOnlyDictionary<string, TableRow> tables,
        string key,
        string label,
        string catalog,
        string grid,
        string catalogRole,
        string gridRole)
    {
        tables.TryGetValue(catalog, out var cat);
        tables.TryGetValue(grid, out var sx);

        if (cat is null && sx is null)
        {
            return new StockDimensionIndicator(
                key,
                label,
                StockDimensionState.Absent,
                $"Sem {catalogRole.Split('(')[0].Trim()} nem {gridRole} no inventário.",
                RequiresRecollection: false);
        }

        if (cat is { RowCount: > 0 })
        {
            return new StockDimensionIndicator(
                key,
                label,
                StockDimensionState.Used,
                $"{catalog.ToUpperInvariant()} com {cat.RowCount:N0} linha(s) — {catalogRole}.",
                RequiresRecollection: false);
        }

        if (cat is not null)
        {
            return new StockDimensionIndicator(
                key,
                label,
                StockDimensionState.NotUsed,
                $"{catalog.ToUpperInvariant()} presente sem linhas. Confirmação por valores em SX requer nova recolha.",
                RequiresRecollection: true);
        }

        // Só SX: presença não prova cor/tam preenchidos.
        return new StockDimensionIndicator(
            key,
            label,
            StockDimensionState.Unknown,
            $"SX presente ({sx!.RowCount:N0} linha(s)) mas sem SGC/SGT para inferir. Nova recolha confirma valores cor/tam.",
            RequiresRecollection: true);
    }

    private static StockDimensionIndicator InferLots(IReadOnlyDictionary<string, TableRow> tables)
    {
        if (!tables.TryGetValue("sl", out var sl) && !tables.TryGetValue("st", out _))
        {
            return new StockDimensionIndicator(
                "lote",
                "Lotes",
                StockDimensionState.Absent,
                "Sem tabelas SL/ST de stock no inventário.",
                RequiresRecollection: false);
        }

        var slNote = sl is null ? "SL ausente" : $"SL com {sl.RowCount:N0} movimento(s)";
        return new StockDimensionIndicator(
            "lote",
            "Lotes",
            StockDimensionState.Unknown,
            $"{slNote}. Contagem de lotes preenchidos não está no inventário antigo — execute uma nova recolha.",
            RequiresRecollection: true);
    }

    private sealed record TableRow(string Name, long RowCount);

    private static TableRow? ParseTable(TechnicalObjectRecord o)
    {
        if (string.IsNullOrWhiteSpace(o.Name) || string.IsNullOrWhiteSpace(o.SummaryJson))
        {
            return new TableRow(o.Name ?? "", 0);
        }

        try
        {
            using var doc = JsonDocument.Parse(o.SummaryJson);
            var rows = 0L;
            if (doc.RootElement.TryGetProperty("rowCount", out var rc)
                && rc.ValueKind is JsonValueKind.Number)
            {
                rows = rc.GetInt64();
            }

            return new TableRow(o.Name, rows);
        }
        catch (JsonException)
        {
            return new TableRow(o.Name, 0);
        }
    }

    public static string FormatState(StockDimensionState state) => state switch
    {
        StockDimensionState.Used => "Sim",
        StockDimensionState.NotUsed => "Não",
        StockDimensionState.Absent => "N/D",
        _ => "?"
    };

    /// <summary>
    /// Junta cores, tamanhos e lotes detectados numa frase (pt-PT).
    /// Exemplos: «Esta instalação usa cores e tamanhos.» / «… cores, tamanhos e lotes.»
    /// Devolve <c>null</c> quando nenhum sinal está em <see cref="StockDimensionState.Used"/>.
    /// </summary>
    public static string? FormatUsageNotice(StockDimensionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var parts = new List<string>(3);
        if (profile.Colors.State == StockDimensionState.Used)
        {
            parts.Add("cores");
        }

        if (profile.Sizes.State == StockDimensionState.Used)
        {
            parts.Add("tamanhos");
        }

        if (profile.Lots.State == StockDimensionState.Used)
        {
            parts.Add("lotes");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        return parts.Count switch
        {
            1 => $"Esta instalação usa {parts[0]}.",
            2 => $"Esta instalação usa {parts[0]} e {parts[1]}.",
            _ => $"Esta instalação usa {parts[0]}, {parts[1]} e {parts[2]}."
        };
    }
}
