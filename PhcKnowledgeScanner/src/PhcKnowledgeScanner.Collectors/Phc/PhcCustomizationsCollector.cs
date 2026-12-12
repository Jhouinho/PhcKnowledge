using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;
using PhcKnowledgeScanner.Abstractions.Inventory;
using PhcKnowledgeScanner.Abstractions.Progress;
using PhcKnowledgeScanner.Collectors.Coverage;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Recolhe personalizações PHC (regras, eventos, valores por defeito, etc.).
/// Contrato de campos/SQL alinhado com <c>PhcCustomizationCodeExport/CaptureExporter.cs</c>.
/// </summary>
public sealed class PhcCustomizationsCollector : ICollector
{
    public const string CollectorId = "phc.customizations";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public string Id => CollectorId;
    public string DisplayName => "Personalizações PHC";
    public IReadOnlyList<DeclaredCapability> DeclaredCapabilities => ScannerCapabilityCatalog.ForPhcCustomizations;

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

            // Pelo menos uma tabela-core de personalização Desktop.
            await using var cmd = connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES
                WHERE TABLE_SCHEMA = N'dbo'
                  AND TABLE_NAME IN (N'brule', N'eventos', N'udefs');
                """;
            var count = Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
            if (count == 0)
            {
                return new CollectorCapability(false, "Tabelas PHC de personalização (brule/eventos/udefs) não encontradas.");
            }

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

        Task<bool> Exists(string table) => TableExistsAsync(connection, table, cancellationToken);

        await tracker.RunAsync(
                caps[KnownOperations.PhcBrule],
                () => CollectBruleAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcEbrule],
                () => Exists("ebrule"),
                () => CollectEbruleAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.ebrule")
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.PhcTeclas],
                () => CollectTeclasAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.PhcUdefs],
                () => CollectUdefsAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcEudefs],
                () => Exists("eudefs"),
                () => CollectEudefsAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.eudefs")
            .ConfigureAwait(false);
        await tracker.RunAsync(
                caps[KnownOperations.PhcEventos],
                () => CollectEventosAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount)
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcEeventos],
                () => Exists("eeventos"),
                () => CollectEeventosAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.eeventos")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcUserFields],
                () => Exists("campos"),
                () => CollectCamposAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.campos")
            .ConfigureAwait(false);
        // sys.columns só é considerado completo quando a conta SQL tem
        // VIEW DEFINITION efetivo ao nível da base de dados. Sem essa garantia,
        // o SQL Server pode ocultar metadados sem provocar erro na consulta.
        var hasDatabaseViewDefinition = await HasDatabaseViewDefinitionPermissionAsync(
            connection, cancellationToken).ConfigureAwait(false);
        var physicalUserFieldsScope = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["source"] = "sys.columns",
            ["completeness"] = hasDatabaseViewDefinition ? "complete" : "unknown"
        };

        await tracker.RunAsync(
                caps[KnownOperations.PhcUserFields],
                async () =>
                {
                    if (!hasDatabaseViewDefinition)
                    {
                        issues.Add(new CollectionIssue(
                            CollectionIssueSeverity.Warning,
                            "phc.user_fields.metadata_visibility_limited",
                            "Não foi possível comprovar visibilidade completa dos metadados SQL; a recolha de u_* será considerada inconclusiva.",
                            Detail: "VIEW DEFINITION ao nível da base de dados não exclui DENY ao nível de objetos; só uma ligação sysadmin permite confirmar visibilidade global.",
                            OperationId: KnownOperations.PhcUserFields));
                    }

                    await CollectUserFieldsAsync(
                        connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken)
                        .ConfigureAwait(false);
                },
                () => objectCount,
                physicalUserFieldsScope)
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcEscr],
                () => Exists("escr"),
                () => CollectEscrAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.escr")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcJsu],
                () => Exists("jsu"),
                () => CollectJsuAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.jsu")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcCssjs],
                () => Exists("cssjs"),
                () => CollectCssjsAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.cssjs")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcFormc],
                () => Exists("formc"),
                () => CollectFormcHiddenAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.formc")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcFormb],
                () => Exists("formb"),
                () => CollectFormbAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.formb")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcPdu],
                () => Exists("pdu"),
                () => CollectPduAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.pdu")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcPdup],
                () => Exists("pdup"),
                () => CollectPdupAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.pdup")
            .ConfigureAwait(false);
        await tracker.RunOptionalAsync(
                caps[KnownOperations.PhcFtu],
                () => Exists("ftu"),
                () => CollectFtuAsync(connection, context, collectedAt, issues, () => objectCount++, Report, cancellationToken),
                () => objectCount,
                "dbo.ftu")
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

    private static async Task CollectBruleAsync(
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
            var cols = await GetColumnNamesAsync(connection, "brule", ct).ConfigureAwait(false);
            var hasNo = cols.Contains("no");
            var hasOrdem = cols.Contains("ordem");
            var hasGrau = cols.Contains("grau");
            var hasProg = cols.Contains("pdescricao") || cols.Contains("programa");
            var progCol = cols.Contains("pdescricao") ? "pdescricao" : "programa";
            var hasFiltro = cols.Contains("filtro");
            var hasMapas = cols.Contains("mapas") || cols.Contains("mapdef");
            var mapasCol = cols.Contains("mapas") ? "mapas" : "mapdef";

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                $"""
                SELECT RTRIM(brulestamp) AS stamp, RTRIM(ISNULL(tabela,'')) AS tabela,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(mensagem,'') AS nvarchar(max)) AS mensagem,
                       CAST(ISNULL(descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(inactivo,0) AS inactivo,
                       {(hasNo ? "ISNULL(no,0)" : "CAST(NULL AS int)")} AS no_interno,
                       {(hasOrdem ? "ISNULL(ordem,0)" : "CAST(NULL AS int)")} AS ordem,
                       {(hasGrau ? "ISNULL(grau,0)" : "CAST(NULL AS int)")} AS grau,
                       {(hasProg ? $"ISNULL({progCol},0)" : "CAST(NULL AS bit)")} AS programa,
                       {(hasFiltro ? "ISNULL(filtro,0)" : "CAST(NULL AS bit)")} AS filtro,
                       {(hasMapas ? $"ISNULL({mapasCol},0)" : "CAST(NULL AS bit)")} AS mapas
                FROM dbo.brule
                ORDER BY tabela, {(hasOrdem ? "ordem," : "")} brulestamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var tabela = S(reader, 1);
                var expressao = S(reader, 2);
                var mensagem = S(reader, 3);
                var descricao = S(reader, 4);
                var inactivo = reader.GetValue(5)?.ToString() ?? "0";
                if (string.IsNullOrWhiteSpace(expressao))
                {
                    continue;
                }

                var noInterno = FormatNoInterno(S(reader, 6));
                var ordem = hasOrdem ? FormatNoInterno(S(reader, 7)) ?? S(reader, 7) : null;
                var grau = hasGrau ? reader.GetValue(8) : null;
                var programa = hasProg ? reader.GetValue(9) : null;
                var filtro = hasFiltro ? reader.GetValue(10) : null;
                var mapas = hasMapas ? reader.GetValue(11) : null;

                var body = PhcUserRulePresentation.BuildBody(
                    "Desktop",
                    stamp,
                    tabela,
                    descricao,
                    mensagem,
                    inactivo,
                    expressao,
                    noInterno: noInterno,
                    ordem: ordem,
                    grau: grau,
                    programa: programa,
                    filtro: filtro,
                    mapas: mapas);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/brule/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var display = !string.IsNullOrWhiteSpace(descricao)
                    ? descricao
                    : !string.IsNullOrWhiteSpace(mensagem) ? mensagem : stamp;
                batch.Add(new TechnicalObjectRecord(
                    $"phc.brule:{stamp}",
                    ObjectKind.PhcUserRule,
                    PhcActivityState.WithInactiveSuffix(display, inactivo),
                    string.IsNullOrWhiteSpace(tabela) ? null : tabela,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "brule",
                        stamp,
                        tabela,
                        descricao,
                        mensagem,
                        grau = PhcUserRulePresentation.FormatGrau(grau),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"brule: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.brule", "Não foi possível recolher brule.", ex));
        }
    }

    private static async Task CollectEbruleAsync(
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
                SELECT RTRIM(ebrulestamp) AS stamp,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(mensagem,'') AS nvarchar(max)) AS mensagem,
                       CAST(ISNULL(descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(grau,0) AS grau,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.ebrule
                ORDER BY tabela, ecran, ordem, ebrulestamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var tabela = S(reader, 1);
                var ecran = S(reader, 2);
                var expressao = S(reader, 3);
                var mensagem = S(reader, 4);
                var descricao = S(reader, 5);
                var grau = reader.GetValue(6);
                var inactivo = reader.GetValue(7)?.ToString() ?? "0";
                if (string.IsNullOrWhiteSpace(expressao))
                {
                    continue;
                }

                var body = PhcUserRulePresentation.BuildBody(
                    "Web",
                    stamp,
                    tabela,
                    descricao,
                    mensagem,
                    inactivo,
                    expressao,
                    ecran: ecran,
                    grau: grau);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/ebrule/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var display = !string.IsNullOrWhiteSpace(descricao)
                    ? descricao
                    : !string.IsNullOrWhiteSpace(mensagem) ? mensagem : stamp;
                batch.Add(new TechnicalObjectRecord(
                    $"phc.ebrule:{stamp}",
                    ObjectKind.PhcWebUserRule,
                    PhcActivityState.WithInactiveSuffix(display, inactivo),
                    string.IsNullOrWhiteSpace(tabela) ? ecran : tabela,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "ebrule",
                        stamp,
                        tabela,
                        ecran,
                        descricao,
                        grau = PhcUserRulePresentation.FormatGrau(grau),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"ebrule: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.ebrule", "Não foi possível recolher ebrule.", ex));
        }
    }

    private static async Task CollectTeclasAsync(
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
            if (!await TableExistsAsync(connection, "ti", ct).ConfigureAwait(false)
                || !await TableExistsAsync(connection, "tc", ct).ConfigureAwait(false))
            {
                await report("teclas: tabelas ti/tc ausentes (ignorado).").ConfigureAwait(false);
                return;
            }

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT RTRIM(ti.tistamp) AS tistamp,
                       RTRIM(ISNULL(tc.ecran,'')) AS ecran,
                       RTRIM(ISNULL(ti.teclas,'')) AS teclas,
                       CAST(ISNULL(ti.retorno,'') AS nvarchar(max)) AS retorno,
                       CAST(ISNULL(ti.descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(ti.inactivo,0) AS inactivo
                FROM dbo.ti
                INNER JOIN dbo.tc ON ti.tcstamp = tc.tcstamp
                ORDER BY tc.ecran, ti.teclas, ti.tistamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var ecran = S(reader, 1);
                var teclas = S(reader, 2);
                var retorno = S(reader, 3);
                var descricao = S(reader, 4);
                var inactivo = reader.GetValue(5)?.ToString() ?? "0";
                if (string.IsNullOrWhiteSpace(retorno))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("* TECLA (ti.retorno)");
                body.AppendLine($"* tistamp: {stamp}");
                body.AppendLine($"* ecran: {ecran}");
                body.AppendLine($"* teclas: {teclas}");
                body.AppendLine($"* descricao: {descricao}");
                body.AppendLine($"* estado: {PhcActivityState.ToEstado(inactivo)}");
                body.AppendLine($"* inactivo: {(PhcActivityState.IsInactive(inactivo) ? "True" : "False")}");
                body.AppendLine();
                body.AppendLine(retorno.TrimEnd());
                body.AppendLine();

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/teclas/{Sanitize(stamp)}.prg", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(descricao)
                    ? (string.IsNullOrWhiteSpace(teclas) ? stamp : teclas)
                    : descricao;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.tecla:{stamp}",
                    ObjectKind.PhcHotkey,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(ecran) ? null : ecran,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new { source = "ti", stamp, ecran, teclas, inactivo, estado = PhcActivityState.ToEstado(inactivo) }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"teclas: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.teclas", "Não foi possível recolher teclas (ti/tc).", ex));
        }
    }

    private static async Task CollectUdefsAsync(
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
                SELECT RTRIM(udefsstamp) AS stamp,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       RTRIM(ISNULL(campo,'')) AS campo,
                       CAST(ISNULL(descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(tipo,0) AS tipo,
                       CAST(ISNULL(xbase,'') AS nvarchar(max)) AS xbase,
                       CAST(ISNULL(transact,'') AS nvarchar(max)) AS transact,
                       CAST(ISNULL(defsql,'') AS nvarchar(max)) AS defsql,
                       CAST(ISNULL(valorc,'') AS nvarchar(max)) AS valorc,
                       ISNULL(quando,0) AS quando,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.udefs
                ORDER BY tabela, campo, udefsstamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var tabela = S(reader, 1);
                var campo = S(reader, 2);
                var descricao = S(reader, 3);
                var tipo = reader.GetValue(4)?.ToString() ?? "0";
                var xbase = S(reader, 5);
                var transact = S(reader, 6);
                var defsql = S(reader, 7);
                var valorc = S(reader, 8);
                var quando = reader.GetValue(9)?.ToString() ?? "0";
                var inactivo = reader.GetValue(10)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(xbase)
                    && string.IsNullOrWhiteSpace(transact)
                    && string.IsNullOrWhiteSpace(valorc)
                    && string.IsNullOrWhiteSpace(defsql))
                {
                    continue;
                }

                var body = PhcDefaultValuePresentation.BuildBody(
                    "Desktop",
                    stamp,
                    tabela,
                    campo,
                    descricao,
                    tipo,
                    quando,
                    inactivo,
                    valorc,
                    xbase,
                    transact,
                    defsql);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/udefs/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var name = !string.IsNullOrWhiteSpace(descricao)
                    ? descricao
                    : string.IsNullOrWhiteSpace(campo) ? stamp : $"{tabela}.{campo}".Trim('.');
                batch.Add(new TechnicalObjectRecord(
                    $"phc.udefs:{stamp}",
                    ObjectKind.PhcDefaultValue,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(tabela) ? null : tabela,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "udefs",
                        stamp,
                        tabela,
                        campo,
                        descricao,
                        tipo = PhcDefaultValuePresentation.FormatTipo(tipo),
                        quando = PhcDefaultValuePresentation.FormatQuando(quando),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"udefs: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.udefs", "Não foi possível recolher udefs.", ex));
        }
    }

    private static async Task CollectEudefsAsync(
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
                SELECT RTRIM(eudefsstamp) AS stamp,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       RTRIM(ISNULL(campo,'')) AS campo,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       CAST(ISNULL(descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(tipo,0) AS tipo,
                       CAST(ISNULL(expvb,'') AS nvarchar(max)) AS expvb,
                       CAST(ISNULL(transact,'') AS nvarchar(max)) AS transact,
                       CAST(ISNULL(valorc,'') AS nvarchar(max)) AS valorc,
                       ISNULL(quando,0) AS quando,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.eudefs
                ORDER BY tabela, campo, eudefsstamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var tabela = S(reader, 1);
                var campo = S(reader, 2);
                var ecran = S(reader, 3);
                var descricao = S(reader, 4);
                var tipo = reader.GetValue(5)?.ToString() ?? "0";
                var expvb = S(reader, 6);
                var transact = S(reader, 7);
                var valorc = S(reader, 8);
                var quando = reader.GetValue(9)?.ToString() ?? "0";
                var inactivo = reader.GetValue(10)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(expvb)
                    && string.IsNullOrWhiteSpace(transact)
                    && string.IsNullOrWhiteSpace(valorc))
                {
                    continue;
                }

                var body = PhcDefaultValuePresentation.BuildBody(
                    "Web",
                    stamp,
                    tabela,
                    campo,
                    descricao,
                    tipo,
                    quando,
                    inactivo,
                    valorc,
                    expvb,
                    transact,
                    defsql: null,
                    ecran: ecran);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/eudefs/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var name = !string.IsNullOrWhiteSpace(descricao)
                    ? descricao
                    : string.IsNullOrWhiteSpace(campo) ? stamp : $"{tabela}.{campo}".Trim('.');
                batch.Add(new TechnicalObjectRecord(
                    $"phc.eudefs:{stamp}",
                    ObjectKind.PhcWebDefaultValue,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(tabela) ? ecran : tabela,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "eudefs",
                        stamp,
                        tabela,
                        campo,
                        ecran,
                        descricao,
                        tipo = PhcDefaultValuePresentation.FormatTipo(tipo),
                        quando = PhcDefaultValuePresentation.FormatQuando(quando),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"eudefs: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.eudefs", "Não foi possível recolher eudefs.", ex));
        }
    }

    private static async Task CollectEventosAsync(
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
            var cols = await GetColumnNamesAsync(connection, "eventos", ct).ConfigureAwait(false);
            var hasNo = cols.Contains("no");
            var hasOrdem = cols.Contains("ordem");
            var hasObs = cols.Contains("obs") || cols.Contains("observacoes");
            var obsCol = cols.Contains("observacoes") ? "observacoes" : "obs";

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                $"""
                SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), eventosstamp)), N',', N'.') AS stamp,
                       CAST(ISNULL(resumo,'') AS nvarchar(max)) AS resumo,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       RTRIM(ISNULL(qevento,'')) AS qevento,
                       ISNULL(reacao,0) AS reacao,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(econdicao,'') AS nvarchar(max)) AS econdicao,
                       CAST(ISNULL(condicao,'') AS nvarchar(max)) AS condicao,
                       ISNULL(pdescricao,0) AS pdescricao,
                       ISNULL(inactivo,0) AS inactivo,
                       {(hasNo ? "CONVERT(nvarchar(40), ISNULL(no,0))" : "N''")} AS nointerno,
                       {(hasOrdem ? "CONVERT(nvarchar(40), ISNULL(ordem,0))" : "N''")} AS ordem,
                       {(hasObs ? $"CAST(ISNULL({obsCol},'') AS nvarchar(max))" : "N''")} AS observacoes
                FROM dbo.eventos
                ORDER BY ecran, qevento, resumo
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var resumo = S(reader, 1);
                var ecran = S(reader, 2);
                var qevento = S(reader, 3);
                var reacao = reader.GetValue(4);
                var expressao = S(reader, 5);
                var econdicao = S(reader, 6);
                var condicao = S(reader, 7);
                var pdescricao = reader.GetValue(8);
                var inactivo = reader.GetValue(9);
                var noInterno = FormatNoInterno(S(reader, 10));
                var ordem = S(reader, 11);
                var observacoes = S(reader, 12);

                if (string.IsNullOrWhiteSpace(expressao)
                    && string.IsNullOrWhiteSpace(econdicao)
                    && string.IsNullOrWhiteSpace(condicao))
                {
                    continue;
                }

                var body = PhcEventPresentation.BuildBody(
                    "Desktop",
                    stamp,
                    resumo,
                    ecran,
                    qevento,
                    reacao,
                    pdescricao,
                    inactivo,
                    expressao,
                    econdicao,
                    condicao,
                    noInterno,
                    string.IsNullOrWhiteSpace(ordem) ? null : ordem,
                    string.IsNullOrWhiteSpace(observacoes) ? null : observacoes);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/eventos/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(resumo)
                    ? (string.IsNullOrWhiteSpace(qevento) ? stamp : qevento)
                    : resumo;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.event:{stamp}",
                    ObjectKind.PhcEvent,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(ecran) ? null : ecran,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "eventos",
                        stamp,
                        ecran,
                        qevento,
                        reacao = PhcEventPresentation.FormatReacao(reacao),
                        noInterno,
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"eventos: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.eventos", "Não foi possível recolher eventos.", ex));
        }
    }

    private static async Task CollectEeventosAsync(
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
            var cols = await GetColumnNamesAsync(connection, "eeventos", ct).ConfigureAwait(false);
            var hasNo = cols.Contains("no");
            var hasOrdem = cols.Contains("ordem");
            var hasObs = cols.Contains("obs") || cols.Contains("observacoes");
            var obsCol = cols.Contains("observacoes") ? "observacoes" : "obs";

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                $"""
                SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), eeventosstamp)), N',', N'.') AS stamp,
                       CAST(ISNULL(resumo,'') AS nvarchar(max)) AS resumo,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       RTRIM(ISNULL(qevento,'')) AS qevento,
                       ISNULL(reacao,0) AS reacao,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(econdicao,'') AS nvarchar(max)) AS econdicao,
                       CAST(ISNULL(condicao,'') AS nvarchar(max)) AS condicao,
                       ISNULL(pdescricao,0) AS pdescricao,
                       ISNULL(inactivo,0) AS inactivo,
                       {(hasNo ? "CONVERT(nvarchar(40), ISNULL(no,0))" : "N''")} AS nointerno,
                       {(hasOrdem ? "CONVERT(nvarchar(40), ISNULL(ordem,0))" : "N''")} AS ordem,
                       {(hasObs ? $"CAST(ISNULL({obsCol},'') AS nvarchar(max))" : "N''")} AS observacoes
                FROM dbo.eeventos
                ORDER BY ecran, qevento, resumo
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var resumo = S(reader, 1);
                var ecran = S(reader, 2);
                var qevento = S(reader, 3);
                var reacao = reader.GetValue(4);
                var expressao = S(reader, 5);
                var econdicao = S(reader, 6);
                var condicao = S(reader, 7);
                var pdescricao = reader.GetValue(8);
                var inactivo = reader.GetValue(9);
                var noInterno = FormatNoInterno(S(reader, 10));
                var ordem = S(reader, 11);
                var observacoes = S(reader, 12);

                if (string.IsNullOrWhiteSpace(expressao)
                    && string.IsNullOrWhiteSpace(econdicao)
                    && string.IsNullOrWhiteSpace(condicao))
                {
                    continue;
                }

                var body = PhcEventPresentation.BuildBody(
                    "Web",
                    stamp,
                    resumo,
                    ecran,
                    qevento,
                    reacao,
                    pdescricao,
                    inactivo,
                    expressao,
                    econdicao,
                    condicao,
                    noInterno,
                    string.IsNullOrWhiteSpace(ordem) ? null : ordem,
                    string.IsNullOrWhiteSpace(observacoes) ? null : observacoes);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/eeventos/{Sanitize(stamp)}.prg", body, ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(resumo)
                    ? (string.IsNullOrWhiteSpace(qevento) ? stamp : qevento)
                    : resumo;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.web_event:{stamp}",
                    ObjectKind.PhcWebEvent,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(ecran) ? null : ecran,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "eeventos",
                        stamp,
                        ecran,
                        qevento,
                        reacao = PhcEventPresentation.FormatReacao(reacao),
                        noInterno,
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"eeventos: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.eeventos", "Não foi possível recolher eeventos.", ex));
        }
    }

    /// <summary>
    /// Definições do ecrã PHC «Campos do Utilizador» (<c>dbo.campos</c>).
    /// </summary>
    private static async Task CollectCamposAsync(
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
            var cols = await GetColumnNamesAsync(connection, "campos", ct).ConfigureAwait(false);
            var hasDestino = cols.Contains("destino");
            var hasInactivo = cols.Contains("inactivo") || cols.Contains("inativo");
            var inactCol = cols.Contains("inactivo") ? "inactivo" : "inativo";
            var hasComp = cols.Contains("tamanho") || cols.Contains("comprimento") || cols.Contains("size");
            var compCol = cols.Contains("tamanho") ? "tamanho"
                : cols.Contains("comprimento") ? "comprimento" : "size";
            var hasDec = cols.Contains("decimais");
            var hasPicture = cols.Contains("picture");
            var hasVisivel = cols.Contains("visivel") || cols.Contains("vgrelha") || cols.Contains("visivgrelha");
            var visCol = cols.Contains("visivel") ? "visivel"
                : cols.Contains("vgrelha") ? "vgrelha" : "visivgrelha";
            var modoCol = cols.Contains("modovis") ? "modovis"
                : cols.Contains("modo") ? "modo" : null;

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                $"""
                SELECT RTRIM(camposstamp) AS stamp,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       RTRIM(ISNULL(nomecampo,'')) AS nomecampo,
                       CAST(ISNULL(titulo,'') AS nvarchar(max)) AS titulo,
                       CAST(ISNULL(tipo,'') AS nvarchar(max)) AS tipo,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(valores,'') AS nvarchar(max)) AS valores,
                       {(hasDestino ? "ISNULL(destino,0)" : "CAST(NULL AS int)")} AS destino,
                       {(hasInactivo ? $"ISNULL({inactCol},0)" : "CAST(0 AS int)")} AS inactivo,
                       {(hasComp ? $"ISNULL({compCol},0)" : "CAST(NULL AS int)")} AS comprimento,
                       {(hasDec ? "ISNULL(decimais,0)" : "CAST(NULL AS int)")} AS decimais,
                       {(hasPicture ? "CAST(ISNULL(picture,'') AS nvarchar(max))" : "CAST('' AS nvarchar(max))")} AS picture,
                       {(hasVisivel ? $"ISNULL({visCol},0)" : "CAST(NULL AS bit)")} AS visivel,
                       {(modoCol is null ? "CAST('' AS nvarchar(max))" : $"CAST(ISNULL({modoCol},'') AS nvarchar(max))")} AS modo
                FROM dbo.campos
                ORDER BY tabela, nomecampo, camposstamp
                """;

            var batch = new List<TechnicalObjectRecord>(200);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var tabela = S(reader, 1);
                var nomecampo = S(reader, 2);
                var titulo = S(reader, 3);
                var tipo = S(reader, 4);
                var expressao = S(reader, 5);
                var valores = S(reader, 6);
                var destino = hasDestino ? reader.GetValue(7) : null;
                var inactivo = reader.GetValue(8)?.ToString() ?? "0";
                var comprimento = hasComp ? reader.GetValue(9) : null;
                var decimais = hasDec ? reader.GetValue(10) : null;
                var picture = S(reader, 11);
                var visivel = hasVisivel ? reader.GetValue(12) : null;
                var modo = S(reader, 13);

                if (string.IsNullOrWhiteSpace(tabela) && string.IsNullOrWhiteSpace(nomecampo))
                {
                    continue;
                }

                var body = PhcUserFieldPresentation.BuildCamposBody(
                    stamp,
                    tabela,
                    nomecampo,
                    titulo,
                    destino,
                    inactivo,
                    tipo,
                    comprimento,
                    decimais,
                    picture,
                    expressao,
                    valores,
                    visivel,
                    string.IsNullOrWhiteSpace(modo) ? null : modo);

                var artifactId = await SaveDefinitionAsync(
                    context,
                    $"phc/campos/{Sanitize(stamp)}.txt",
                    body,
                    ct).ConfigureAwait(false);

                var display = !string.IsNullOrWhiteSpace(titulo)
                    ? $"{tabela}.{titulo}"
                    : $"{tabela}.{nomecampo}".Trim('.');
                batch.Add(new TechnicalObjectRecord(
                    $"phc.campo:{stamp}",
                    ObjectKind.PhcCampoDefinition,
                    PhcActivityState.WithInactiveSuffix(
                        string.IsNullOrWhiteSpace(display) ? stamp : display,
                        inactivo),
                    string.IsNullOrWhiteSpace(tabela) ? null : tabela,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "campos",
                        stamp,
                        tabela,
                        nomecampo,
                        titulo,
                        destino = PhcUserFieldPresentation.FormatDestino(destino),
                        tipo = PhcUserFieldPresentation.FormatTipoCampo(tipo),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Campos do utilizador (dbo.campos): {count}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"Campos do utilizador (dbo.campos): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.campos", "Não foi possível recolher dbo.campos.", ex));
        }
    }

    /// <summary>
    /// Campos de utilizador PHC = colunas físicas cujo nome começa por <c>u_</c>.
    /// </summary>
    private static async Task<bool> HasDatabaseViewDefinitionPermissionAsync(
        SqlConnection connection,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText =
                """
                SELECT
                    HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'),
                    IS_SRVROLEMEMBER(N'sysadmin');
                """;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return false;
            }

            var databaseViewDefinition = !reader.IsDBNull(0)
                && Convert.ToInt32(reader.GetValue(0)) == 1;
            var isSysadmin = !reader.IsDBNull(1)
                && Convert.ToInt32(reader.GetValue(1)) == 1;

            // VIEW DEFINITION ao nível da BD pode ser sobreposto por DENY
            // ao nível de um objeto. Só sysadmin permite provar visibilidade global.
            return databaseViewDefinition && isSysadmin;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Falha ao verificar permissões não pode ser interpretada como
            // prova de visibilidade completa.
            return false;
        }
    }

    private static async Task CollectUserFieldsAsync(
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
                SELECT s.name AS schema_name,
                       t.name AS table_name,
                       c.name AS column_name,
                       ty.name AS type_name,
                       c.max_length,
                       c.precision,
                       c.scale,
                       c.is_nullable,
                       c.column_id
                FROM sys.columns c
                INNER JOIN sys.tables t ON t.object_id = c.object_id
                INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
                INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
                WHERE c.name LIKE N'u[_]%'
                ORDER BY s.name, t.name, c.column_id;
                """;

            var batch = new List<TechnicalObjectRecord>(500);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var schema = reader.GetString(0);
                var table = reader.GetString(1);
                // Cópias BACKUP%/BAK* (ex.: BackUpbo300003) — não são personalizações activas.
                if (DatabaseJunkHeuristics.IsBackupPrefixTable(table))
                {
                    continue;
                }

                var colName = reader.GetString(2);
                var typeName = reader.GetString(3);
                var maxLength = reader.GetInt16(4);
                var precision = reader.GetByte(5);
                var scale = reader.GetByte(6);
                var isNullable = reader.GetBoolean(7);
                var columnId = reader.GetInt32(8);

                var summary = JsonSerializer.Serialize(new
                {
                    source = "sys.columns",
                    prefix = "u_",
                    schema,
                    table,
                    column = colName,
                    type = typeName,
                    maxLength,
                    precision,
                    scale,
                    isNullable,
                    columnId
                }, JsonOptions);

                var body = PhcUserFieldPresentation.BuildPhysicalBody(
                    schema, table, colName, typeName, maxLength, precision, scale, isNullable);

                var artifactId = await SaveDefinitionAsync(
                    context,
                    $"phc/user_fields/{Sanitize(schema)}_{Sanitize(table)}_{Sanitize(colName)}.txt",
                    body,
                    ct).ConfigureAwait(false);

                batch.Add(new TechnicalObjectRecord(
                    $"phc.user_field:{schema}.{table}.{colName}",
                    ObjectKind.PhcUserField,
                    colName,
                    $"{schema}.{table}",
                    $"table:{schema}.{table}",
                    CollectorId,
                    artifactId,
                    summary,
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 500)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                    await report($"Campos u_*: {count}...").ConfigureAwait(false);
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"Campos utilizador (u_*): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.user_fields", "Não foi possível recolher colunas u_*.", ex));
        }
    }

    private static async Task CollectEscrAsync(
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
                SELECT RTRIM(escrstamp) AS stamp,
                       RTRIM(ISNULL(codigo,'')) AS codigo,
                       CAST(ISNULL(resumo,'') AS nvarchar(max)) AS resumo,
                       CAST(ISNULL(expressao,'') AS nvarchar(max)) AS expressao,
                       CAST(ISNULL(cmen,'') AS nvarchar(max)) AS cmen,
                       CAST(ISNULL(cmenhtml,'') AS nvarchar(max)) AS cmenhtml,
                       CAST(ISNULL(rurl,'') AS nvarchar(max)) AS rurl,
                       ISNULL(reacao,0) AS reacao,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.escr
                ORDER BY codigo, escrstamp
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var codigo = S(reader, 1);
                var resumo = S(reader, 2);
                var expressao = S(reader, 3);
                var cmen = S(reader, 4);
                var cmenhtml = S(reader, 5);
                var rurl = S(reader, 6);
                var reacao = reader.GetValue(7)?.ToString() ?? "0";
                var inactivo = reader.GetValue(8)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(expressao)
                    && string.IsNullOrWhiteSpace(cmen)
                    && string.IsNullOrWhiteSpace(cmenhtml))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("' ESCR (Web — Scripts Framework CS Web)");
                body.AppendLine($"' stamp: {stamp}");
                body.AppendLine($"' codigo: {codigo}");
                body.AppendLine($"' resumo: {resumo}");
                body.AppendLine($"' reacao: {reacao}");
                body.AppendLine($"' rurl: {rurl}");
                body.AppendLine($"' estado: {PhcActivityState.ToEstado(inactivo)}");
                body.AppendLine($"' inactivo: {(PhcActivityState.IsInactive(inactivo) ? "True" : "False")}");
                body.AppendLine();
                if (!string.IsNullOrWhiteSpace(expressao))
                {
                    body.AppendLine("'=== EXPRESSAO (expressao) ===");
                    body.AppendLine(expressao.TrimEnd());
                    body.AppendLine();
                }
                if (!string.IsNullOrWhiteSpace(cmen))
                {
                    body.AppendLine("'=== CMEN (cmen) ===");
                    body.AppendLine(cmen.TrimEnd());
                    body.AppendLine();
                }
                if (!string.IsNullOrWhiteSpace(cmenhtml))
                {
                    body.AppendLine("'=== CMENHTML (cmenhtml) ===");
                    body.AppendLine(cmenhtml.TrimEnd());
                    body.AppendLine();
                }

                var fileKey = string.IsNullOrWhiteSpace(codigo) ? stamp : codigo;
                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/escr/{Sanitize(fileKey)}.vb", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(codigo)
                    ? (string.IsNullOrWhiteSpace(resumo) ? stamp : resumo)
                    : codigo;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.web_script:{stamp}",
                    ObjectKind.PhcWebScript,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(resumo) ? null : resumo,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new { source = "escr", stamp, codigo, inactivo, estado = PhcActivityState.ToEstado(inactivo) }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"escr (scripts Web): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.escr", "Não foi possível recolher escr (scripts Web).", ex));
        }
    }

    private static async Task CollectJsuAsync(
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
                SELECT RTRIM(jsustamp) AS stamp,
                       CAST(ISNULL(titulo,'') AS nvarchar(max)) AS titulo,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       CAST(ISNULL(javascript,'') AS nvarchar(max)) AS javascript,
                       ISNULL(ordem,0) AS ordem,
                       ISNULL(inativo,0) AS inativo
                FROM dbo.jsu
                ORDER BY ecran, ordem, titulo, jsustamp
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var titulo = S(reader, 1);
                var ecran = S(reader, 2);
                var javascript = S(reader, 3);
                var ordem = reader.GetValue(4)?.ToString() ?? "0";
                var inativo = reader.GetValue(5)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(javascript))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("// JSU (JavaScript de Utilizador)");
                body.AppendLine($"// stamp: {stamp}");
                body.AppendLine($"// titulo: {titulo}");
                body.AppendLine($"// ecran: {ecran}");
                body.AppendLine($"// ordem: {ordem}");
                body.AppendLine($"// estado: {PhcActivityState.ToEstado(inativo)}");
                body.AppendLine($"// inativo: {(PhcActivityState.IsInactive(inativo) ? "True" : "False")}");
                body.AppendLine();
                body.AppendLine(javascript.TrimEnd());
                body.AppendLine();

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/jsu/{Sanitize(stamp)}.js", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(titulo) ? stamp : titulo;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.user_javascript:{stamp}",
                    ObjectKind.PhcUserJavascript,
                    PhcActivityState.WithInactiveSuffix(name, inativo),
                    string.IsNullOrWhiteSpace(ecran) ? null : ecran,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new { source = "jsu", stamp, ecran, inativo, estado = PhcActivityState.ToEstado(inativo) }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"jsu (JavaScript utilizador): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.jsu", "Não foi possível recolher jsu (JavaScript de utilizador).", ex));
        }
    }

    private static async Task CollectCssjsAsync(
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
                SELECT RTRIM(cssjsstamp) AS stamp,
                       RTRIM(ISNULL(codigo,'')) AS codigo,
                       CAST(ISNULL(titulo,'') AS nvarchar(max)) AS titulo,
                       RTRIM(ISNULL(tipo,'')) AS tipo,
                       CAST(ISNULL(source,'') AS nvarchar(max)) AS source,
                       CAST(ISNULL(sourcedefault,'') AS nvarchar(max)) AS sourcedefault,
                       ISNULL(inativo,0) AS inativo
                FROM dbo.cssjs
                ORDER BY tipo, codigo, cssjsstamp
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var codigo = S(reader, 1);
                var titulo = S(reader, 2);
                var tipo = S(reader, 3);
                var source = S(reader, 4);
                var sourcedefault = S(reader, 5);
                var inativo = reader.GetValue(6)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(source) && string.IsNullOrWhiteSpace(sourcedefault))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("/* CSSJS (recursos Web CSS/JS) */");
                body.AppendLine($"/* stamp: {stamp} */");
                body.AppendLine($"/* codigo: {codigo} */");
                body.AppendLine($"/* titulo: {titulo} */");
                body.AppendLine($"/* tipo: {tipo} */");
                body.AppendLine($"/* estado: {PhcActivityState.ToEstado(inativo)} */");
                body.AppendLine($"/* inativo: {(PhcActivityState.IsInactive(inativo) ? "True" : "False")} */");
                body.AppendLine();
                if (!string.IsNullOrWhiteSpace(source))
                {
                    body.AppendLine("/*=== SOURCE (source) ===*/");
                    body.AppendLine(source.TrimEnd());
                    body.AppendLine();
                }
                if (!string.IsNullOrWhiteSpace(sourcedefault))
                {
                    body.AppendLine("/*=== SOURCEDEFAULT (sourcedefault) ===*/");
                    body.AppendLine(sourcedefault.TrimEnd());
                    body.AppendLine();
                }

                var fileKey = string.IsNullOrWhiteSpace(codigo) ? stamp : codigo;
                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/cssjs/{Sanitize(fileKey)}.txt", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(titulo)
                    ? (string.IsNullOrWhiteSpace(codigo) ? stamp : codigo)
                    : titulo;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.web_cssjs:{stamp}",
                    ObjectKind.PhcWebCssJs,
                    PhcActivityState.WithInactiveSuffix(name, inativo),
                    string.IsNullOrWhiteSpace(tipo) ? null : tipo,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new { source = "cssjs", stamp, codigo, tipo, inativo, estado = PhcActivityState.ToEstado(inativo) }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"cssjs: {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.cssjs", "Não foi possível recolher cssjs.", ex));
        }
    }

    private static async Task CollectFormcHiddenAsync(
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
            var hasPduTable = await TableExistsAsync(connection, "pdu", ct).ConfigureAwait(false);
            var hasFormbTable = await TableExistsAsync(connection, "formb", ct).ConfigureAwait(false);
            var pduJoin = hasPduTable
                ? """
                  LEFT JOIN dbo.pdu AS p
                      ON REPLACE(RTRIM(CONVERT(nvarchar(40), p.pdustamp)), N',', N'.')
                       = REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.')
                  """
                : string.Empty;
            var formbJoin = hasFormbTable
                ? """
                  LEFT JOIN dbo.formb AS b
                      ON REPLACE(RTRIM(CONVERT(nvarchar(40), b.formbstamp)), N',', N'.')
                       = REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.')
                  """
                : string.Empty;
            var hasPduExpr = hasPduTable
                ? "CASE WHEN p.pdustamp IS NOT NULL THEN 1 ELSE 0 END"
                : "0";
            var hasFormbExpr = hasFormbTable
                ? "CASE WHEN b.formbstamp IS NOT NULL THEN 1 ELSE 0 END"
                : "0";
            var pduDescExpr = hasPduTable ? "RTRIM(ISNULL(p.descricao,''))" : "N''";
            var pduTabelaExpr = hasPduTable ? "RTRIM(ISNULL(p.tabela,''))" : "N''";
            var formbNomeExpr = hasFormbTable ? "RTRIM(ISNULL(b.nome,''))" : "N''";
            var formbEcrannmExpr = hasFormbTable ? "RTRIM(ISNULL(b.ecrannm,''))" : "N''";

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                $"""
                SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), f.formcstamp)), N',', N'.') AS stamp,
                       RTRIM(ISNULL(f.ecran,'')) AS ecran,
                       RTRIM(ISNULL(f.nome,'')) AS nome,
                       CAST(ISNULL(f.tag,'') AS nvarchar(max)) AS tag,
                       CAST(ISNULL(f.tvalobj,'') AS nvarchar(max)) AS tvalobj,
                       CAST(ISNULL(f.prop,'') AS nvarchar(max)) AS prop,
                       REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.') AS idustamp,
                       {hasPduExpr} AS has_pdu,
                       {hasFormbExpr} AS has_formb,
                       {pduDescExpr} AS parent_descricao,
                       {pduTabelaExpr} AS parent_tabela,
                       {formbNomeExpr} AS parent_formb_nome,
                       {formbEcrannmExpr} AS parent_ecrannm
                FROM dbo.formc AS f
                {pduJoin}
                {formbJoin}
                WHERE CAST(f.prop AS nvarchar(max)) LIKE N'%udcVisible=.F.%'
                  AND CAST(f.prop AS nvarchar(max)) LIKE N'%Xexpressao%'
                ORDER BY f.ecran, f.nome
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var ecran = S(reader, 1);
                var nome = S(reader, 2);
                var tag = S(reader, 3);
                var tvalobj = S(reader, 4);
                var prop = S(reader, 5);
                var idustamp = NormalizePhcStamp(S(reader, 6));
                var hasPdu = Convert.ToInt32(reader.GetValue(7)) == 1;
                var hasFormb = Convert.ToInt32(reader.GetValue(8)) == 1;
                var parentDescricao = S(reader, 9);
                var parentTabela = S(reader, 10);
                var parentFormbNome = S(reader, 11);
                var parentEcrannm = S(reader, 12);

                var parsed = FormcPropParser.Parse(prop);
                if (!parsed.IsHiddenWithCode)
                {
                    continue;
                }

                var parentKind = hasPdu ? "Painel de informação" : hasFormb ? "Ecrã personalizado" : null;
                var parentTitle = hasPdu
                    ? (!string.IsNullOrWhiteSpace(parentDescricao) ? parentDescricao : ecran)
                    : hasFormb
                        ? (!string.IsNullOrWhiteSpace(parentFormbNome)
                            ? parentFormbNome
                            : (!string.IsNullOrWhiteSpace(parentEcrannm) ? parentEcrannm : ecran))
                        : ecran;

                var code = FoxProFlattenedCodeFormatter.Format(parsed.Xexpressao);
                var body = new StringBuilder();
                body.AppendLine("Grelha / objecto oculto — Framework PHC (dbo.formc)");
                body.AppendLine("Origem: dbo.formc (udcVisible=.F. + Xexpressao)");
                body.AppendLine();
                body.AppendLine($"Objecto: {(string.IsNullOrWhiteSpace(nome) ? "(sem nome)" : nome)}");
                if (!string.IsNullOrWhiteSpace(parentKind))
                {
                    body.AppendLine($"Origem UI: {parentKind}");
                    body.AppendLine($"Nome da origem: {(string.IsNullOrWhiteSpace(parentTitle) ? "(n/d)" : parentTitle)}");
                }

                if (!string.IsNullOrWhiteSpace(parentTabela))
                {
                    body.AppendLine($"Tabela da origem: {parentTabela}");
                }

                body.AppendLine($"Ecrã / sysnm: {(string.IsNullOrWhiteSpace(ecran) ? "(n/d)" : ecran)}");
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    body.AppendLine($"Tag: {tag}");
                }

                if (!string.IsNullOrWhiteSpace(tvalobj))
                {
                    body.AppendLine($"tvalobj: {tvalobj}");
                }

                body.AppendLine($"Stamp: {stamp}");
                if (!string.IsNullOrWhiteSpace(idustamp))
                {
                    body.AppendLine($"Stamp da origem (idustamp): {idustamp}");
                }

                body.AppendLine($"Visível: {(parsed.UdcVisible == false ? "Não" : parsed.UdcVisible == true ? "Sim" : "(n/d)")}");
                body.AppendLine();
                body.AppendLine("--- Código (Xexpressao) ---");
                body.AppendLine(code.TrimEnd());
                body.AppendLine();

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/formc/{Sanitize(stamp)}.prg", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(nome) ? stamp : nome;
                var scope = !string.IsNullOrWhiteSpace(parentTitle) ? parentTitle : ecran;
                string? parentObjectId = null;
                if (!string.IsNullOrWhiteSpace(idustamp))
                {
                    if (hasPdu)
                    {
                        parentObjectId = $"phc.info_panel:{idustamp}";
                    }
                    else if (hasFormb)
                    {
                        parentObjectId = $"phc.custom_screen:{idustamp}";
                    }
                }

                batch.Add(new TechnicalObjectRecord(
                    $"phc.hidden_grid:{stamp}",
                    ObjectKind.PhcHiddenGrid,
                    name,
                    string.IsNullOrWhiteSpace(scope) ? null : scope,
                    parentObjectId,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "formc",
                        stamp,
                        ecran,
                        nome,
                        tag,
                        tvalobj,
                        idustamp,
                        udcVisible = parsed.UdcVisible,
                        parentKind,
                        parentTitle,
                        parentTabela,
                        parentFormbNome,
                        parentEcrannm
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"formc (grelhas ocultas): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.formc", "Não foi possível recolher grelhas ocultas (formc).", ex));
        }
    }

    private static async Task CollectFormbAsync(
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
            var formcByFormb = await LoadFormcControlsByFormbAsync(connection, report, ct)
                .ConfigureAwait(false);

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), formbstamp)), N',', N'.') AS stamp,
                       RTRIM(ISNULL(ecran,'')) AS ecran,
                       RTRIM(ISNULL(ecrannm,'')) AS ecrannm,
                       RTRIM(ISNULL(nome,'')) AS nome,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       CAST(ISNULL(descricao,'') AS nvarchar(max)) AS descricao,
                       ISNULL(defeito,0) AS defeito,
                       ISNULL(ordem,0) AS ordem,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.formb
                ORDER BY ecran, ordem, nome, formbstamp
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            var controlTotal = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var ecran = S(reader, 1);
                var ecrannm = S(reader, 2);
                var nome = S(reader, 3);
                var tabela = S(reader, 4);
                var descricao = S(reader, 5);
                var defeitoRaw = reader.GetValue(6);
                var ordem = reader.GetValue(7)?.ToString() ?? "0";
                var inactivo = reader.GetValue(8)?.ToString() ?? "0";
                var defeitoSim = IsPhcTrue(defeitoRaw);

                formcByFormb.TryGetValue(stamp, out var controls);
                controls ??= [];
                controlTotal += controls.Count;

                var body = new StringBuilder();
                body.AppendLine("Personalização de ecrã — Framework PHC (Supervisor → Ecrãs Personalizados)");
                body.AppendLine("Origem: dbo.formb + dbo.formc");
                body.AppendLine();
                body.AppendLine($"Nome: {(string.IsNullOrWhiteSpace(nome) ? "(sem nome)" : nome)}");
                body.AppendLine(
                    string.IsNullOrWhiteSpace(ecrannm)
                        ? $"Ecrã principal: {(string.IsNullOrWhiteSpace(ecran) ? "(n/d)" : ecran)}"
                        : $"Ecrã principal: {ecran} — {ecrannm}");
                body.AppendLine(
                    string.IsNullOrWhiteSpace(tabela)
                        ? "Tabela / tipo de documento: (não definido neste registo)"
                        : $"Tabela / tipo de documento: {tabela}");
                body.AppendLine(
                    string.IsNullOrWhiteSpace(descricao)
                        ? "Descrição: (vazia)"
                        : $"Descrição: {descricao}");
                body.AppendLine($"Desenho por defeito: {(defeitoSim ? "Sim" : "Não")}");
                body.AppendLine($"Ordem de activação: {ordem}");
                body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
                body.AppendLine($"Stamp: {stamp}");
                body.AppendLine();
                AppendFormcInventory(body, controls, "ecrã (formbstamp)");

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/formb/{Sanitize(stamp)}.txt", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(nome) ? stamp : nome;
                var withCode = controls.Count(c => !string.IsNullOrWhiteSpace(c.Xexpressao));
                var hidden = controls.Count(c => c.UdcVisible == false);
                batch.Add(new TechnicalObjectRecord(
                    $"phc.custom_screen:{stamp}",
                    ObjectKind.PhcCustomScreen,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(ecran) ? null : ecran,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "formb",
                        stamp,
                        ecran,
                        ecrannm,
                        nome,
                        tabela,
                        defeito = defeitoSim,
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo),
                        formcCount = controls.Count,
                        formcWithCode = withCode,
                        formcHidden = hidden
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"formb (ecrãs personalizados): {count} · controlos formc: {controlTotal}.")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.formb", "Não foi possível recolher ecrãs personalizados (formb).", ex));
        }
    }

    private sealed record FormcControlRow(
        string Stamp,
        string Nome,
        string Tag,
        string Tvalobj,
        bool? UdcVisible,
        string? Xexpressao,
        IReadOnlyDictionary<string, string> DesignProps);

    private static async Task<Dictionary<string, List<FormcControlRow>>> LoadFormcControlsByFormbAsync(
        SqlConnection connection,
        Func<string, Task> report,
        CancellationToken ct)
    {
        var map = new Dictionary<string, List<FormcControlRow>>(StringComparer.OrdinalIgnoreCase);
        if (!await TableExistsAsync(connection, "formc", ct).ConfigureAwait(false))
        {
            return map;
        }

        await report("formb: a carregar objectos FORMC das personalizações…").ConfigureAwait(false);

        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 600;
        cmd.CommandText =
            """
            SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.') AS idustamp,
                   REPLACE(RTRIM(CONVERT(nvarchar(40), f.formcstamp)), N',', N'.') AS stamp,
                   RTRIM(ISNULL(f.nome,'')) AS nome,
                   RTRIM(ISNULL(f.tag,'')) AS tag,
                   CAST(ISNULL(f.tvalobj,'') AS nvarchar(max)) AS tvalobj,
                   CAST(ISNULL(f.prop,'') AS nvarchar(max)) AS prop
            FROM dbo.formc AS f
            INNER JOIN dbo.formb AS b
                ON REPLACE(RTRIM(CONVERT(nvarchar(40), b.formbstamp)), N',', N'.')
                 = REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.')
            ORDER BY f.idustamp, f.nome, f.formcstamp
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            var idustamp = NormalizePhcStamp(S(reader, 0));
            if (string.IsNullOrWhiteSpace(idustamp))
            {
                continue;
            }

            var stamp = NormalizePhcStamp(S(reader, 1));
            var nome = S(reader, 2);
            var tag = S(reader, 3).Trim();
            var tvalobj = S(reader, 4).Trim();
            var prop = S(reader, 5);
            var parsed = FormcPropParser.Parse(prop);
            var design = FormcPropParser.ExtractDesignProps(prop);
            var row = new FormcControlRow(
                stamp,
                nome,
                tag,
                tvalobj,
                parsed.UdcVisible,
                parsed.Xexpressao,
                design);

            if (!map.TryGetValue(idustamp, out var list))
            {
                list = [];
                map[idustamp] = list;
            }

            list.Add(row);
        }

        return map;
    }

    private static void AppendFormcInventory(
        StringBuilder body,
        IReadOnlyList<FormcControlRow> controls,
        string ownerLabel = "formbstamp")
    {
        body.AppendLine("================================================================================");
        body.AppendLine($"Objectos da personalização (dbo.formc) — {controls.Count} controlo(s)");
        body.AppendLine("================================================================================");

        if (controls.Count == 0)
        {
            body.AppendLine($"(sem objectos FORMC ligados a este {ownerLabel})");
            body.AppendLine();
            return;
        }

        var withCode = controls.Count(c => !string.IsNullOrWhiteSpace(c.Xexpressao));
        var hidden = controls.Count(c => c.UdcVisible == false);
        body.AppendLine($"Resumo: {withCode} com código Xexpressao · {hidden} oculto(s) (udcVisible=.F.)");
        body.AppendLine();

        var index = 0;
        foreach (var c in controls)
        {
            index++;
            var title = string.IsNullOrWhiteSpace(c.Nome) ? c.Stamp : c.Nome;
            if (c.DesignProps.TryGetValue("Caption", out var caption)
                && !string.IsNullOrWhiteSpace(caption)
                && !caption.Equals(title, StringComparison.OrdinalIgnoreCase))
            {
                title = $"{title} — \"{caption}\"";
            }

            body.AppendLine($"[{index}] {title}");
            body.AppendLine($"    Stamp: {c.Stamp}");
            if (!string.IsNullOrWhiteSpace(c.Tag))
            {
                body.AppendLine($"    Tag: {c.Tag}");
            }

            if (!string.IsNullOrWhiteSpace(c.Tvalobj))
            {
                body.AppendLine($"    tvalobj: {c.Tvalobj}");
            }

            if (c.UdcVisible is bool visible)
            {
                body.AppendLine($"    Visível: {(visible ? "Sim" : "Não")}");
            }

            foreach (var key in new[] { "Class", "BaseClass", "ControlSource", "Left", "Top", "Width", "Height", "Enabled", "ReadOnly" })
            {
                if (c.DesignProps.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                {
                    body.AppendLine($"    {key}: {val}");
                }
            }

            if (!string.IsNullOrWhiteSpace(c.Xexpressao))
            {
                var code = FoxProFlattenedCodeFormatter.Format(c.Xexpressao);
                body.AppendLine("    Código (Xexpressao):");
                body.AppendLine("    ---");
                foreach (var line in code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                {
                    body.AppendLine("    " + line);
                }

                body.AppendLine("    ---");
            }

            body.AppendLine();
        }
    }

    private static async Task CollectPduAsync(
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
            var pagesByPdu = await LoadPdupPagesByPduAsync(connection, report, ct).ConfigureAwait(false);
            var formcByPdu = await LoadFormcControlsByPduAsync(connection, report, ct).ConfigureAwait(false);

            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), pdustamp)), N',', N'.') AS stamp,
                       ISNULL(pduid, 0) AS pduid,
                       RTRIM(ISNULL(sysnmpdu,'')) AS sysnmpdu,
                       RTRIM(ISNULL(descricao,'')) AS descricao,
                       RTRIM(ISNULL(grupo,'')) AS grupo,
                       RTRIM(ISNULL(pnome,'')) AS pnome,
                       RTRIM(ISNULL(tabela,'')) AS tabela,
                       ISNULL(hide, 0) AS hide,
                       ISNULL(inactivo, 0) AS inactivo,
                       ISNULL(modal, 0) AS modal
                FROM dbo.pdu
                ORDER BY pduid, sysnmpdu, pdustamp
                """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            var pageTotal = 0;
            var controlTotal = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var pduid = reader.GetValue(1)?.ToString() ?? "0";
                var sysnmpdu = S(reader, 2);
                var descricao = S(reader, 3);
                var grupo = S(reader, 4);
                var pnome = S(reader, 5);
                var tabela = S(reader, 6);
                var hide = reader.GetValue(7);
                var inactivo = reader.GetValue(8)?.ToString() ?? "0";
                var modal = reader.GetValue(9);

                pagesByPdu.TryGetValue(stamp, out var pages);
                pages ??= [];
                formcByPdu.TryGetValue(stamp, out var controls);
                controls ??= [];
                pageTotal += pages.Count;
                controlTotal += controls.Count;

                var body = new StringBuilder();
                body.Append(PhcInfoPanelPresentation.BuildPanelBody(
                    stamp,
                    pduid,
                    sysnmpdu,
                    descricao,
                    grupo,
                    pnome,
                    tabela,
                    hide,
                    modal,
                    inactivo,
                    pages));
                AppendFormcInventory(body, controls, "painel (pdustamp)");

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/pdu/{Sanitize(stamp)}.txt", body.ToString(), ct).ConfigureAwait(false);

                var name = !string.IsNullOrWhiteSpace(descricao)
                    ? descricao
                    : (!string.IsNullOrWhiteSpace(sysnmpdu) ? sysnmpdu : stamp);
                var scope = !string.IsNullOrWhiteSpace(tabela)
                    ? tabela
                    : (!string.IsNullOrWhiteSpace(grupo) ? grupo : null);
                var withCode = controls.Count(c => !string.IsNullOrWhiteSpace(c.Xexpressao));
                var hidden = controls.Count(c => c.UdcVisible == false);

                batch.Add(new TechnicalObjectRecord(
                    $"phc.info_panel:{stamp}",
                    ObjectKind.PhcInfoPanel,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    scope,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "pdu",
                        stamp,
                        sysnmpdu,
                        descricao,
                        pduid,
                        grupo,
                        pnome,
                        tabela,
                        hide = IsPhcTrue(hide),
                        modal = IsPhcTrue(modal),
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo),
                        pageCount = pages.Count,
                        formcCount = controls.Count,
                        formcWithCode = withCode,
                        formcHidden = hidden
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report(
                    $"pdu (painéis de informação): {count} · páginas: {pageTotal} · objectos formc: {controlTotal}.")
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.pdu", "Não foi possível recolher painéis de informação (pdu).", ex));
        }
    }

    private static async Task<Dictionary<string, List<PhcInfoPanelPresentation.PageRow>>> LoadPdupPagesByPduAsync(
        SqlConnection connection,
        Func<string, Task> report,
        CancellationToken ct)
    {
        var map = new Dictionary<string, List<PhcInfoPanelPresentation.PageRow>>(StringComparer.OrdinalIgnoreCase);
        if (!await TableExistsAsync(connection, "pdup", ct).ConfigureAwait(false))
        {
            return map;
        }

        await report("pdu: a carregar páginas (pdup)…").ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 300;
        cmd.CommandText =
            """
            SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), pdustamp)), N',', N'.') AS pdustamp,
                   REPLACE(RTRIM(CONVERT(nvarchar(40), pdupstamp)), N',', N'.') AS stamp,
                   RTRIM(ISNULL(titulo,'')) AS titulo,
                   RTRIM(ISNULL(sysnmpag,'')) AS sysnmpag,
                   ISNULL(lordem, 0) AS lordem,
                   RTRIM(ISNULL(tabela,'')) AS tabela,
                   ISNULL(private, 0) AS private
            FROM dbo.pdup
            ORDER BY pdustamp, lordem, sysnmpag, pdupstamp
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            var pdustamp = NormalizePhcStamp(S(reader, 0));
            if (string.IsNullOrWhiteSpace(pdustamp))
            {
                continue;
            }

            var row = new PhcInfoPanelPresentation.PageRow(
                NormalizePhcStamp(S(reader, 1)),
                S(reader, 2),
                S(reader, 3),
                reader.GetValue(4)?.ToString() ?? "0",
                S(reader, 5),
                IsPhcTrue(reader.GetValue(6)));

            if (!map.TryGetValue(pdustamp, out var list))
            {
                list = [];
                map[pdustamp] = list;
            }

            list.Add(row);
        }

        return map;
    }

    private static async Task<Dictionary<string, List<FormcControlRow>>> LoadFormcControlsByPduAsync(
        SqlConnection connection,
        Func<string, Task> report,
        CancellationToken ct)
    {
        var map = new Dictionary<string, List<FormcControlRow>>(StringComparer.OrdinalIgnoreCase);
        if (!await TableExistsAsync(connection, "formc", ct).ConfigureAwait(false)
            || !await TableExistsAsync(connection, "pdu", ct).ConfigureAwait(false))
        {
            return map;
        }

        await report("pdu: a carregar objectos FORMC dos painéis…").ConfigureAwait(false);
        await using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 600;
        cmd.CommandText =
            """
            SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.') AS idustamp,
                   REPLACE(RTRIM(CONVERT(nvarchar(40), f.formcstamp)), N',', N'.') AS stamp,
                   RTRIM(ISNULL(f.nome,'')) AS nome,
                   RTRIM(ISNULL(f.tag,'')) AS tag,
                   CAST(ISNULL(f.tvalobj,'') AS nvarchar(max)) AS tvalobj,
                   CAST(ISNULL(f.prop,'') AS nvarchar(max)) AS prop
            FROM dbo.formc AS f
            INNER JOIN dbo.pdu AS p
                ON REPLACE(RTRIM(CONVERT(nvarchar(40), p.pdustamp)), N',', N'.')
                 = REPLACE(RTRIM(CONVERT(nvarchar(40), f.idustamp)), N',', N'.')
            ORDER BY f.idustamp, f.nome, f.formcstamp
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            var idustamp = NormalizePhcStamp(S(reader, 0));
            if (string.IsNullOrWhiteSpace(idustamp))
            {
                continue;
            }

            var prop = S(reader, 5);
            var parsed = FormcPropParser.Parse(prop);
            var row = new FormcControlRow(
                NormalizePhcStamp(S(reader, 1)),
                S(reader, 2),
                S(reader, 3).Trim(),
                S(reader, 4).Trim(),
                parsed.UdcVisible,
                parsed.Xexpressao,
                FormcPropParser.ExtractDesignProps(prop));

            if (!map.TryGetValue(idustamp, out var list))
            {
                list = [];
                map[idustamp] = list;
            }

            list.Add(row);
        }

        return map;
    }

    private static async Task CollectPdupAsync(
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
            var hasPduTable = await TableExistsAsync(connection, "pdu", ct).ConfigureAwait(false);
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText = hasPduTable
                ? """
                  SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), u.pdupstamp)), N',', N'.') AS stamp,
                         REPLACE(RTRIM(CONVERT(nvarchar(40), u.pdustamp)), N',', N'.') AS pdustamp,
                         RTRIM(ISNULL(u.titulo,'')) AS titulo,
                         RTRIM(ISNULL(u.sysnmpag,'')) AS sysnmpag,
                         ISNULL(u.lordem, 0) AS lordem,
                         RTRIM(ISNULL(u.tabela,'')) AS tabela,
                         ISNULL(u.private, 0) AS private,
                         CASE WHEN p.pdustamp IS NOT NULL THEN 1 ELSE 0 END AS has_pdu,
                         RTRIM(ISNULL(p.descricao,'')) AS parent_descricao,
                         RTRIM(ISNULL(p.sysnmpdu,'')) AS parent_sysnmpdu,
                         RTRIM(ISNULL(p.tabela,'')) AS parent_tabela
                  FROM dbo.pdup AS u
                  LEFT JOIN dbo.pdu AS p
                      ON REPLACE(RTRIM(CONVERT(nvarchar(40), p.pdustamp)), N',', N'.')
                       = REPLACE(RTRIM(CONVERT(nvarchar(40), u.pdustamp)), N',', N'.')
                  ORDER BY u.pdustamp, u.lordem, u.sysnmpag, u.pdupstamp
                  """
                : """
                  SELECT REPLACE(RTRIM(CONVERT(nvarchar(40), pdupstamp)), N',', N'.') AS stamp,
                         REPLACE(RTRIM(CONVERT(nvarchar(40), pdustamp)), N',', N'.') AS pdustamp,
                         RTRIM(ISNULL(titulo,'')) AS titulo,
                         RTRIM(ISNULL(sysnmpag,'')) AS sysnmpag,
                         ISNULL(lordem, 0) AS lordem,
                         RTRIM(ISNULL(tabela,'')) AS tabela,
                         ISNULL(private, 0) AS private,
                         0 AS has_pdu,
                         N'' AS parent_descricao,
                         N'' AS parent_sysnmpdu,
                         N'' AS parent_tabela
                  FROM dbo.pdup
                  ORDER BY pdustamp, lordem, sysnmpag, pdupstamp
                  """;

            var batch = new List<TechnicalObjectRecord>(100);
            var count = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = NormalizePhcStamp(S(reader, 0));
                var pdustamp = NormalizePhcStamp(S(reader, 1));
                var titulo = S(reader, 2);
                var sysnmpag = S(reader, 3);
                var lordem = reader.GetValue(4)?.ToString() ?? "0";
                var tabela = S(reader, 5);
                var isPrivate = reader.GetValue(6);
                var hasPdu = Convert.ToInt32(reader.GetValue(7)) == 1;
                var parentDescricao = S(reader, 8);
                var parentSysnmpdu = S(reader, 9);
                var parentTabela = S(reader, 10);

                var body = PhcInfoPanelPresentation.BuildPageBody(
                    stamp,
                    pdustamp,
                    parentDescricao,
                    parentSysnmpdu,
                    titulo,
                    sysnmpag,
                    lordem,
                    tabela,
                    isPrivate);

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/pdup/{Sanitize(stamp)}.txt", body, ct).ConfigureAwait(false);

                var name = !string.IsNullOrWhiteSpace(titulo)
                    ? titulo
                    : (!string.IsNullOrWhiteSpace(sysnmpag) ? sysnmpag : stamp);
                var scope = !string.IsNullOrWhiteSpace(parentDescricao)
                    ? parentDescricao
                    : (!string.IsNullOrWhiteSpace(parentSysnmpdu) ? parentSysnmpdu : null);
                var parentObjectId = hasPdu && !string.IsNullOrWhiteSpace(pdustamp)
                    ? $"phc.info_panel:{pdustamp}"
                    : null;

                batch.Add(new TechnicalObjectRecord(
                    $"phc.info_panel_page:{stamp}",
                    ObjectKind.PhcInfoPanelPage,
                    name,
                    scope,
                    parentObjectId,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "pdup",
                        stamp,
                        pdustamp,
                        titulo,
                        sysnmpag,
                        lordem,
                        tabela,
                        @private = IsPhcTrue(isPrivate),
                        parentDescricao,
                        parentSysnmpdu,
                        parentTabela
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 100)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"pdup (páginas de painéis): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.pdup", "Não foi possível recolher páginas de painéis de informação (pdup).", ex));
        }
    }

    private static async Task CollectFtuAsync(
        SqlConnection connection,
        ScanContext context,
        DateTimeOffset collectedAt,
        List<CollectionIssue> issues,
        Action bump,
        Func<string, Task> report,
        CancellationToken ct)
    {
        var count = 0;
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT RTRIM(ftustamp) AS stamp,
                       RTRIM(ISNULL(nome,'')) AS nome,
                       RTRIM(ISNULL(classif,'')) AS classif,
                       CAST(ISNULL(xbase,'') AS nvarchar(max)) AS xbase,
                       ISNULL(inactivo,0) AS inactivo
                FROM dbo.ftu
                ORDER BY nome, ftustamp
                """;

            var batch = new List<TechnicalObjectRecord>(50);
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var stamp = S(reader, 0);
                var nome = S(reader, 1);
                var classif = S(reader, 2);
                var xbase = S(reader, 3);
                var inactivo = reader.GetValue(4)?.ToString() ?? "0";

                if (string.IsNullOrWhiteSpace(xbase) && string.IsNullOrWhiteSpace(nome))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("-- FTU (Função T-SQL de utilizador — definição PHC)");
                body.AppendLine($"-- stamp: {stamp}");
                body.AppendLine($"-- nome: {nome}");
                body.AppendLine($"-- classif: {classif}");
                body.AppendLine($"-- estado: {PhcActivityState.ToEstado(inactivo)}");
                body.AppendLine($"-- inactivo: {(PhcActivityState.IsInactive(inactivo) ? "True" : "False")}");
                body.AppendLine();
                body.AppendLine(xbase.TrimEnd());
                body.AppendLine();

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/ftu/{Sanitize(stamp)}.sql", body.ToString(), ct).ConfigureAwait(false);

                var name = string.IsNullOrWhiteSpace(nome) ? stamp : nome;
                if (!string.IsNullOrWhiteSpace(nome))
                {
                    seenNames.Add(nome);
                }

                batch.Add(new TechnicalObjectRecord(
                    $"phc.user_tsql_function:{stamp}",
                    ObjectKind.PhcUserTsqlFunction,
                    PhcActivityState.WithInactiveSuffix(name, inactivo),
                    string.IsNullOrWhiteSpace(classif) ? null : classif,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "ftu",
                        stamp,
                        nome,
                        classif,
                        inactivo,
                        estado = PhcActivityState.ToEstado(inactivo)
                    }, JsonOptions),
                    collectedAt));
                bump();
                count++;
                if (batch.Count >= 50)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"ftu (funções T-SQL PHC): {count}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.ftu", "Não foi possível recolher ftu (funções T-SQL de utilizador).", ex));
        }

        // Funções já instaladas no SQL Server (Fx_* / User_*) que possam não estar na ftu.
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 300;
            cmd.CommandText =
                """
                SELECT o.name,
                       OBJECT_SCHEMA_NAME(o.object_id) AS sch,
                       OBJECT_DEFINITION(o.object_id) AS def
                FROM sys.objects o
                WHERE o.is_ms_shipped = 0
                  AND o.type IN ('FN', 'IF', 'TF')
                  AND (o.name LIKE N'Fx[_]%' OR o.name LIKE N'User[_]%')
                ORDER BY o.name
                """;

            var batch = new List<TechnicalObjectRecord>(50);
            var installed = 0;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                var nome = S(reader, 0);
                var sch = S(reader, 1);
                var def = S(reader, 2);
                if (string.IsNullOrWhiteSpace(nome) || string.IsNullOrWhiteSpace(def))
                {
                    continue;
                }

                if (seenNames.Contains(nome))
                {
                    continue;
                }

                var body = new StringBuilder();
                body.AppendLine("-- Função T-SQL instalada no SQL Server (não encontrada em dbo.ftu)");
                body.AppendLine($"-- schema: {sch}");
                body.AppendLine($"-- nome: {nome}");
                body.AppendLine($"-- estado: Activo");
                body.AppendLine($"-- inactivo: False");
                body.AppendLine();
                body.AppendLine(def.TrimEnd());
                body.AppendLine();

                var artifactId = await SaveDefinitionAsync(
                    context, $"phc/ftu_installed/{Sanitize(sch)}_{Sanitize(nome)}.sql", body.ToString(), ct)
                    .ConfigureAwait(false);

                batch.Add(new TechnicalObjectRecord(
                    $"phc.user_tsql_function:installed:{sch}.{nome}",
                    ObjectKind.PhcUserTsqlFunction,
                    nome,
                    string.IsNullOrWhiteSpace(sch) ? null : sch,
                    null,
                    CollectorId,
                    artifactId,
                    JsonSerializer.Serialize(new
                    {
                        source = "sys.objects",
                        schema = sch,
                        nome,
                        inactivo = false,
                        estado = "Activo"
                    }, JsonOptions),
                    collectedAt));
                bump();
                installed++;
                if (batch.Count >= 50)
                {
                    await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                await context.Workspace!.UpsertObjectsAsync(batch, ct).ConfigureAwait(false);
            }

            await report($"funções T-SQL instaladas (Fx_/User_ sem ftu): {installed}.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            issues.Add(Issue("phc.ftu_installed", "Não foi possível listar funções T-SQL instaladas (Fx_/User_).", ex));
        }
    }

    private static async Task<HashSet<string>> GetColumnNamesAsync(
        SqlConnection connection,
        string tableName,
        CancellationToken ct)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = N'dbo' AND TABLE_NAME = @t;
            """;
        cmd.Parameters.AddWithValue("@t", tableName);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (!reader.IsDBNull(0))
            {
                set.Add(reader.GetString(0));
            }
        }

        return set;
    }

    private static string? FormatNoInterno(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw is "0" or "0.0" or "0,0")
        {
            return null;
        }

        if (decimal.TryParse(raw, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var d)
            || decimal.TryParse(raw, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.GetCultureInfo("pt-PT"), out d))
        {
            return d.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        }

        return raw.Trim();
    }

    private static async Task<bool> TableExistsAsync(SqlConnection connection, string tableName, CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            """
            SELECT 1
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_SCHEMA = N'dbo' AND TABLE_NAME = @t;
            """;
        cmd.Parameters.AddWithValue("@t", tableName);
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is not null && result is not DBNull;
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
            "text/plain",
            new Dictionary<string, string> { ["encoding"] = "utf-8", ["format"] = "prg" },
            ct).ConfigureAwait(false);
    }

    private static string S(SqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? "" : Convert.ToString(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>Stamps PHC usam ponto decimal; sessões SQL PT podem devolver vírgula.</summary>
    private static string NormalizePhcStamp(string stamp)
    {
        if (string.IsNullOrWhiteSpace(stamp))
        {
            return stamp;
        }

        stamp = stamp.Trim();
        if (Regex.IsMatch(stamp, @"^[A-Za-z]{2,5}\d+,\d+$"))
        {
            return stamp.Replace(',', '.');
        }

        return stamp;
    }

    private static bool IsPhcTrue(object? value)
    {
        if (value is null or DBNull)
        {
            return false;
        }

        return value switch
        {
            bool b => b,
            byte or short or int or long or float or double or decimal => Convert.ToDecimal(value) != 0,
            string s => PhcActivityState.IsInactive(s),
            _ => IsPhcTrue(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))
        };
    }

    private static string Sanitize(string? s, int max = 80)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return "sem_nome";
        }

        var t = Regex.Replace(s.Trim(), "[\\\\/:*?\"<>|\\r\\n\\t]+", "_");
        t = Regex.Replace(t, "\\s+", "_").Trim('.', '_', ' ');
        if (t.Length > max)
        {
            t = t[..max].TrimEnd('.', '_');
        }

        return string.IsNullOrWhiteSpace(t) ? "sem_nome" : t;
    }

    private static CollectionIssue Issue(string code, string message, Exception ex, string? objectName = null) =>
        new(
            CollectionIssueSeverity.Error,
            code,
            message,
            objectName,
            ex.GetType().Name + ": " + ex.Message);
}
