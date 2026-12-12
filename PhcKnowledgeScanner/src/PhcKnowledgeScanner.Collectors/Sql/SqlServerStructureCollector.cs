using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;
using PhcKnowledgeScanner.Abstractions.Progress;
using PhcKnowledgeScanner.Collectors.Coverage;

namespace PhcKnowledgeScanner.Collectors.Sql;

/// <summary>
/// Collector de estrutura SQL Server (apenas leitura). Não interpreta significado PHC.
/// </summary>
public sealed class SqlServerStructureCollector : ICollector
{
    public const string CollectorId = "sql.server.structure";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public string Id => CollectorId;
    public string DisplayName => "Estrutura SQL Server";
    public IReadOnlyList<DeclaredCapability> DeclaredCapabilities => ScannerCapabilityCatalog.ForSqlServerStructure;

    public async Task<CollectorCapability> ProbeAsync(ScanContext context, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(context.SqlConnectionString))
        {
            return new CollectorCapability(false, "Connection string SQL em falta no contexto.");
        }

        try
        {
            await using var connection = new SqlConnection(context.SqlConnectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT 1;";
            _ = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return new CollectorCapability(true);
        }
        catch (Exception ex)
        {
            return new CollectorCapability(false, "Não foi possível abrir ligação SQL: " + ex.Message);
        }
    }

    public async Task<CollectorResult> CollectAsync(ScanContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context.Workspace);

        var sw = Stopwatch.StartNew();
        var issues = new List<CollectionIssue>();
        var collectedAt = DateTimeOffset.UtcNow;
        var objectCount = 0;
        // Artefactos ficam no workspace em disco; não acumular bytes em memória (BD PHC grandes).

