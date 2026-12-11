namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Limite de colunas por tabela usado na prática PHC (extensões tipo CL2/BO2
/// quando se atinge o máximo). Documentado na enciclopédia PHC como 255.
/// </summary>
public static class SqlServerTableLimits
{
    public const int MaxColumns = 255;
}

public enum ColumnLoadAlertLevel
{
    Ok = 0,
    Watch = 1,
    High = 2,
    Critical = 3
}

public sealed record TableColumnLoadItem(
    string ObjectId,
    string Schema,
    string Table,
    int ColumnCount,
    int UserFieldCount,
    long? RowCount,
    long? SizeKb,
    ColumnLoadAlertLevel Alert,
    double PercentOfLimit);

public sealed record DatabaseJunkItem(
    string ObjectId,
    string Schema,
    string Table,
    string Reason,
    string Classification,
    long? RowCount,
    long? SizeKb,
    int? ColumnCount);

public sealed record DatabaseHealthReport(
    IReadOnlyList<TableColumnLoadItem> TopTablesByColumnCount,
    IReadOnlyList<DatabaseJunkItem> JunkCandidates,
    long JunkTotalSizeKb,
    int OfficialTableHits,
    int CustomTableCount,
    int UnknownTableCount,
    int BackupPrefixTableCount = 0,
    long BackupPrefixTotalSizeKb = 0,
    bool InstallationDictionaryAvailable = false,
    int MissingFromInstallationDictionaryCount = 0,
    long MissingFromInstallationDictionarySizeKb = 0);
