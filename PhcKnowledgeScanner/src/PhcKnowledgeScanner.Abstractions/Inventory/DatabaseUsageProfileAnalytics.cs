using System.Globalization;
using System.Text;
using System.Text.Json;
using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Perfil heurístico de utilização da BD PHC a partir do inventário já recolhido
/// (tabelas + volumes + personalizações). Não afirma sector/indústria com certeza.
/// </summary>
public static class DatabaseUsageProfileAnalytics
{
    private sealed record AreaDef(string Area, string Role, string[] Markers);

    // Marcadores conservadores (tabelas PHC amplamente documentadas / core).
    private static readonly AreaDef[] Areas =
    [
        new("Faturação", "Documentos de faturação", ["ft", "fi", "ft2", "ft3", "fi2"]),
        new("Dossiers internos", "Dossiers / documentos internos", ["bo", "bi", "bo2", "bi2", "bo3"]),
        new("Stocks", "Artigos e movimentos de stock", ["st", "se", "sm", "sc"]),
        new("Compras", "Documentos de compra", ["fo", "fn"]),
        new("Clientes / fornecedores", "Terceiros", ["cl", "fl", "cl2", "fl2", "tp"]),
        new("Tesouraria / CC", "Conta corrente e regularizações", ["cc", "re", "rl", "li", "le", "ri"]),
        new("Contabilidade", "Movimentos / diário contabilístico", ["ml", "mh", "mc", "tg", "pc"]),
        new("Vencimentos / RH", "Processamento salarial (indício)", ["pr", "fu", "venc", "rh", "sal"]),
        // Nota: tp = condições de pagamento (NÃO produção). Não incluir tp/to genéricos.
        new("Produção / Manufactor", "Ordens / fabrico (indício)", ["of", "om", "oa", "gamas", "tabof", "tabat"])
    ];

    /// <summary>
    /// Extensões 1:1 oficiais (<c>dbo.rel</c>): filho.stamp = pai.stamp.
    /// Diferença de contagens (filho &gt; pai) é apenas indício — não prova órfãos
    /// sem validação efectiva da correspondência.
    /// </summary>
    private static readonly (string Parent, string Child, string JoinHint)[] OneToOneExtensions =
    [
        ("fi", "fi2", "fi.fistamp = fi2.fi2stamp"),
        ("ft", "ft2", "ft.ftstamp = ft2.ft2stamp"),
        ("ft", "ft3", "ft.ftstamp = ft3.ft3stamp"),
        ("bo", "bo2", "bo.bostamp = bo2.bo2stamp"),
        ("bi", "bi2", "bi.bistamp = bi2.bi2stamp"),
        ("cl", "cl2", "cl.clstamp = cl2.cl2stamp"),
        ("fo", "fo2", "fo.fostamp = fo2.fo2stamp"),
        ("fl", "fl2", "fl.flstamp = fl2.fl2stamp")
    ];

    /// <summary>
    /// Metadados / logs / catálogo — não são «utilização de negócio».
    /// </summary>
    private static readonly HashSet<string> InfrastructureTables = new(StringComparer.OrdinalIgnoreCase)
    {
        "dic", "rel", "dtl", "campos", "nlog", "olog", "slog", "tlog", "log",
        "brule", "ebrule", "eventos", "eeventos", "udefs", "eudefs",
        "formb", "formc", "teclas", "ti", "ftu", "pdu", "pdup",
        "escr", "jsu", "cssjs", "usql", "usqlv",
        "cp", "cp_1", "cp_2", "cp_3", "cp_4", "cp_5"
    };

    public static bool IsInfrastructureOrMetadataTable(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return false;
        }

        var n = tableName.Trim();
        if (InfrastructureTables.Contains(n))
        {
            return true;
        }

