using System.Text;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Apresentação alinhada ao ecrã PHC «Painéis de Informação» (<c>dbo.pdu</c> / <c>dbo.pdup</c>).
/// </summary>
public static class PhcInfoPanelPresentation
{
    public sealed record PageRow(
        string Stamp,
        string Titulo,
        string Sysnmpag,
        string Lordem,
        string Tabela,
        bool IsPrivate);

    public static string BuildPanelBody(
        string stamp,
        string pduid,
        string sysnmpdu,
        string descricao,
        string grupo,
        string pnome,
        string tabela,
        object? hide,
        object? modal,
        object? inactivo,
        IReadOnlyList<PageRow> pages)
    {
        var body = new StringBuilder();
        body.AppendLine("Painel de informação — Framework PHC (Supervisor → Painéis de Informação)");
        body.AppendLine("Origem: dbo.pdu + dbo.pdup");
        body.AppendLine();
        body.AppendLine($"Descrição: {(string.IsNullOrWhiteSpace(descricao) ? "(sem descrição)" : descricao)}");
        body.AppendLine($"Nome de sistema: {(string.IsNullOrWhiteSpace(sysnmpdu) ? "(n/d)" : sysnmpdu)}");
        body.AppendLine($"Tabela principal: {(string.IsNullOrWhiteSpace(tabela) ? "(não definida)" : tabela)}");
        if (!string.IsNullOrWhiteSpace(pnome))
        {
            body.AppendLine($"Nome do programa / pnome: {pnome}");
        }

        body.AppendLine($"Grupo: {(string.IsNullOrWhiteSpace(grupo) ? "(sem grupo)" : grupo)}");
        body.AppendLine($"Nº interno (pduid): {(string.IsNullOrWhiteSpace(pduid) ? "(n/d)" : pduid)}");
        body.AppendLine($"Modal: {(IsPhcTrue(modal) ? "Sim" : "Não")}");
        body.AppendLine($"Oculto (hide): {(IsPhcTrue(hide) ? "Sim" : "Não")}");
        body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
        body.AppendLine($"Stamp: {stamp.Replace(',', '.')}");
        body.AppendLine();
        AppendPages(body, pages);
        return body.ToString();
    }

    public static string BuildPageBody(
        string stamp,
        string pdustamp,
        string? parentDescricao,
        string? parentSysnmpdu,
        string titulo,
        string sysnmpag,
        string lordem,
        string tabela,
        object? isPrivate)
    {
        var body = new StringBuilder();
        body.AppendLine("Página de painel de informação — Framework PHC");
        body.AppendLine("Origem: dbo.pdup");
        body.AppendLine();
        body.AppendLine($"Título: {(string.IsNullOrWhiteSpace(titulo) ? "(sem título)" : titulo)}");
        body.AppendLine($"Nome de sistema da página: {(string.IsNullOrWhiteSpace(sysnmpag) ? "(n/d)" : sysnmpag)}");
        body.AppendLine($"Ordem: {(string.IsNullOrWhiteSpace(lordem) ? "(n/d)" : lordem)}");
        body.AppendLine($"Tabela: {(string.IsNullOrWhiteSpace(tabela) ? "(não definida)" : tabela)}");
        body.AppendLine($"Privada: {(IsPhcTrue(isPrivate) ? "Sim" : "Não")}");
        body.AppendLine();
        body.AppendLine("--- Painel pai ---");
        if (!string.IsNullOrWhiteSpace(parentDescricao) || !string.IsNullOrWhiteSpace(parentSysnmpdu))
        {
            body.AppendLine(
                $"Descrição: {(string.IsNullOrWhiteSpace(parentDescricao) ? "(sem descrição)" : parentDescricao)}");
            if (!string.IsNullOrWhiteSpace(parentSysnmpdu))
            {
                body.AppendLine($"Nome de sistema: {parentSysnmpdu}");
            }
        }
        else
        {
            body.AppendLine("(painel pai não encontrado em dbo.pdu)");
        }

        body.AppendLine($"Stamp do painel: {(string.IsNullOrWhiteSpace(pdustamp) ? "(n/d)" : pdustamp.Replace(',', '.'))}");
        body.AppendLine($"Stamp da página: {stamp.Replace(',', '.')}");
        body.AppendLine();
        return body.ToString();
    }

