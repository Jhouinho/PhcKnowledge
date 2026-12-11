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
    /// <c>dbo.campos</c> e colunas u_* partilham <see cref="KnownOperations.PhcUserFields"/>.
    /// Conclusões negativas (órfãos u_*) só com cobertura comprovada
    /// (Succeeded/SucceededWithWarnings + Available/Empty), ou com evidência
    /// independente de fonte ausente/vazia via inventário de tabelas.
    /// Fichas <see cref="ObjectKind.PhcCampoDefinition"/> materializadas não
    /// provam, por si só, completude da recolha.
    /// </summary>
    public static bool CamposSourceCompleteEnoughForOrphanConclusion(
        IEnumerable<TechnicalObjectRecord> objects,
        IEnumerable<OperationCoverage>? coverages,
        IEnumerable<CollectionIssue>? issues)
    {
        if (issues is not null
            && issues.Any(i =>
                string.Equals(i.Code, "phc.campos", StringComparison.OrdinalIgnoreCase)
                && i.Severity is CollectionIssueSeverity.Error or CollectionIssueSeverity.Warning))
        {
            return false;
        }

        var list = objects as IList<TechnicalObjectRecord> ?? objects.ToList();
        var campoDefs = list.Count(o =>
            string.Equals(o.Kind, ObjectKind.PhcCampoDefinition, StringComparison.OrdinalIgnoreCase));

        var camposTable = list
            .Where(o => string.Equals(o.Kind, ObjectKind.Table, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(t =>
                TableIdentity.TryFromRecord(t, out var schema, out var name)
                && schema.Equals(TableIdentity.DefaultSchema, StringComparison.OrdinalIgnoreCase)
                && name.Equals("campos", StringComparison.OrdinalIgnoreCase));

        var userFieldsCoverages = coverages?
            .Where(c => string.Equals(
                c.OperationId,
                KnownOperations.PhcUserFields,
                StringComparison.OrdinalIgnoreCase))
            .ToList() ?? [];

        // O collector publica duas entradas com o mesmo OperationId:
        // scope= dbo.campos (definições PHC) e scope ausente (sys.columns / u_*).
        // Não escolher a primeira: ambas têm de estar presentes e ser avaliadas.
        var camposCoverages = userFieldsCoverages
            .Where(c => c.Scope is not null
                && c.Scope.TryGetValue("source", out var source)
                && string.Equals(source, "dbo.campos", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var physicalCoverages = userFieldsCoverages
            .Where(c => c.Scope is null
                || !c.Scope.ContainsKey("source"))
            .ToList();

        if (userFieldsCoverages.Count > 0)
        {
            if (camposCoverages.Count != 1 || physicalCoverages.Count != 1)
            {
                return false;
            }

            var camposCoverage = camposCoverages[0];
            var physicalCoverage = physicalCoverages[0];

            // A recolha das colunas físicas é sempre necessária para avaliar u_*.
            if (!AllowsNegativeConclusion(physicalCoverage))
            {
                return false;
            }

            // dbo.campos pode estar comprovadamente ausente, mas só quando o
            // inventário completo confirma essa ausência. Caso exista, a operação
            // de definições tem de ter conteúdo completo.
            if (camposCoverage.SourceAvailability == SourceAvailability.NotPresent)
            {
                if (!TablesInventoryCompleteEnough(coverages) || camposTable is not null)
                {
                    return false;
                }

                return true;
            }

            if (!AllowsNegativeConclusion(camposCoverage))
            {
                return false;
            }

            // Cobertura comprovada; ainda rejeitar inconsistência de materialização:
            // tabela com linhas mas zero fichas ⇒ recolha incompleta.
            if (camposTable is not null
                && campoDefs == 0
                && TryReadRowCount(camposTable.SummaryJson, out var coveredRows)
                && coveredRows > 0)
            {
                return false;
            }

            return true;
        }

        // Sem registo PhcUserFields: não promover algumas fichas materializadas a completude.
        // Distinguir fonte ausente, fonte vazia e evidência insuficiente.
        if (campoDefs > 0)
        {
            return false;
        }

        if (camposTable is null)
        {
            // Fonte ausente só com inventário de tabelas completo.
            return TablesInventoryCompleteEnough(coverages);
        }

        if (!TryReadRowCount(camposTable.SummaryJson, out var rows))
        {
            // rowCount desconhecido sem cobertura ⇒ insuficiente.
            return false;
        }

        if (rows > 0)
        {
            // Fonte com linhas, sem fichas e sem cobertura ⇒ incompleta.
            return false;
        }

        // Fonte comprovadamente vazia (0 linhas no inventário).
        return true;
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
