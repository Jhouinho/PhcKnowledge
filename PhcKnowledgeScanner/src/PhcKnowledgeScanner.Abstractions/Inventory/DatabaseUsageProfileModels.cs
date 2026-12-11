namespace PhcKnowledgeScanner.Abstractions.Inventory;

public enum ModuleUsageSignal
{
    Absent = 0,
    PresentEmpty = 1,
    Active = 2
}

public sealed record ModuleUsageItem(
    string Area,
    ModuleUsageSignal Signal,
    long RowCount,
    long SizeKb,
    IReadOnlyList<string> MarkerTables,
    string Evidence);

public sealed record VolumeHotspot(
    string Table,
    string Area,
    long RowCount,
    long SizeKb,
    string Role);

public enum ConsistencyAlertSeverity
{
    Warning = 0,
    Error = 1,
    /// <summary>Fonte incompleta — não interpretar como ausência comprovada.</summary>
    Inconclusive = 2
}

/// <summary>
/// Alerta heurístico (ex.: indício 1:1 por diferença de contagens; órfãos u_*).
/// </summary>
public sealed record ConsistencyAlert(
    ConsistencyAlertSeverity Severity,
    string Code,
    string Title,
    string Detail,
    string ParentTable,
    string ChildTable,
    long ParentRows,
    long ChildRows);

public sealed record DatabaseUsageProfile(
    string Headline,
    string Narrative,
    IReadOnlyList<ModuleUsageItem> Modules,
    IReadOnlyList<VolumeHotspot> TopByRows,
    IReadOnlyList<string> Signals,
    int PersonalizationScore,
    string ConfidenceNote,
    IReadOnlyList<ConsistencyAlert> ConsistencyAlerts);