        await using var connection = new SqlConnection(context.SqlConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var tracker = new OperationCoverageTracker(issues, context.ExecutionProgress);
        var caps = DeclaredCapabilities.ToDictionary(c => c.OperationId, StringComparer.OrdinalIgnoreCase);

        async Task Report(string message)
        {
            context.Progress?.Report(new ScanProgressEvent(
                "collector.running",
                Id,
                DisplayName,
                message,
                objectCount,
                objectCount,
                issues.Count(i => i.Severity == CollectionIssueSeverity.Warning),
                issues.Count(i => i.Severity == CollectionIssueSeverity.Error),
                null,
                sw.Elapsed));
            await Task.CompletedTask;
        }

        await tracker.RunAsync(
                caps[KnownOperations.SqlDatabase],
                () => CollectDatabaseAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.SqlTablesInventory],
                () => CollectAllTablesAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.SqlPrimaryKeys],
                () => CollectPrimaryKeysAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.SqlForeignKeys],
                () => CollectForeignKeysAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.SqlViews],
                () => CollectViewsAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.SqlProcedures],
                () => CollectProceduresAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        var triggerScope = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["parentScope"] = "tables",
            ["tableNameFilter"] = "none",
            ["dmlViewTriggers"] = "excluded",
            ["ddlTriggers"] = "excluded",
            ["eventSource"] = "sys.trigger_events",
            ["includesInsteadOf"] = "true",
            ["definitionCapture"] = "attempted",
            ["completeness"] = "unknown",
            ["metadataVisibility"] = "not_verified"
        };
        await tracker.RunAsync(
                caps[KnownOperations.SqlTriggers],
                () => CollectTriggersAsync(connection, context, collectedAt, issues, triggerScope, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                triggerScope)
            .ConfigureAwait(false);

        foreach (var issue in issues)
        {
            await context.Workspace.AddIssueAsync(Id, issue, cancellationToken).ConfigureAwait(false);
        }

        var status = issues.Any(i => i.Severity == CollectionIssueSeverity.Error)
            ? (objectCount > 0 ? CollectorStatus.Partial : CollectorStatus.Failed)
            : issues.Any(i => i.Severity == CollectionIssueSeverity.Warning)
                ? CollectorStatus.SucceededWithWarnings
                : CollectorStatus.Succeeded;

        return new CollectorResult(Id, status, Array.Empty<CollectedArtifact>(), issues, sw.Elapsed, tracker.Coverages);
    }

    private static async Task CollectDatabaseAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT DB_NAME(), CAST(DB_ID() AS int), CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Version'));";
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                var summary = JsonSerializer.Serialize(new
                {
                    name,
                    databaseId = reader.IsDBNull(1) ? (int?)null : Convert.ToInt32(reader.GetValue(1)),
                    versionProperty = reader.IsDBNull(2) ? null : reader.GetString(2)
                }, JsonOptions);

                await context.Workspace!.UpsertObjectAsync(new TechnicalObjectRecord(
                    $"db:{name}",
                    ObjectKind.Database,
                    name,
                    null,
                    null,
                    CollectorId,
                    null,
                    summary,
                    collectedAt), ct).ConfigureAwait(false);
                bump();
                await report($"Base de dados: {name}").ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.database", "Não foi possível recolher metadados da base de dados.", ex));
        }
    }

    private static async Task CollectAllTablesAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 120;
            // Inventário completo de tabelas físicas — leve (sem colunas/índices/constraints aqui).
            cmd.CommandText =
                """
                SELECT
                    s.name AS schema_name,
                    t.name AS table_name,
                    t.object_id,
                    t.type_desc,
                    t.is_ms_shipped,
                    t.create_date,
                    t.modify_date,
                    (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = t.object_id) AS column_count,
                    (SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = t.object_id AND c.name LIKE N'u[_]%') AS user_field_count,
                    ISNULL((
                        SELECT SUM(ps.row_count)
                        FROM sys.dm_db_partition_stats ps
                        WHERE ps.object_id = t.object_id AND ps.index_id IN (0, 1)
                    ), 0) AS row_count,
                    ISNULL((
                        SELECT SUM(a.total_pages)
                        FROM sys.partitions p
                        INNER JOIN sys.allocation_units a ON p.partition_id = a.container_id
                        WHERE p.object_id = t.object_id AND p.index_id IN (0, 1)
                    ), 0) * 8 AS size_kb
                FROM sys.tables t
                INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                ORDER BY s.name, t.name;
                """;

            var dicTables = await LoadInstallationDicTableNamesAsync(connection, issues, report, ct)
                .ConfigureAwait(false);
            var hasDic = dicTables.Count > 0;

            var tableRecords = new List<TechnicalObjectRecord>();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [TableInventoryClassification.SqlSystem] = 0,
                [TableInventoryClassification.CandidateCustom] = 0,
                [TableInventoryClassification.ApplicationOrUnknown] = 0
            };
            var missingFromDic = 0;

            await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var schema = reader.GetString(0);
                    var name = reader.GetString(1);
                    var sqlObjectId = reader.GetInt32(2);
                    var typeDesc = reader.IsDBNull(3) ? null : reader.GetString(3);
                    var isMsShipped = !reader.IsDBNull(4) && reader.GetBoolean(4);
                    var createDate = reader.IsDBNull(5) ? (DateTime?)null : reader.GetDateTime(5);
                    var modifyDate = reader.IsDBNull(6) ? (DateTime?)null : reader.GetDateTime(6);
                    var columnCount = reader.IsDBNull(7) ? 0 : Convert.ToInt32(reader.GetValue(7));
                    var userFieldCount = reader.IsDBNull(8) ? 0 : Convert.ToInt32(reader.GetValue(8));
                    var rowCount = reader.IsDBNull(9) ? 0L : Convert.ToInt64(reader.GetValue(9));
                    var sizeKb = reader.IsDBNull(10) ? 0L : Convert.ToInt64(reader.GetValue(10));
                    var classification = TableInventoryClassification.Classify(isMsShipped, name);
                    counts[classification] = counts.GetValueOrDefault(classification) + 1;

                    // dbo.dic lista nomes sem schema (PHC standard em dbo).
                    // Não marcar tabelas noutros esquemas como "fora do dic" por homónimos.
                    bool? inDic = null;
                    if (hasDic
                        && !isMsShipped
                        && schema.Equals(TableIdentity.DefaultSchema, StringComparison.OrdinalIgnoreCase))
                    {
                        inDic = dicTables.Contains(name);
                        if (inDic == false)
                        {
                            missingFromDic++;
                        }
                    }

                    var summary = JsonSerializer.Serialize(new
                    {
                        objectId = sqlObjectId,
                        typeDesc,
                        isMsShipped,
                        classification,
                        namePrefixU = TableInventoryClassification.IsCandidateCustomName(name),
                        columnCount,
                        userFieldCount,
                        rowCount,
                        sizeKb,
                        createDate = createDate?.ToString("O"),
                        modifyDate = modifyDate?.ToString("O"),
                        inInstallationDictionary = inDic,
                        dictionarySource = hasDic ? "dbo.dic" : null
                    }, JsonOptions);

                    tableRecords.Add(new TechnicalObjectRecord(
                        TableInventoryClassification.BuildObjectId(schema, name),
                        ObjectKind.Table,
                        name,
                        schema,
                        null,
                        CollectorId,
                        null,
                        summary,
                        collectedAt));
                }
            }

            if (hasDic)
            {
                var dicJson = JsonSerializer.Serialize(
                    dicTables.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList(),
                    JsonOptions);
                var dicArtifact = await context.Workspace!.SaveArtifactAsync(
                    CollectorId,
                    "phc/dic/installation-tables.json",
                    Encoding.UTF8.GetBytes(dicJson),
                    "application/json",
                    new Dictionary<string, string> { ["encoding"] = "utf-8", ["source"] = "dbo.dic" },
                    ct).ConfigureAwait(false);

                await context.Workspace.UpsertObjectAsync(
                    new TechnicalObjectRecord(
                        "phc.data_dictionary:dbo.dic",
                        ObjectKind.PhcDataDictionary,
                        "dbo.dic",
                        "dbo",
                        null,
                        CollectorId,
                        dicArtifact,
                        JsonSerializer.Serialize(new
                        {
                            source = "dbo.dic",
                            tableCount = dicTables.Count,
                            physicalTablesMissingFromDic = missingFromDic
                        }, JsonOptions),
                        collectedAt),
                    ct).ConfigureAwait(false);
                bump();
            }

            if (tableRecords.Count == 0)
            {
                // Distinguir "catálogo consultado, 0 tabelas" de falha de permissões (catch abaixo).
                issues.Add(new CollectionIssue(
                    CollectionIssueSeverity.Warning,
                    "sql.tables.catalog_empty",
                    "A consulta a sys.tables/sys.schemas devolveu 0 tabelas. Confirmar permissões VIEW DEFINITION / acesso ao catálogo."));
                await report("Tabelas físicas: 0 (catálogo vazio — ver aviso).").ConfigureAwait(false);
                return;
            }

            const int batchSize = 500;
            for (var offset = 0; offset < tableRecords.Count; offset += batchSize)
            {
                var batch = tableRecords.Skip(offset).Take(batchSize).ToList();
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                for (var i = 0; i < batch.Count; i++)
                {
                    bump();
                }

                await report($"Tabelas físicas materializadas: {Math.Min(offset + batch.Count, tableRecords.Count)}/{tableRecords.Count}...")
                    .ConfigureAwait(false);
            }

            await report(
                    $"Tabelas físicas: {tableRecords.Count} encontradas e materializadas "
                    + $"(sql_system={counts[TableInventoryClassification.SqlSystem]}, "
                    + $"candidate_custom={counts[TableInventoryClassification.CandidateCustom]}, "
                    + $"application_or_unknown={counts[TableInventoryClassification.ApplicationOrUnknown]}"
                    + (hasDic
                        ? $", dic={dicTables.Count}, fora_do_dic={missingFromDic}"
                        : ", dic=n/d")
                    + ").")
                .ConfigureAwait(false);

            // Sinal só para o Dashboard: não incrementa a cobertura de tabelas nem
            // entra no Object Index / ZIP (ver DashboardLocalAnalysis).
            await CollectStockDimensionSignalsAsync(
                    connection,
                    context,
                    collectedAt,
                    issues,
                    bump: static () => { },
                    report,
                    ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue(
                "sql.tables.catalog",
                "Não foi possível consultar o inventário de tabelas (sys.tables/sys.schemas). Possível falta de permissões.",
                ex));
        }
    }

    /// <summary>
    /// Sinais de utilização de cores, tamanhos e lotes (grelha SX / catálogos SGC·SGT / movimentos SL).
    /// Apenas SELECT; ignora tabelas ou colunas em falta.
    /// </summary>
    private static async Task CollectStockDimensionSignalsAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            var sxCor = await ExistsNonEmptyStringAsync(connection, "sx", "cor", ct).ConfigureAwait(false);
            var sxTam = await ExistsNonEmptyStringAsync(connection, "sx", "tam", ct).ConfigureAwait(false);
            var sgcHasRows = await ExistsAnyRowAsync(connection, "sgc", ct).ConfigureAwait(false);
            var sgtHasRows = await ExistsAnyRowAsync(connection, "sgt", ct).ConfigureAwait(false);
            var slLote = await ExistsNonEmptyStringAsync(connection, "sl", "lote", ct).ConfigureAwait(false);
            var stUsaLote = await ExistsTruthyBitAsync(connection, "st", "usalote", ct).ConfigureAwait(false);

            var colors = BuildDimensionProbe(
                valuePresent: sxCor,
                catalogPresent: sgcHasRows,
                valueSource: "SX.cor",
                catalogSource: "SGC");
            var sizes = BuildDimensionProbe(
                valuePresent: sxTam,
                catalogPresent: sgtHasRows,
                valueSource: "SX.tam",
                catalogSource: "SGT");
            var lots = BuildLotsProbe(slLote, stUsaLote);

            var summary = JsonSerializer.Serialize(new
            {
                sourceNote = "Probe EXISTS/TOP 1: SX.cor/tam, SGC/SGT, SL.lote, ST.usalote.",
                colors = new { state = colors.State, evidence = colors.Evidence },
                sizes = new { state = sizes.State, evidence = sizes.Evidence },
                lots = new { state = lots.State, evidence = lots.Evidence },
                raw = new
                {
                    sxCorFilled = sxCor,
                    sxTamFilled = sxTam,
                    sgcHasRows,
                    sgtHasRows,
                    slLoteFilled = slLote,
                    stUsaLote
                }
            }, JsonOptions);

            await context.Workspace!.UpsertObjectAsync(
                new TechnicalObjectRecord(
                    StockDimensionAnalytics.ObjectId,
                    ObjectKind.PhcStockDimensions,
                    "stock_dimensions",
                    "dbo",
                    null,
                    CollectorId,
                    null,
                    summary,
                    collectedAt),
                ct).ConfigureAwait(false);
            bump();

            await report(
                    $"Dimensões stock: cores={colors.State}, tamanhos={sizes.State}, lotes={lots.State}.")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue(
                "sql.tables.stock_dimensions",
                "Não foi possível avaliar utilização de cores/tamanhos/lotes.",
                ex));
            await report("Dimensões stock: falha no probe.").ConfigureAwait(false);
        }
    }

    private readonly record struct DimensionProbeResult(string State, string Evidence);

    private static DimensionProbeResult BuildDimensionProbe(
        bool? valuePresent,
        bool? catalogPresent,
        string valueSource,
        string catalogSource)
    {
        if (valuePresent is null && catalogPresent is null)
        {
            return new DimensionProbeResult(
                "absent",
                $"Sem {valueSource.Split('.')[0]} nem {catalogSource} na instalação.");
        }

        // Utilização efectiva = valores preenchidos; catálogo sozinho = só configuração.
        if (valuePresent is true)
        {
            var parts = new List<string> { $"{valueSource} com valor não vazio" };
            if (catalogPresent is true)
            {
                parts.Add($"{catalogSource} com pelo menos uma linha");
            }

            return new DimensionProbeResult("detected", string.Join(" · ", parts) + ".");
        }

        if (catalogPresent is true)
        {
            return new DimensionProbeResult(
                "configured",
                $"{catalogSource} com pelo menos uma linha · {valueSource} sem valores (ou não avaliado).");
        }

        var present = new List<string>();
        if (valuePresent is not null)
        {
            present.Add($"{valueSource} sem valores");
        }

        if (catalogPresent is not null)
        {
            present.Add($"{catalogSource} vazio");
        }

        return new DimensionProbeResult("not_used", string.Join(" · ", present) + ".");
    }

    private static DimensionProbeResult BuildLotsProbe(bool? slLote, bool? stUsaLote)
    {
        if (slLote is null && stUsaLote is null)
        {
            return new DimensionProbeResult(
                "absent",
                "Sem SL.lote nem ST.usalote na instalação.");
        }

        // Movimentos com lote = utilização; só ST.usalote = configuração de artigos.
        if (slLote is true)
        {
            var parts = new List<string> { "SL.lote com valor não vazio" };
            if (stUsaLote is true)
            {
                parts.Add("ST.usalote activo");
            }

            return new DimensionProbeResult("detected", string.Join(" · ", parts) + ".");
        }

        if (stUsaLote is true)
        {
            return new DimensionProbeResult(
                "configured",
                "ST.usalote activo · SL.lote sem valores (ou não avaliado).");
        }

        var present = new List<string>();
        if (slLote is not null)
        {
            present.Add("SL.lote sem valores");
        }

        if (stUsaLote is not null)
        {
            present.Add("ST.usalote sem artigos activos");
        }

        return new DimensionProbeResult("not_used", string.Join(" · ", present) + ".");
    }

    /// <returns><c>true</c>/<c>false</c> se a coluna existe; <c>null</c> se a tabela/coluna não existir.</returns>
    private static async Task<bool?> ExistsNonEmptyStringAsync(
        SqlConnection connection,
        string table,
        string column,
        CancellationToken ct)
    {
        if (!await ColumnExistsAsync(connection, table, column, ct).ConfigureAwait(false))
        {
            return null;
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 120;
        cmd.CommandText =
            $"""
             SELECT CASE
               WHEN EXISTS (
                 SELECT 1
                 FROM dbo.[{EscapeIdent(table)}] WITH (NOLOCK)
                 WHERE NULLIF(LTRIM(RTRIM(CONVERT(nvarchar(4000), [{EscapeIdent(column)}]))), N'') IS NOT NULL
               ) THEN CAST(1 AS bit)
               ELSE CAST(0 AS bit)
             END;
             """;
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is null or DBNull ? false : Convert.ToBoolean(result);
    }

    /// <returns><c>true</c>/<c>false</c> se a tabela existe; <c>null</c> se a tabela não existir.</returns>
    private static async Task<bool?> ExistsAnyRowAsync(
        SqlConnection connection,
        string table,
        CancellationToken ct)
    {
        if (!await TableExistsAsync(connection, table, ct).ConfigureAwait(false))
        {
            return null;
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 120;
        cmd.CommandText =
            $"""
             SELECT CASE
               WHEN EXISTS (
                 SELECT 1
                 FROM dbo.[{EscapeIdent(table)}] WITH (NOLOCK)
               ) THEN CAST(1 AS bit)
               ELSE CAST(0 AS bit)
             END;
             """;
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is null or DBNull ? false : Convert.ToBoolean(result);
    }

    /// <returns><c>true</c>/<c>false</c> se a coluna existe; <c>null</c> se a tabela/coluna não existir.</returns>
    private static async Task<bool?> ExistsTruthyBitAsync(
        SqlConnection connection,
        string table,
        string column,
        CancellationToken ct)
    {
        if (!await ColumnExistsAsync(connection, table, column, ct).ConfigureAwait(false))
        {
            return null;
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 120;
        cmd.CommandText =
            $"""
             SELECT CASE
               WHEN EXISTS (
                 SELECT 1
                 FROM dbo.[{EscapeIdent(table)}] WITH (NOLOCK)
                 WHERE CONVERT(int, [{EscapeIdent(column)}]) <> 0
               ) THEN CAST(1 AS bit)
               ELSE CAST(0 AS bit)
             END;
             """;
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is null or DBNull ? false : Convert.ToBoolean(result);
    }

    private static async Task<bool> TableExistsAsync(
        SqlConnection connection,
        string table,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT CASE WHEN OBJECT_ID(@name, N'U') IS NULL THEN 0 ELSE 1 END;
            """;
        cmd.Parameters.AddWithValue("@name", "dbo." + table);
        var exists = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        return exists == 1;
    }

    private static async Task<bool> ColumnExistsAsync(
        SqlConnection connection,
        string table,
        string column,
        CancellationToken ct)
    {
        if (!await TableExistsAsync(connection, table, ct).ConfigureAwait(false))
        {
            return false;
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT CASE WHEN COL_LENGTH(@table, @column) IS NULL THEN 0 ELSE 1 END;
            """;
        cmd.Parameters.AddWithValue("@table", "dbo." + table);
        cmd.Parameters.AddWithValue("@column", column);
        var exists = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        return exists == 1;
    }

    private static string EscapeIdent(string name) =>
        name.Replace("]", "]]", StringComparison.Ordinal);


    /// <summary>
    /// Tabelas declaradas no dicionário de dados PHC da instalação (<c>dbo.dic.tabela</c>).
    /// </summary>
    private static async Task<HashSet<string>> LoadInstallationDicTableNamesAsync(
        SqlConnection connection,
        List<CollectionIssue> issues,
        Func<string, Task> report,
        CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            await using (var existsCmd = connection.CreateCommand())
            {
                existsCmd.CommandText =
                    """
                    SELECT CASE WHEN OBJECT_ID(N'dbo.dic', N'U') IS NULL THEN 0 ELSE 1 END;
                    """;
                var exists = Convert.ToInt32(await existsCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                if (exists == 0)
                {
                    issues.Add(new CollectionIssue(
                        CollectionIssueSeverity.Warning,
                        "sql.tables.dic_missing",
                        "dbo.dic não encontrado — não é possível cruzar tabelas físicas com o dicionário da instalação."));
                    await report("Dicionário dbo.dic: ausente.").ConfigureAwait(false);
                    return set;
                }
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 120;
            cmd.CommandText =
                """
                SELECT DISTINCT RTRIM(tabela) AS tabela
                FROM dbo.dic WITH (NOLOCK)
                WHERE NULLIF(LTRIM(RTRIM(tabela)), N'') IS NOT NULL;
                """;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var name = reader.IsDBNull(0) ? null : reader.GetString(0);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    set.Add(name.Trim());
                }
            }

            await report($"Dicionário dbo.dic: {set.Count} tabela(s) distintas.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue(
                "sql.tables.dic",
                "Não foi possível ler o dicionário de dados (dbo.dic) da instalação.",
                ex));
            await report("Dicionário dbo.dic: falha na leitura.").ConfigureAwait(false);
        }

        return set;
    }

    private static async Task CollectPrimaryKeysAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText = SqlKeyInventory.PrimaryKeysSql;

            // objectId → acumulador (colunas por ordinal)
            var map = new Dictionary<string, (
                string Schema,
                string Table,
                string PkName,
                int UniqueIndexId,
                List<(string Name, int Ordinal)> Columns)>(StringComparer.OrdinalIgnoreCase);

            await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    var schema = reader.GetString(0);
                    var table = reader.GetString(1);
                    var pkName = reader.GetString(2);
                    var indexId = reader.GetInt32(3);
                    var columnName = reader.GetString(4);
                    var ordinal = Convert.ToInt32(reader.GetValue(5));
                    var objectId = SqlKeyInventory.BuildPrimaryKeyObjectId(schema, table, pkName);
                    if (!map.TryGetValue(objectId, out var entry))
                    {
                        entry = (schema, table, pkName, indexId, []);
                        map[objectId] = entry;
                    }

                    entry.Columns.Add((columnName, ordinal));
                }
            }

            var batch = new List<TechnicalObjectRecord>(Math.Min(1000, map.Count));
            var custom = 0;
            var standard = 0;
            foreach (var entry in map.Values.OrderBy(e => e.Schema, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(e => e.Table, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(e => e.PkName, StringComparer.OrdinalIgnoreCase))
            {
                var ordered = entry.Columns.OrderBy(c => c.Ordinal).ToList();
                batch.Add(SqlKeyInventory.CreatePrimaryKey(
                    entry.Schema,
                    entry.Table,
                    entry.PkName,
                    entry.UniqueIndexId,
                    ordered,
                    collectedAt));
                bump();
                if (TableInventoryClassification.IsCandidateCustomName(entry.Table))
                {
                    custom++;
                }
                else
                {
                    standard++;
                }

                if (batch.Count >= 1000)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Chaves primárias processadas: {custom + standard}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report(
                    $"Chaves primárias: {map.Count} "
                    + $"(application_or_system≈{standard}, candidate_custom={custom}).")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.primary_keys", "Não foi possível recolher chaves primárias.", ex));
        }
    }

    private static async Task CollectForeignKeysAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText = SqlKeyInventory.ForeignKeysSql;

            var map = new Dictionary<string, (
                string Schema,
                string Table,
                string Fk,
                string RefSchema,
                string RefTable,
                string? DeleteAction,
                string? UpdateAction,
                List<(string Parent, string Referenced, int Ordinal)> Cols)>(StringComparer.OrdinalIgnoreCase);

            await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    ct.ThrowIfCancellationRequested();
                    var schema = reader.GetString(0);
                    var table = reader.GetString(1);
                    var fk = reader.GetString(2);
                    var objectId = SqlKeyInventory.BuildForeignKeyObjectId(schema, table, fk);
                    if (!map.TryGetValue(objectId, out var entry))
                    {
                        entry = (
                            schema,
                            table,
                            fk,
                            reader.GetString(3),
                            reader.GetString(4),
                            reader.IsDBNull(8) ? null : reader.GetString(8),
                            reader.IsDBNull(9) ? null : reader.GetString(9),
                            []);
                        map[objectId] = entry;
                    }

                    entry.Cols.Add((
                        reader.GetString(5),
                        reader.GetString(6),
                        Convert.ToInt32(reader.GetValue(7))));
                }
            }

            var batch = new List<TechnicalObjectRecord>(Math.Min(500, map.Count));
            var parentCustom = 0;
            var parentStandard = 0;
            foreach (var entry in map.Values.OrderBy(e => e.Schema, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(e => e.Table, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(e => e.Fk, StringComparer.OrdinalIgnoreCase))
            {
                var ordered = entry.Cols.OrderBy(c => c.Ordinal).ToList();
                batch.Add(SqlKeyInventory.CreateForeignKey(
                    entry.Schema,
                    entry.Table,
                    entry.Fk,
                    entry.RefSchema,
                    entry.RefTable,
                    ordered,
                    collectedAt,
                    entry.DeleteAction,
                    entry.UpdateAction));
                bump();
                if (TableInventoryClassification.IsCandidateCustomName(entry.Table))
                {
                    parentCustom++;
                }
                else
                {
                    parentStandard++;
                }

                if (batch.Count >= 500)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Chaves estrangeiras processadas: {parentCustom + parentStandard}...")
                        .ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            // 0 FKs é válido (BD sem constraints FK) — não é erro.
            await report(
                    $"Chaves estrangeiras: {map.Count} "
                    + $"(parent application_or_system≈{parentStandard}, parent candidate_custom={parentCustom}).")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.foreign_keys", "Não foi possível recolher chaves estrangeiras.", ex));
        }
    }

    private static async Task CollectViewsAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT s.name, v.name, m.definition
                FROM sys.views v
                INNER JOIN sys.schemas s ON s.schema_id = v.schema_id
                LEFT JOIN sys.sql_modules m ON m.object_id = v.object_id
                ORDER BY s.name, v.name;
                """;
            var batch = new List<TechnicalObjectRecord>(500);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var count = 0;
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var schema = reader.GetString(0);
                var name = reader.GetString(1);
                var definition = reader.IsDBNull(2) ? null : reader.GetString(2);
                string? artifactId = null;
                if (definition is not null)
                {
                    artifactId = await SaveDefinitionAsync(
                        context, $"views/{schema}.{name}.sql", definition, ct).ConfigureAwait(false);
                }
                else
                {
                    issues.Add(new CollectionIssue(
                        CollectionIssueSeverity.Warning,
                        "sql.view.definition_missing",
                        "Definição de view indisponível (possível encriptação ou permissão).",
                        $"{schema}.{name}"));
                }

                batch.Add(new TechnicalObjectRecord(
                    $"view:{schema}.{name}",
                    ObjectKind.View,
                    name,
                    schema,
                    null,
                    CollectorId,
                    artifactId,
                    null,
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 200)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Views processadas: {count}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"Views: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.views", "Não foi possível recolher views.", ex));
        }
    }

    private static async Task CollectProceduresAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 600;
            cmd.CommandText =
                """
                SELECT s.name, p.name, m.definition
                FROM sys.procedures p
                INNER JOIN sys.schemas s ON s.schema_id = p.schema_id
                LEFT JOIN sys.sql_modules m ON m.object_id = p.object_id
                ORDER BY s.name, p.name;
                """;
            var batch = new List<TechnicalObjectRecord>(500);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var count = 0;
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var schema = reader.GetString(0);
                var name = reader.GetString(1);
                var definition = reader.IsDBNull(2) ? null : reader.GetString(2);
                string? artifactId = null;
                if (definition is not null)
                {
                    artifactId = await SaveDefinitionAsync(
                        context, $"procedures/{schema}.{name}.sql", definition, ct).ConfigureAwait(false);
                }
                else
                {
                    issues.Add(new CollectionIssue(
                        CollectionIssueSeverity.Warning,
                        "sql.procedure.definition_missing",
                        "Definição de procedure indisponível (possível encriptação ou permissão).",
                        $"{schema}.{name}"));
                }

                batch.Add(new TechnicalObjectRecord(
                    $"procedure:{schema}.{name}",
                    ObjectKind.StoredProcedure,
                    name,
                    schema,
                    null,
                    CollectorId,
                    artifactId,
                    null,
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 200)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Procedures processadas: {count}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"Stored procedures: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.procedures", "Não foi possível recolher stored procedures.", ex));
        }
    }

    private static async Task CollectTriggersAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        IDictionary<string, string> coverageScope,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        try
        {
            var databaseViewDefinitionConfirmed = false;
            var isSysadmin = false;
            try
            {
                await using var visibilityCmd = connection.CreateCommand();
                visibilityCmd.CommandText =
                    """
                    SELECT
                        HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'),
                        IS_SRVROLEMEMBER(N'sysadmin');
                    """;
                await using var visibilityReader = await visibilityCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await visibilityReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    databaseViewDefinitionConfirmed = !visibilityReader.IsDBNull(0)
                        && Convert.ToInt32(visibilityReader.GetValue(0)) == 1;
                    isSysadmin = !visibilityReader.IsDBNull(1)
                        && Convert.ToInt32(visibilityReader.GetValue(1)) == 1;
                }
            }
            catch (SqlException)
            {
                // Failure to inspect permissions must not discard visible trigger rows.
                // Completeness remains unknown unless the caller is positively verified as sysadmin.
            }

            var metadataVisibilityVerified = databaseViewDefinitionConfirmed && isSysadmin;
            coverageScope["metadataVisibility"] = databaseViewDefinitionConfirmed
                ? "database_view_definition"
                : "not_verified";
            coverageScope["completeness"] = metadataVisibilityVerified ? "verified" : "unknown";

            if (!metadataVisibilityVerified)
            {
                issues.Add(new CollectionIssue(
                    CollectionIssueSeverity.Warning,
                    "sql.trigger.metadata_completeness_unverified",
                    "Não é possível provar a visibilidade integral do catálogo de triggers. VIEW DEFINITION ao nível da base de dados não exclui DENY ao nível de objetos; a completude só é confirmada para uma ligação sysadmin."));
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT
                    tr.object_id,
                    tr.parent_id,
                    ps.name AS parent_schema,
                    t.name AS parent_name,
                    COALESCE(OBJECT_SCHEMA_NAME(tr.object_id), ps.name) AS trigger_schema,
                    tr.name AS trigger_name,
                    tr.is_disabled,
                    tr.is_instead_of_trigger,
                    m.definition,
                    CASE
                        WHEN m.definition IS NULL THEN N'Unavailable'
                        WHEN DATALENGTH(m.definition) = 0 THEN N'Empty'
                        ELSE N'Available'
                    END AS definition_status,
                    STUFF((
                        SELECT N',' + te.type_desc
                        FROM sys.trigger_events te
                        WHERE te.object_id = tr.object_id
                        ORDER BY te.type_desc
                        FOR XML PATH(''), TYPE
                    ).value('.', 'nvarchar(max)'), 1, 1, N'') AS trigger_events
                FROM sys.triggers tr
                INNER JOIN sys.tables t ON t.object_id = tr.parent_id
                INNER JOIN sys.schemas ps ON ps.schema_id = t.schema_id
                LEFT JOIN sys.sql_modules m ON m.object_id = tr.object_id
                WHERE tr.parent_class_desc = N'OBJECT_OR_COLUMN'
                ORDER BY ps.name, t.name, trigger_schema, tr.name;
                """;

            var batch = new List<TechnicalObjectRecord>(500);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            var count = 0;
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var triggerObjectId = reader.GetInt32(0);
                var parentObjectId = reader.GetInt32(1);
                var parentSchema = reader.GetString(2);
                var parentName = reader.GetString(3);
                var triggerSchema = reader.IsDBNull(4) ? parentSchema : reader.GetString(4);
                var triggerName = reader.GetString(5);
                var disabled = reader.GetBoolean(6);
                var insteadOf = reader.GetBoolean(7);
                var definition = reader.IsDBNull(8) ? null : reader.GetString(8);
                var definitionStatus = reader.GetString(9);
                var events = reader.IsDBNull(10)
                    ? Array.Empty<string>()
                    : reader.GetString(10)
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                string? artifactId = null;
                if (definition is not null)
                {
                    artifactId = await SaveDefinitionAsync(
                        context,
                        BuildTriggerArtifactPath(triggerSchema, triggerName, parentSchema, parentName),
                        definition,
                        ct).ConfigureAwait(false);
                }
                else
                {
                    issues.Add(new CollectionIssue(
                        CollectionIssueSeverity.Warning,
                        "sql.trigger.definition_missing",
                        "Definição de trigger indisponível; a causa não é inferida.",
                        $"{parentSchema}.{parentName}.{triggerName}"));
                }

                var summary = JsonSerializer.Serialize(new
                {
                    sqlObjectId = triggerObjectId,
                    parentObjectId,
                    parentSchema,
                    parentName,
                    triggerSchema,
                    triggerName,
                    events,
                    isDisabled = disabled,
                    isInsteadOf = insteadOf,
                    definitionStatus
                }, JsonOptions);

                batch.Add(new TechnicalObjectRecord(
                    BuildTriggerObjectId(triggerSchema, triggerName, parentSchema, parentName),
                    ObjectKind.Trigger,
                    triggerName,
                    triggerSchema,
                    $"table:{parentSchema}.{parentName}",
                    CollectorId,
                    artifactId,
                    summary,
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 200)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Triggers processadas: {count}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"Triggers DML associadas a tabelas: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("sql.triggers", "Não foi possível recolher triggers DML associadas a tabelas.", ex));
        }
    }

    private static string BuildTriggerObjectId(
        string triggerSchema,
        string triggerName,
        string parentSchema,
        string parentName)
        => "trigger:" + JsonSerializer.Serialize(
            new[] { triggerSchema, triggerName, parentSchema, parentName });

    private static string BuildTriggerArtifactPath(
        string triggerSchema,
        string triggerName,
        string parentSchema,
        string parentName)
    {
        // Keep paths short and deterministic even for four maximum-length SQL identifiers.
        // JSON array serialization preserves tuple boundaries before hashing.
        var identity = JsonSerializer.SerializeToUtf8Bytes(
            new[] { triggerSchema, triggerName, parentSchema, parentName });
        var digest = Convert.ToHexString(SHA256.HashData(identity)).ToLowerInvariant();
        return $"triggers/trigger-{digest}.sql";
    }

    private static async Task<string> SaveDefinitionAsync(
        ScanContext context,
        string relativePath,
        string definition,
        CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(definition);
        return await context.Workspace!.SaveArtifactAsync(
            CollectorId,
            relativePath,
            bytes,
            "text/sql",
            new Dictionary<string, string> { ["encoding"] = "utf-8" },
            ct).ConfigureAwait(false);
    }

    private static CollectionIssue Issue(string code, string message, Exception ex, string? objectName = null) =>
        new(
            CollectionIssueSeverity.Error,
            code,
            message,
            objectName,
            ex.GetType().Name + ": " + ex.Message);
}
