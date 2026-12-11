using PhcKnowledgeScanner.Abstractions.Collectors;
using PhcKnowledgeScanner.Abstractions.Coverage;

namespace PhcKnowledgeScanner.Abstractions.Inventory;

/// <summary>
/// Gates de fiabilidade para alertas do Dashboard: um resultado negativo só é
/// conclusão quando a recolha da fonte relevante está completa.
/// </summary>
public static class DashboardSourceCompleteness
{
    public static bool AllowsNegativeConclusion(OperationCoverage? coverage)
    {
        if (coverage is null)
        {
            return false;
        }

        if (coverage.Result is not (OperationExecutionResult.Succeeded
            or OperationExecutionResult.SucceededWithWarnings))
        {
            return false;
        }

        return coverage.ContentAvailability is ContentAvailability.Available
            or ContentAvailability.Empty;
    }

    public static OperationCoverage? Find(
        IEnumerable<OperationCoverage>? coverages,
        string operationId)
    {
        if (coverages is null)
        {
            return null;
        }

        return coverages.FirstOrDefault(c =>
            string.Equals(c.OperationId, operationId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// <c>dbo.campos</c> e colunas u_* partilham <see cref="KnownOperations.PhcUserFields"/>,
    /// mas a cobertura final pode reflectir só a segunda passagem. Complementa com issues
    /// e presença do inventário de tabelas.
    /// </summary>
    public static bool CamposSourceCompleteEnoughForOrphanConclusion(
        IEnumerable<TechnicalObjectRecord> objects,
        IEnumerable<OperationCoverage>? coverages,
        IEnumerable<CollectionIssue>? issues)
    {
        var userFieldsCoverage = Find(coverages, KnownOperations.PhcUserFields);
        if (userFieldsCoverage is not null
            && userFieldsCoverage.Result is OperationExecutionResult.Failed
                or OperationExecutionResult.Partial
                or OperationExecutionResult.Skipped
                or OperationExecutionResult.NotAttempted)
        {
            return false;
        }

        if (issues is not null
            && issues.Any(i =>
                string.Equals(i.Code, "phc.campos", StringComparison.OrdinalIgnoreCase)
                && i.Severity is CollectionIssueSeverity.Error or CollectionIssueSeverity.Warning))
        {
            return false;
        }

        var campoDefs = objects.Count(o =>
            string.Equals(o.Kind, ObjectKind.PhcCampoDefinition, StringComparison.OrdinalIgnoreCase));
        if (campoDefs > 0)
        {
            // Fichas materializadas: fonte presente e utilizável para órfãos.
            return true;
        }

        var tables = objects
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var camposTable = tables.FirstOrDefault(t =>
            TableIdentity.TryFromRecord(t, out var schema, out var name)
            && schema.Equals(TableIdentity.DefaultSchema, StringComparison.OrdinalIgnoreCase)
            && name.Equals("campos", StringComparison.OrdinalIgnoreCase));

        if (camposTable is null)
        {
            // Fonte ausente só é comprovada quando o inventário de tabelas está completo.
            // Sem cobertura comprovada (ausente/parcial/falhada), não concluir ausência.
            return TablesInventoryCompleteEnough(coverages);
        }

        // Tabela campos existe no inventário mas zero objectos PhcCampoDefinition:
        // se rowCount>0, a recolha de fichas falhou ou ficou incompleta (fonte não vazia).
        if (TryReadRowCount(camposTable.SummaryJson, out var rows) && rows > 0)
        {
            return false;
        }

        // Fonte vazia (0 linhas) ou rowCount desconhecido com cobertura OK.
        return userFieldsCoverage is null || AllowsNegativeConclusion(userFieldsCoverage);
    }

    /// <summary>
    /// Inventário de tabelas só conta como completo com cobertura comprovada
    /// (<see cref="OperationExecutionResult.Succeeded"/> / SucceededWithWarnings e conteúdo
    /// Available/Empty). Ausência de registo de cobertura ≠ recolha completa.
    /// </summary>
    public static bool TablesInventoryCompleteEnough(
        IEnumerable<OperationCoverage>? coverages)
    {
        var coverage = Find(coverages, KnownOperations.SqlTablesInventory);
        if (coverage is null)
        {
            return false;
        }

        return AllowsNegativeConclusion(coverage);
    }

    private static bool TryReadRowCount(string? summaryJson, out long rows)
    {
        rows = 0;
        if (string.IsNullOrWhiteSpace(summaryJson))
        {
            return false;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(summaryJson);
            if (doc.RootElement.TryGetProperty("rowCount", out var el)
                && el.ValueKind == System.Text.Json.JsonValueKind.Number
                && el.TryGetInt64(out var n))
            {
                rows = n;
                return true;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }
}