        // Logs e códigos postais / catálogos auxiliares típicos.
        if (n.EndsWith("log", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("cp_", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("log", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static DatabaseUsageProfile Build(IEnumerable<TechnicalObjectRecord> objects) =>
        Build(objects, coverages: null, issues: null);

    public static DatabaseUsageProfile Build(
        IEnumerable<TechnicalObjectRecord> objects,
        IReadOnlyList<OperationCoverage>? coverages,
        IReadOnlyList<CollectionIssue>? issues = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        var list = objects as IList<TechnicalObjectRecord> ?? objects.ToList();

        var tables = list
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .Select(ParseTable)
            .Where(t => t is not null)
            .Select(t => t!)
            .Where(t => !t.IsMsShipped)
            .Where(t => !DatabaseJunkHeuristics.IsBackupPrefixTable(t.Name))
            .GroupBy(t => t.QualifiedKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var modules = new List<ModuleUsageItem>();
        foreach (var area in Areas)
        {
            var hits = new List<(string Name, long Rows, long Size)>();
            foreach (var marker in area.Markers)
            {
                if (!TableIdentity.TryResolveShortName(tables, marker, out var t))
                {
                    continue;
                }

                hits.Add((TableIdentity.Display(t.Schema, t.Name), t.RowCount, t.SizeKb));
            }

            // Prefix match for venc*/rh* style only when explicit marker list includes short stems
            // and exact table missing — keep conservative: only exact names above.

            var rows = hits.Sum(h => h.Rows);
            var size = hits.Sum(h => h.Size);
            var names = hits.Select(h => h.Name).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
            // Activo = há linhas; PresentEmpty = tabela existe sem movimento (tamanho sozinho não conta).
            ModuleUsageSignal signal;
            if (names.Count == 0)
            {
                signal = ModuleUsageSignal.Absent;
            }
            else if (rows <= 0)
            {
                signal = ModuleUsageSignal.PresentEmpty;
            }
            else
            {
                signal = ModuleUsageSignal.Active;
            }

            var evidence = names.Count == 0
                ? "Marcadores de tabela não encontrados no inventário."
                : $"Tabelas: {string.Join(", ", names)} · {rows:N0} linhas · {FormatSize(size)}";

            modules.Add(new ModuleUsageItem(area.Area, signal, rows, size, names, evidence));
        }

        var roleByTable = Areas
            .SelectMany(a => a.Markers.Select(m => (m, a.Area, a.Role)))
            .GroupBy(x => x.m, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        // Só volumes de negócio: tabelas marcadoras de área (nunca dic/logs/cp_*).
        // Preferir dbo quando existem homónimos noutros esquemas.
        var topByRows = tables.Values
            .Where(t => t.RowCount > 0)
            .Where(t => roleByTable.ContainsKey(t.Name))
            .Where(t => !IsInfrastructureOrMetadataTable(t.Name))
            .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(t =>
                             t.Schema.Equals(TableIdentity.DefaultSchema, StringComparison.OrdinalIgnoreCase))
                         ?? g.First())
            .OrderByDescending(t => t.RowCount)
            .ThenByDescending(t => t.SizeKb)
            .Take(8)
            .Select(t =>
            {
                var role = roleByTable[t.Name];
                return new VolumeHotspot(
                    TableIdentity.Display(t.Schema, t.Name),
                    role.Area,
                    t.RowCount,
                    t.SizeKb,
                    role.Role);
            })
            .ToList();

        var events = CountKind(list, ObjectKind.PhcEvent) + CountKind(list, ObjectKind.PhcWebEvent);
        var rules = CountKind(list, ObjectKind.PhcUserRule) + CountKind(list, ObjectKind.PhcWebUserRule);
        var udefs = CountKind(list, ObjectKind.PhcDefaultValue) + CountKind(list, ObjectKind.PhcWebDefaultValue);
        var campos = CountKind(list, ObjectKind.PhcCampoDefinition);
        var userFields = list.Count(o =>
            string.Equals(o.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase)
            && !DatabaseJunkHeuristics.IsUserFieldOnBackupTable(o));
        var formb = CountKind(list, ObjectKind.PhcCustomScreen);
        var ftu = CountKind(list, ObjectKind.PhcUserTsqlFunction);
        var personalizationScore =
            Math.Min(100, (events / 2) + (rules / 2) + (udefs / 3) + (campos / 2) + (userFields / 20) + (formb * 2) + (ftu * 3));

        var signals = BuildSignals(modules, topByRows, personalizationScore, events, rules, userFields, ftu);
        var alerts = BuildConsistencyAlerts(tables, list, coverages, issues);
        var (headline, narrative) = BuildNarrative(modules, topByRows, signals, personalizationScore, alerts);

        return new DatabaseUsageProfile(
            headline,
            narrative,
            modules.OrderByDescending(m => m.Signal).ThenByDescending(m => m.RowCount).ToList(),
            topByRows,
            signals,
            personalizationScore,
            "Heurística com base em volumes de tabelas marcadoras e personalizações. Não substitui análise funcional nem afirma o sector com certeza.",
            alerts);
    }

    private static IReadOnlyList<ConsistencyAlert> BuildConsistencyAlerts(
        IReadOnlyDictionary<string, Tbl> tables,
        IEnumerable<TechnicalObjectRecord> objects,
        IReadOnlyList<OperationCoverage>? coverages,
        IReadOnlyList<CollectionIssue>? issues)
    {
        var alerts = new List<ConsistencyAlert>();
        var tablesComplete = DashboardSourceCompleteness.TablesInventoryCompleteEnough(coverages);

        foreach (var (parent, child, join) in OneToOneExtensions)
        {
            if (!TableIdentity.TryResolveShortName(tables, parent, out var p)
                || !TableIdentity.TryResolveShortName(tables, child, out var c))
            {
                continue;
            }

            if (c.RowCount <= 0 && p.RowCount <= 0)
            {
                continue;
            }

            if (c.RowCount > p.RowCount)
            {
                var extra = c.RowCount - p.RowCount;
                var parentLabel = TableIdentity.Display(p.Schema, p.Name);
                var childLabel = TableIdentity.Display(c.Schema, c.Name);
                if (!tablesComplete)
                {
                    alerts.Add(new ConsistencyAlert(
                        ConsistencyAlertSeverity.Inconclusive,
                        $"1to1.{parent}.{child}.coverage_incomplete",
                        $"1:1 {parentLabel}/{childLabel} — recolha de tabelas incompleta",
                        $"Há indício de mais linhas em {childLabel} ({c.RowCount:N0}) do que em {parentLabel} ({p.RowCount:N0}), " +
                        "mas a inventariação de tabelas não está completa (Partial/Failed/Skipped). " +
                        "Não concluir inconsistência até nova recolha bem-sucedida.",
                        parentLabel,
                        childLabel,
                        p.RowCount,
                        c.RowCount));
                }
                else
                {
                    alerts.Add(new ConsistencyAlert(
                        ConsistencyAlertSeverity.Warning,
                        $"1to1.{parent}.{child}.rowcount_indication",
                        $"Indício 1:1 — mais linhas em {childLabel} do que em {parentLabel}",
                        $"Esperado 1:1 ({join}). {childLabel} tem {c.RowCount:N0} linhas e {parentLabel} tem {p.RowCount:N0} " +
                        $"(+{extra:N0} no filho). Diferença de contagens é apenas um indício; " +
                        "não prova órfãos sem validação efectiva da correspondência.",
                        parentLabel,
                        childLabel,
                        p.RowCount,
                        c.RowCount));
                }
            }
        }

        alerts.AddRange(BuildOrphanPhysicalUserFieldAlerts(objects, coverages, issues));

        return alerts
            .OrderByDescending(a => a.Severity == ConsistencyAlertSeverity.Error)
            .ThenByDescending(a => a.Severity == ConsistencyAlertSeverity.Warning)
            .ThenByDescending(a => a.ChildRows - a.ParentRows)
            .ToList();
    }

    /// <summary>
    /// Colunas físicas <c>u_*</c> sem ficha correspondente em <c>dbo.campos</c>
    /// (Campos do Utilizador). Campos virtuais (destino 2) não registam coluna física.
    /// </summary>
    private static IEnumerable<ConsistencyAlert> BuildOrphanPhysicalUserFieldAlerts(
        IEnumerable<TechnicalObjectRecord> objects,
        IReadOnlyList<OperationCoverage>? coverages,
        IReadOnlyList<CollectionIssue>? issues)
    {
        var list = objects as IList<TechnicalObjectRecord> ?? objects.ToList();
        if (!DashboardSourceCompleteness.CamposSourceCompleteEnoughForOrphanConclusion(list, coverages, issues))
        {
            var pendingPhysical = list.Count(o =>
                string.Equals(o.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase)
                && !DatabaseJunkHeuristics.IsUserFieldOnBackupTable(o));
            if (pendingPhysical == 0)
            {
                yield break;
            }

            yield return new ConsistencyAlert(
                ConsistencyAlertSeverity.Inconclusive,
                "user_fields.physical_without_campos.coverage_incomplete",
                "Colunas u_* vs dbo.campos — recolha incompleta",
                $"Existem {pendingPhysical:N0} coluna(s) física(s) u_*, mas a recolha de dbo.campos " +
                "falhou, ficou parcial ou não materializou fichas apesar da tabela ter linhas. " +
                "Não concluir órfãos até a fonte Campos do Utilizador estar completa.",
                "campos",
                "sys.columns",
                0,
                pendingPhysical);
            yield break;
        }

        var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in list)
        {
            if (!string.Equals(o.Kind, ObjectKind.PhcCampoDefinition, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryReadCampoPhysicalKey(o.SummaryJson, out var key))
            {
                continue;
            }

            registered.Add(key);
        }

        var orphans = new List<string>();
        foreach (var o in list)
        {
            if (!string.Equals(o.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (DatabaseJunkHeuristics.IsUserFieldOnBackupTable(o))
            {
                continue;
            }

            var qualifiedTable = DatabaseJunkHeuristics.TryUserFieldParentQualifiedName(o);
            var column = o.Name?.Trim();
            if (string.IsNullOrWhiteSpace(qualifiedTable) || string.IsNullOrWhiteSpace(column))
            {
                continue;
            }

            // Chaves de dbo.campos usam nome de tabela PHC (sem schema); comparar também pelo short name.
            if (!TableIdentity.TryParseQualified(qualifiedTable, out var schema, out var shortTable))
            {
                shortTable = qualifiedTable;
                schema = TableIdentity.DefaultSchema;
            }

            var keyShort = $"{shortTable}.{column}";
            var keyQualified = $"{schema}.{shortTable}.{column}";
            if (!registered.Contains(keyShort) && !registered.Contains(keyQualified))
            {
                orphans.Add(TableIdentity.Display(schema, shortTable) + "." + column);
            }
        }

        if (orphans.Count == 0)
        {
            yield break;
        }

        orphans.Sort(StringComparer.OrdinalIgnoreCase);
        var sample = string.Join(", ", orphans.Take(8));
        if (orphans.Count > 8)
        {
            sample += $" (+{orphans.Count - 8:N0})";
        }

        yield return new ConsistencyAlert(
            ConsistencyAlertSeverity.Warning,
            "user_fields.physical_without_campos",
            "Colunas u_* sem registo em Campos do Utilizador",
            $"Existem {orphans.Count:N0} coluna(s) física(s) u_* que não constam em dbo.campos " +
            $"(Campos do Utilizador do PHC). Exemplos: {sample}. " +
            "Indício de campos criados directamente na BD ou ficha PHC em falta.",
            "campos",
            "sys.columns",
            registered.Count,
            orphans.Count);
    }

    private static bool TryReadCampoPhysicalKey(string? summaryJson, out string key)
    {
        key = "";
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(summaryJson);
            var root = doc.RootElement;
            var tabela = ReadJsonString(root, "tabela");
            var nomecampo = ReadJsonString(root, "nomecampo");
            var destino = ReadJsonString(root, "destino");

            // Destino 2 — Virtual: não exige coluna física u_*.
            if (!string.IsNullOrWhiteSpace(destino)
                && (destino.StartsWith("2", StringComparison.Ordinal)
                    || destino.Contains("Virtual", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(tabela) || string.IsNullOrWhiteSpace(nomecampo))
            {
                return false;
            }

            var physical = nomecampo.StartsWith("u_", StringComparison.OrdinalIgnoreCase)
                ? nomecampo
                : "u_" + nomecampo;
            key = $"{tabela.Trim()}.{physical.Trim()}";
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadJsonString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var s = el.GetString();
        return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    }

    private static List<string> BuildSignals(
        IReadOnlyList<ModuleUsageItem> modules,
        IReadOnlyList<VolumeHotspot> top,
        int personalizationScore,
        int events,
        int rules,
        int userFields,
        int ftu)
    {
        var signals = new List<string>();
        ModuleUsageItem? M(string area) => modules.FirstOrDefault(x => x.Area == area);

        var fat = M("Faturação");
        var dos = M("Dossiers internos");
        var stk = M("Stocks");
        var ctb = M("Contabilidade");
        var venc = M("Vencimentos / RH");
        var prod = M("Produção / Manufactor");
        var tes = M("Tesouraria / CC");

        if (dos is { Signal: ModuleUsageSignal.Active } && fat is { Signal: ModuleUsageSignal.Active })
        {
            if (dos.RowCount > fat.RowCount * 1.5)
            {
                signals.Add("Volume de dossiers internos claramente acima da faturação — operação documental interna intensa.");
            }
            else if (fat.RowCount > dos.RowCount * 1.5)
            {
                signals.Add("Volume de faturação acima dos dossiers — perfil mais comercial/faturação.");
            }
            else
            {
                signals.Add("Faturação e dossiers com volumes relevantes em paralelo.");
            }
        }

        if (stk is { Signal: ModuleUsageSignal.Active, RowCount: > 0 })
        {
            signals.Add("Stocks activos (artigos/movimentos) — gestão de inventário em uso.");
        }

        if (ctb is { Signal: ModuleUsageSignal.Active })
        {
            signals.Add("Indício de contabilidade com movimento nas tabelas marcadoras.");
        }
        else if (ctb is { Signal: ModuleUsageSignal.PresentEmpty })
        {
            signals.Add("Tabelas de contabilidade presentes mas sem volume — módulo instalado/pouco usado ou dados noutro sítio.");
        }

        if (venc is { Signal: ModuleUsageSignal.Active })
        {
            signals.Add("Indício de vencimentos/RH (marcadores presentes com volume). Confirmar no PHC.");
        }

        if (prod is { Signal: ModuleUsageSignal.Active })
        {
            signals.Add("Indício de produção/Manufactor — compatível com operação industrial/fabril.");
        }
        else if (dos is { Signal: ModuleUsageSignal.Active } && stk is { Signal: ModuleUsageSignal.Active }
                 && dos.RowCount > 50_000)
        {
            signals.Add("Dossiers + stocks com volume alto — perfil operacional/industrial possível, sem confirmação de Manufactor.");
        }

        if (tes is { Signal: ModuleUsageSignal.Active })
        {
            signals.Add("Tesouraria/conta corrente com movimento.");
        }

        if (personalizationScore >= 40 || userFields >= 80 || events + rules >= 40 || ftu >= 5)
        {
            signals.Add("Personalização elevada (eventos/regras/u_*/T-SQL) — instalação muito adaptada ou com integrações.");
        }
        else if (personalizationScore >= 15)
        {
            signals.Add("Personalização moderada — configuração específica do cliente presente.");
        }

        if (top.Any(t => t.Table.StartsWith("u_", StringComparison.OrdinalIgnoreCase) && t.RowCount > 10_000))
        {
            signals.Add("Tabelas u_* com volume alto — dados de desenvolvimento/integração à medida.");
        }

        if (signals.Count == 0)
        {
            signals.Add("Volumes baixos ou marcadores insuficientes para um perfil forte.");
        }

        return signals;
    }

    private static (string Headline, string Narrative) BuildNarrative(
        IReadOnlyList<ModuleUsageItem> modules,
        IReadOnlyList<VolumeHotspot> top,
        IReadOnlyList<string> signals,
        int personalizationScore,
        IReadOnlyList<ConsistencyAlert> alerts)
    {
        var active = modules.Where(m => m.Signal == ModuleUsageSignal.Active).OrderByDescending(m => m.RowCount).ToList();
        var headline = active.Count == 0
            ? "Perfil de utilização pouco conclusivo (pouco volume nos marcadores PHC)."
            : $"Perfil dominante: {string.Join(" + ", active.Take(3).Select(a => a.Area))}.";

        var conclusive = alerts.Count(a => a.Severity is ConsistencyAlertSeverity.Error or ConsistencyAlertSeverity.Warning);
        var inconclusive = alerts.Count(a => a.Severity == ConsistencyAlertSeverity.Inconclusive);
        if (conclusive > 0)
        {
            headline = $"{conclusive} alerta(s) de inconsistência · {headline}";
        }
        else if (inconclusive > 0)
        {
            headline = $"{inconclusive} aviso(s) inconclusivo(s) · {headline}";
        }

        var sb = new StringBuilder();
        if (active.Count > 0)
        {
            sb.Append("Com base nos volumes das tabelas marcadoras, esta instalação sugere utilização activa em ");
            sb.Append(string.Join(", ", active.Take(4).Select(a => a.Area.ToLowerInvariant())));
            sb.Append('.');
        }
        else
        {
            sb.Append("Não há volume suficiente nas tabelas marcadoras para classificar o uso principal.");
        }

        if (top.Count > 0)
        {
            sb.Append(" Maiores volumes: ");
            sb.Append(string.Join(", ", top.Take(5).Select(t => $"{t.Table} ({t.RowCount:N0} linhas)")));
            sb.Append('.');
        }

        if (personalizationScore >= 25)
        {
            sb.Append($" Intensidade de personalização estimada: {personalizationScore}/100.");
        }

        if (alerts.Count > 0)
        {
            sb.Append(' ');
            sb.Append(alerts[0].Title);
            sb.Append('.');
        }
        else if (signals.Count > 0)
        {
            sb.Append(' ');
            sb.Append(signals[0]);
        }

        return (headline, sb.ToString());
    }

    private static int CountKind(IEnumerable<TechnicalObjectRecord> objects, string kind) =>
        objects.Count(o => string.Equals(o.Kind, kind, StringComparison.OrdinalIgnoreCase));

    private static string FormatSize(long sizeKb)
    {
        if (sizeKb < 1024)
        {
            return $"{sizeKb:N0} KB";
        }

        var mb = sizeKb / 1024.0;
        if (mb < 1024)
        {
            return $"{mb:0.#} MB";
        }

        return $"{mb / 1024.0:0.##} GB";
    }

    private sealed class Tbl
    {
        public string Schema { get; init; } = TableIdentity.DefaultSchema;
        public string Name { get; init; } = "";
        public string QualifiedKey => TableIdentity.Qualify(Schema, Name);
        public long RowCount { get; set; }
        public long SizeKb { get; set; }
        public bool IsMsShipped { get; set; }
    }

    private static Tbl? ParseTable(TechnicalObjectRecord record)
    {
        if (!TableIdentity.TryFromRecord(record, out var schema, out var name))
        {
            return null;
        }

        var t = new Tbl { Schema = schema, Name = name };
        if (string.IsNullOrWhiteSpace(record.SummaryJson))
        {
            return t;
        }

        try
        {
            using var doc = JsonDocument.Parse(record.SummaryJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("isMsShipped", out var ms))
            {
                t.IsMsShipped = ms.ValueKind == JsonValueKind.True
                    || (ms.ValueKind == JsonValueKind.String && ms.GetString() is "true" or "1");
            }

            t.RowCount = ReadLong(root, "rowCount") ?? 0;
            t.SizeKb = ReadLong(root, "sizeKb") ?? ReadLong(root, "reservedKb") ?? 0;
        }
        catch
        {
            // ignore
        }

        return t;
    }

    private static long? ReadLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var el))
        {
            return null;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number when el.TryGetInt64(out var n) => n,
            JsonValueKind.String when long.TryParse(el.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var n) => n,
            _ => null
        };
    }
}