    public static string FormatLegacyDump(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (text.Contains("Painel de informação — Framework PHC", StringComparison.Ordinal)
            || text.Contains("Página de painel de informação — Framework PHC", StringComparison.Ordinal))
        {
            return text;
        }

        if (text.Contains("* PDUP", StringComparison.Ordinal))
        {
            return FormatLegacyPageDump(text);
        }

        if (!text.Contains("* PDU", StringComparison.Ordinal))
        {
            return text;
        }

        string? stamp = null, pduid = null, sysnmpdu = null, descricao = null, grupo = null,
            pnome = null, tabela = null, hide = null, modal = null, inactivo = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("* stamp:", StringComparison.OrdinalIgnoreCase))
            {
                stamp = ValueAfter(line);
            }
            else if (line.StartsWith("* pduid:", StringComparison.OrdinalIgnoreCase))
            {
                pduid = ValueAfter(line);
            }
            else if (line.StartsWith("* sysnmpdu:", StringComparison.OrdinalIgnoreCase))
            {
                sysnmpdu = ValueAfter(line);
            }
            else if (line.StartsWith("* descricao:", StringComparison.OrdinalIgnoreCase))
            {
                descricao = ValueAfter(line);
            }
            else if (line.StartsWith("* grupo:", StringComparison.OrdinalIgnoreCase))
            {
                grupo = ValueAfter(line);
            }
            else if (line.StartsWith("* pnome:", StringComparison.OrdinalIgnoreCase))
            {
                pnome = ValueAfter(line);
            }
            else if (line.StartsWith("* tabela:", StringComparison.OrdinalIgnoreCase))
            {
                tabela = ValueAfter(line);
            }
            else if (line.StartsWith("* hide:", StringComparison.OrdinalIgnoreCase))
            {
                hide = ValueAfter(line);
            }
            else if (line.StartsWith("* modal:", StringComparison.OrdinalIgnoreCase))
            {
                modal = ValueAfter(line);
            }
            else if (line.StartsWith("* inactivo:", StringComparison.OrdinalIgnoreCase))
            {
                inactivo = ValueAfter(line);
            }
        }

        return BuildPanelBody(
            stamp ?? "",
            pduid ?? "",
            sysnmpdu ?? "",
            descricao ?? "",
            grupo ?? "",
            pnome ?? "",
            tabela ?? "",
            hide,
            modal,
            inactivo,
            []);
    }

    private static string FormatLegacyPageDump(string text)
    {
        string? stamp = null, pdustamp = null, titulo = null, sysnmpag = null, lordem = null,
            tabela = null, isPrivate = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("* stamp:", StringComparison.OrdinalIgnoreCase))
            {
                stamp = ValueAfter(line);
            }
            else if (line.StartsWith("* pdustamp:", StringComparison.OrdinalIgnoreCase))
            {
                pdustamp = ValueAfter(line);
            }
            else if (line.StartsWith("* titulo:", StringComparison.OrdinalIgnoreCase))
            {
                titulo = ValueAfter(line);
            }
            else if (line.StartsWith("* sysnmpag:", StringComparison.OrdinalIgnoreCase))
            {
                sysnmpag = ValueAfter(line);
            }
            else if (line.StartsWith("* lordem:", StringComparison.OrdinalIgnoreCase))
            {
                lordem = ValueAfter(line);
            }
            else if (line.StartsWith("* tabela:", StringComparison.OrdinalIgnoreCase))
            {
                tabela = ValueAfter(line);
            }
            else if (line.StartsWith("* private:", StringComparison.OrdinalIgnoreCase))
            {
                isPrivate = ValueAfter(line);
            }
        }

        return BuildPageBody(
            stamp ?? "",
            pdustamp ?? "",
            null,
            null,
            titulo ?? "",
            sysnmpag ?? "",
            lordem ?? "",
            tabela ?? "",
            isPrivate);
    }

    private static void AppendPages(StringBuilder body, IReadOnlyList<PageRow> pages)
    {
        body.AppendLine("================================================================================");
        body.AppendLine($"Páginas do painel (dbo.pdup) — {pages.Count}");
        body.AppendLine("================================================================================");
        if (pages.Count == 0)
        {
            body.AppendLine("(sem páginas registadas em dbo.pdup)");
            body.AppendLine();
            return;
        }

        var index = 0;
        foreach (var page in pages)
        {
            index++;
            var title = !string.IsNullOrWhiteSpace(page.Titulo)
                ? page.Titulo
                : (!string.IsNullOrWhiteSpace(page.Sysnmpag) ? page.Sysnmpag : page.Stamp);
            body.AppendLine($"[{index}] {title}");
            if (!string.IsNullOrWhiteSpace(page.Sysnmpag) && !page.Sysnmpag.Equals(title, StringComparison.OrdinalIgnoreCase))
            {
                body.AppendLine($"    Nome de sistema: {page.Sysnmpag}");
            }

            body.AppendLine($"    Ordem: {page.Lordem}");
            body.AppendLine($"    Tabela: {(string.IsNullOrWhiteSpace(page.Tabela) ? "(n/d)" : page.Tabela)}");
            body.AppendLine($"    Privada: {(page.IsPrivate ? "Sim" : "Não")}");
            body.AppendLine($"    Stamp: {page.Stamp.Replace(',', '.')}");
            body.AppendLine();
        }
    }

    private static string? ValueAfter(string line)
    {
        var idx = line.IndexOf(':');
        if (idx < 0 || idx >= line.Length - 1)
        {
            return null;
        }

        var v = line[(idx + 1)..].Trim();
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    private static bool IsPhcTrue(object? value)
    {
        if (value is null)
        {
            return false;
        }

        if (value is bool b)
        {
            return b;
        }

        var s = Convert.ToString(value)?.Trim();
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        return s is "1" or "-1" or "True" or "true" or ".T." or ".t.";
    }
}
