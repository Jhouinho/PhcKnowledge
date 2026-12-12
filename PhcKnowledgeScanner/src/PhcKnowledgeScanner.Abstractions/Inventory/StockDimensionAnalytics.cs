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
            return new StockDimensionIndicator(
                key, label, StockDimensionState.Unconfirmed, "Probe incompleto.", false);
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
            "detected" or "used" or "yes" or "true" => StockDimensionState.Detected,
            "configured" or "config" => StockDimensionState.Configured,
            "notused" or "not_used" or "no" or "false" => StockDimensionState.NotUsed,
            "absent" => StockDimensionState.Absent,
            "unconfirmed" or "unknown" => StockDimensionState.Unconfirmed,
            _ => StockDimensionState.Unconfirmed
        };

    private static StockDimensionProfile BuildFallbackFromTables(IReadOnlyList<TechnicalObjectRecord> objects)
    {
        var tables = objects
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .Select(ParseTable)
            .Where(t => t is not null)
            .Select(t => t!)
            .GroupBy(t => t.QualifiedKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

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
        if (!tables.TryGetValue(TableIdentity.Qualify(TableIdentity.DefaultSchema, catalog), out var cat))
        {
            TableIdentity.TryResolveShortName(tables, catalog, out cat);
        }

        if (!tables.TryGetValue(TableIdentity.Qualify(TableIdentity.DefaultSchema, grid), out var sx))
        {
            TableIdentity.TryResolveShortName(tables, grid, out sx);
        }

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
            // Catálogo preenchido = configuração; não prova utilização em movimentos.
            return new StockDimensionIndicator(
                key,
                label,
                StockDimensionState.Configured,
                $"{catalog.ToUpperInvariant()} com {cat.RowCount:N0} linha(s) — {catalogRole}. Utilização efectiva requer valores em SX (nova recolha).",
                RequiresRecollection: true);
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

        return new StockDimensionIndicator(
            key,
            label,
            StockDimensionState.Unconfirmed,
            $"SX presente ({sx!.RowCount:N0} linha(s)) mas sem SGC/SGT para inferir. Nova recolha confirma valores cor/tam.",
            RequiresRecollection: true);
    }

    private static StockDimensionIndicator InferLots(IReadOnlyDictionary<string, TableRow> tables)
    {
        var hasSl = tables.ContainsKey(TableIdentity.Qualify(TableIdentity.DefaultSchema, "sl"))
                    || TableIdentity.TryResolveShortName(tables, "sl", out _);
        var hasSt = tables.ContainsKey(TableIdentity.Qualify(TableIdentity.DefaultSchema, "st"))
                    || TableIdentity.TryResolveShortName(tables, "st", out _);

        if (!hasSl && !hasSt)
        {
            return new StockDimensionIndicator(
                "lote",
                "Lotes",
                StockDimensionState.Absent,
                "Sem tabelas SL/ST de stock no inventário.",
                RequiresRecollection: false);
        }

        if (!tables.TryGetValue(TableIdentity.Qualify(TableIdentity.DefaultSchema, "sl"), out var sl))
        {
            TableIdentity.TryResolveShortName(tables, "sl", out sl);
        }
        var slNote = sl is null ? "SL ausente" : $"SL com {sl.RowCount:N0} movimento(s)";
        return new StockDimensionIndicator(
            "lote",
            "Lotes",
            StockDimensionState.Unconfirmed,
            $"{slNote}. Contagem de lotes preenchidos não está no inventário antigo — execute uma nova recolha.",
            RequiresRecollection: true);
    }

    private sealed record TableRow(string Schema, string Name, long RowCount)
    {
        public string QualifiedKey => TableIdentity.Qualify(Schema, Name);
    }

    private static TableRow? ParseTable(TechnicalObjectRecord o)
    {
        if (!TableIdentity.TryFromRecord(o, out var schema, out var name))
        {
            return null;
        }

        var rows = 0L;
        if (!string.IsNullOrWhiteSpace(o.SummaryJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(o.SummaryJson);
                if (doc.RootElement.TryGetProperty("rowCount", out var rc)
                    && rc.ValueKind is JsonValueKind.Number)
                {
                    rows = rc.GetInt64();
                }
            }
            catch (JsonException)
            {
                // keep 0
            }
        }

        return new TableRow(schema, name, rows);
    }

    public static string FormatState(StockDimensionState state) => state switch
    {
        StockDimensionState.Detected => "Detetado",
        StockDimensionState.Configured => "Configurado",
        StockDimensionState.NotUsed => "Não",
        StockDimensionState.Absent => "Ausente",
        _ => "Não confirmado"
    };

    /// <summary>
    /// Frase do dashboard. Só «usa» com utilização <see cref="StockDimensionState.Detected"/>.
    /// Se só houver configuração, linguagem não categórica.
    /// </summary>
    public static string? FormatUsageNotice(StockDimensionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var detected = new List<string>(3);
        if (profile.Colors.State == StockDimensionState.Detected)
        {
            detected.Add("cores");
        }

        if (profile.Sizes.State == StockDimensionState.Detected)
        {
            detected.Add("tamanhos");
        }

        if (profile.Lots.State == StockDimensionState.Detected)
        {
            detected.Add("lotes");
        }

        if (detected.Count > 0)
        {
            return detected.Count switch
            {
                1 => $"Esta instalação usa {detected[0]}.",
                2 => $"Esta instalação usa {detected[0]} e {detected[1]}.",
                _ => $"Esta instalação usa {detected[0]}, {detected[1]} e {detected[2]}."
            };
        }

        var configured = new List<string>(3);
        if (profile.Colors.State == StockDimensionState.Configured)
        {
            configured.Add("cores");
        }

        if (profile.Sizes.State == StockDimensionState.Configured)
        {
            configured.Add("tamanhos");
        }

        if (profile.Lots.State == StockDimensionState.Configured)
        {
            configured.Add("lotes");
        }

        if (configured.Count == 0)
        {
            return null;
        }

        var label = configured.Count switch
        {
            1 => configured[0],
            2 => $"{configured[0]} e {configured[1]}",
            _ => $"{configured[0]}, {configured[1]} e {configured[2]}"
        };
        return $"Esta instalação tem {label} configurados (utilização nos movimentos não confirmada).";
    }
}
