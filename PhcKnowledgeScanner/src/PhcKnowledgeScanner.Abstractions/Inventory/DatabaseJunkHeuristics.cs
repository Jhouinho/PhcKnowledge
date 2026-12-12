using System.Text.RegularExpressions;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Heurísticas para candidatos a “lixo” em BDs PHC (backups, cópias, fora do dbo.dic).
/// Não afirma destruição — só sinaliza revisão humana.
/// O catálogo embutido <see cref="PhcOfficialTableCatalog"/> não decide lixo:
/// sem <c>dbo.dic</c>, só entram padrões de nome (BACKUP%/tmp/cópia/teste/data).
/// </summary>
public static partial class DatabaseJunkHeuristics
{
    public static bool LooksLikeJunkName(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return false;
        }

        var n = tableName.Trim();
        if (IsBackupPrefixTable(n))
        {
            return true;
        }

        if (JunkNameRegex().IsMatch(n))
        {
            return true;
        }

        // Sufixos numéricos longos tipo tabela_20260318 / tabela_202603181230
        if (TrailingDateRegex().IsMatch(n))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Equivalente prático a <c>NAME LIKE 'BACKUP%'</c> (e variantes BAK_ / BAK + separador).
    /// </summary>
    public static bool IsBackupPrefixTable(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return false;
        }

        return BackupPrefixRegex().IsMatch(tableName.Trim());
    }

    /// <summary>
    /// Campo <c>u_*</c> cuja tabela pai é BACKUP%/BAK* (ex.: <c>BackUpbo300003</c>) —
    /// não deve figurar como personalização activa.
    /// </summary>
    public static bool IsUserFieldOnBackupTable(TechnicalObjectRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!string.Equals(record.Kind, ObjectKind.PhcUserField, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var table = TryUserFieldParentTableName(record);
        return table is not null && IsBackupPrefixTable(table);
    }

    /// <summary>
    /// Em <c>phc.user_field</c>, <c>SchemaName</c> guarda <c>schema.table</c>
    /// e <c>ParentObjectId</c> guarda <c>table:schema.table</c>.
    /// Devolve só o nome da tabela (sem schema) — útil para heurísticas BACKUP%.
    /// </summary>
    public static string? TryUserFieldParentTableName(TechnicalObjectRecord record)
    {
        var qualified = TryUserFieldParentQualifiedName(record);
        if (qualified is null)
        {
            return null;
        }

        return TableIdentity.TryParseQualified(qualified, out _, out var table) ? table : qualified;
    }

    /// <summary>Identidade <c>schema.table</c> do pai da coluna u_*.</summary>
    public static string? TryUserFieldParentQualifiedName(TechnicalObjectRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!string.IsNullOrWhiteSpace(record.SchemaName)
            && record.SchemaName.Contains('.', StringComparison.Ordinal))
        {
            if (TableIdentity.TryParseQualified(record.SchemaName, out var schema, out var table))
            {
                return TableIdentity.Qualify(schema, table);
            }
        }

        if (!string.IsNullOrWhiteSpace(record.ParentObjectId))
        {
            if (TableIdentity.TryParseQualified(record.ParentObjectId, out var schema, out var table))
            {
                return TableIdentity.Qualify(schema, table);
            }
        }

        return null;
    }

    /// <param name="inInstallationDictionary">
    /// <c>true</c>/<c>false</c> quando a recolha cruzou com <c>dbo.dic</c>;
    /// <c>null</c> se o dicionário da instalação não foi carregado.
    /// </param>
    public static string? DescribeJunkReason(
        string tableName,
        bool isOfficial,
        bool isCustomU,
        bool isMsShipped,
        bool? inInstallationDictionary = null)
    {
        if (isMsShipped)
        {
            return null;
        }

        // Pacotes ISV conhecidos (ex.: Syslog KApps) — não são lixo, mesmo fora do dbo.dic.
        if (PhcKnownAddonCatalog.IsKnownAddon(tableName))
        {
            return null;
        }

        if (IsBackupPrefixTable(tableName))
        {
            return "Tabela BACKUP% — candidata a lixo residual (padrão típico: DROP TABLE … WHERE NAME LIKE 'BACKUP%').";
        }

        // Fonte preferida: dicionário da instalação (dbo.dic).
        if (inInstallationDictionary == false)
        {
            return LooksLikeJunkName(tableName)
                ? "Não consta no dicionário de dados (dbo.dic) da instalação e o nome sugere cópia/backup/teste."
                : "Não consta no dicionário de dados (dbo.dic) da instalação — candidata a lixo / tabela órfã.";
        }

        if (LooksLikeJunkName(tableName))
        {
            return "Nome sugere cópia/backup/teste (padrão típico de lixo residual).";
        }

        // Sem dbo.dic: não usar PhcOfficialTableCatalog como oráculo de lixo.
        // O catálogo embutido (~80 nomes) é incompleto face ao core PHC (ex.: sx/sa/sgc)
        // e gerava falsos positivos em instalações normais. isOfficial/isCustomU
        // continuam a alimentar métricas de classificação no Dashboard, não esta lista.
        _ = isOfficial;
        _ = isCustomU;
        _ = inInstallationDictionary;

        return null;
    }

    public static ColumnLoadAlertLevel AlertForColumnCount(int columnCount)
    {
        var pct = columnCount / (double)SqlServerTableLimits.MaxColumns;
        return pct switch
        {
            >= 0.90 => ColumnLoadAlertLevel.Critical,
            >= 0.75 => ColumnLoadAlertLevel.High,
            >= 0.50 => ColumnLoadAlertLevel.Watch,
            _ => ColumnLoadAlertLevel.Ok
        };
    }

    /// <summary>Gera scripts sugeridos <c>DROP TABLE</c> para tabelas BACKUP% (revisão humana).</summary>
    public static IReadOnlyList<string> BuildBackupDropScripts(IEnumerable<DatabaseJunkItem> junkItems)
    {
        ArgumentNullException.ThrowIfNull(junkItems);
        return junkItems
            .Where(j => IsBackupPrefixTable(j.Table))
            .OrderBy(j => j.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(j => j.Table, StringComparer.OrdinalIgnoreCase)
            .Select(j =>
            {
                var qual = string.IsNullOrWhiteSpace(j.Schema)
                    ? QuoteIdent(j.Table)
                    : $"{QuoteIdent(j.Schema)}.{QuoteIdent(j.Table)}";
                return $"DROP TABLE {qual};";
            })
            .ToList();
    }

    private static string QuoteIdent(string name) =>
        "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    // LIKE 'BACKUP%' + BAK_… + BAK seguido de separador (evita falsos positivos tipo "baker").
    [GeneratedRegex(@"^(backup|bak[_0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BackupPrefixRegex();

    [GeneratedRegex(
        @"(_bak\b|_backup\b|backup$|_old\b|_tmp\b|_temp\b|_copy\b|_copia\b|_del\b|_delete\b|_lixo\b|_teste\b|_test\b|_xxx\b|_new\b|_ori\b|_orig\b|_original\b|^tmp_|^temp_|^bak_|^backup_|^copy_|^teste_|^test_)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JunkNameRegex();

    [GeneratedRegex(@"_\d{6,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingDateRegex();
}
