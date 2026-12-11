using System.Globalization;
using System.Text;

namespace PhcKnowledgeScanner.Collectors.Phc;

/// <summary>
/// Apresentação de eventos alinhada ao ecrã PHC «Eventos do Utilizador».
/// </summary>
public static class PhcEventPresentation
{
    /// <summary>
    /// Valores típicos de <c>dbo.eventos.reacao</c> (ordem do ecrã Desktop).
    /// </summary>
    public static string FormatReacao(object? value)
    {
        var code = NormalizeCode(value);
        return code switch
        {
            "1" => "1 — enviar um email",
            "2" => "2 — mensagem interna",
            "3" => "3 — correr uma expressão",
            "4" => "4 — executar um programa externo",
            "5" => "5 — exportação",
            "6" => "6 — análise avançada",
            "7" => "7 — questionário",
            "8" => "8 — actualizar painel do ecrã",
            _ => string.IsNullOrWhiteSpace(code) ? "(n/d)" : code
        };
    }

    public static string BuildBody(
        string origem,
        string stamp,
        string resumo,
        string ecran,
        string qevento,
        object? reacao,
        object? pdescricao,
        object? inactivo,
        string expressao,
        string econdicao,
        string condicao,
        string? noInterno = null,
        string? ordem = null,
        string? observacoes = null)
    {
        var body = new StringBuilder();
        body.AppendLine($"Evento do utilizador — Framework PHC ({origem})");
        body.AppendLine("Origem: " + (origem.Contains("Web", StringComparison.OrdinalIgnoreCase) ? "dbo.eeventos" : "dbo.eventos"));
        body.AppendLine();
        body.AppendLine($"Descrição: {(string.IsNullOrWhiteSpace(resumo) ? "(sem descrição)" : resumo)}");
        if (!string.IsNullOrWhiteSpace(noInterno))
        {
            body.AppendLine($"Nº Interno: {noInterno}");
        }

        body.AppendLine($"Estado: {PhcActivityState.ToEstado(inactivo)}");
        body.AppendLine($"Stamp: {stamp}");
        body.AppendLine();
        body.AppendLine("--- Dados principais ---");
        body.AppendLine($"Ecrã: {(string.IsNullOrWhiteSpace(ecran) ? "(n/d)" : ecran)}");
        body.AppendLine($"Evento fixo: {(string.IsNullOrWhiteSpace(qevento) ? "(n/d)" : qevento)}");
        if (!string.IsNullOrWhiteSpace(ordem))
        {
            body.AppendLine($"Ordem: {ordem}");
        }

        body.AppendLine($"Reacção: {FormatReacao(reacao)}");
        body.AppendLine($"A expressão é um programa: {(IsPhcTrue(pdescricao) ? "Sim" : "Não")}");
        body.AppendLine();

        var condicaoBody = !string.IsNullOrWhiteSpace(econdicao) ? econdicao : condicao;
        if (!string.IsNullOrWhiteSpace(condicaoBody))
        {
            body.AppendLine("--- Condição lógica ---");
            body.AppendLine(condicaoBody.TrimEnd());
            body.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(expressao))
        {
            body.AppendLine("--- Expressão em XBASE a executar ---");
            body.AppendLine(expressao.TrimEnd());
            body.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(econdicao)
            && !string.IsNullOrWhiteSpace(condicao)
            && !string.Equals(econdicao.Trim(), condicao.Trim(), StringComparison.Ordinal))
        {
            body.AppendLine("--- Condição (campo condicao, distinta de econdicao) ---");
            body.AppendLine(condicao.TrimEnd());
            body.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(observacoes))
        {
            body.AppendLine("--- Observações ---");
            body.AppendLine(observacoes.TrimEnd());
            body.AppendLine();
        }

        return body.ToString();
    }

    /// <summary>Reformata dumps antigos (* EVENTO / * ecran:) para rótulos PHC.</summary>
    public static string? FormatLegacyDump(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (!text.Contains("* EVENTO", StringComparison.Ordinal)
            && !text.Contains("* EEVENTO", StringComparison.Ordinal))
        {
            return text;
        }

        string? stamp = null, resumo = null, ecran = null, qevento = null, reacao = null,
            pdescricao = null, estado = null, no = null, ordem = null;
        var sections = new List<(string Title, string Content)>();
        string? currentSection = null;
        var sectionBuf = new StringBuilder();

        void FlushSection()
        {
            if (currentSection is null)
            {
                return;
            }

            sections.Add((currentSection, sectionBuf.ToString().TrimEnd()));
            currentSection = null;
            sectionBuf.Clear();
        }

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw;
            if (line.StartsWith("*===", StringComparison.Ordinal))
            {
                FlushSection();
                currentSection = line.Trim('*', '=', ' ');
                continue;
            }

            if (currentSection is not null)
            {
                sectionBuf.AppendLine(line);
                continue;
            }

            if (!line.StartsWith('*'))
            {
                continue;
            }

            var body = line.TrimStart('*').Trim();
            var idx = body.IndexOf(':');
            if (idx <= 0)
            {
                continue;
            }

            var key = body[..idx].Trim();
            var val = body[(idx + 1)..].Trim();
            switch (key.ToLowerInvariant())
            {
                case "stamp": stamp = val; break;
                case "resumo": resumo = val; break;
                case "ecran": ecran = val; break;
                case "qevento": qevento = val; break;
                case "reacao": reacao = val; break;
                case "pdescricao": pdescricao = val; break;
                case "estado": estado = val; break;
                case "no":
                case "ninterno":
                case "nointerno": no = val; break;
                case "ordem": ordem = val; break;
            }
        }

        FlushSection();

        var web = text.Contains("* EEVENTO", StringComparison.Ordinal);
        var sb = new StringBuilder();
        sb.AppendLine(web
            ? "Evento do utilizador — Framework PHC (Web)"
            : "Evento do utilizador — Framework PHC (Desktop)");
        sb.AppendLine(web ? "Origem: dbo.eeventos" : "Origem: dbo.eventos");
        sb.AppendLine();
        sb.AppendLine($"Descrição: {(string.IsNullOrWhiteSpace(resumo) ? "(sem descrição)" : resumo)}");
        if (!string.IsNullOrWhiteSpace(no))
        {
            sb.AppendLine($"Nº Interno: {no}");
        }

        if (!string.IsNullOrWhiteSpace(estado))
        {
            sb.AppendLine($"Estado: {estado}");
        }

        if (!string.IsNullOrWhiteSpace(stamp))
        {
            sb.AppendLine($"Stamp: {stamp.Replace(',', '.')}");
        }

        sb.AppendLine();
        sb.AppendLine("--- Dados principais ---");
        sb.AppendLine($"Ecrã: {(string.IsNullOrWhiteSpace(ecran) ? "(n/d)" : ecran)}");
        sb.AppendLine($"Evento fixo: {(string.IsNullOrWhiteSpace(qevento) ? "(n/d)" : qevento)}");
        if (!string.IsNullOrWhiteSpace(ordem))
        {
            sb.AppendLine($"Ordem: {ordem}");
        }

        sb.AppendLine($"Reacção: {FormatReacao(reacao)}");
        if (!string.IsNullOrWhiteSpace(pdescricao))
        {
            sb.AppendLine($"A expressão é um programa: {(IsPhcTrue(pdescricao) ? "Sim" : "Não")}");
        }

        sb.AppendLine();

        foreach (var (title, content) in sections)
        {
            var label = title.Contains("CONDICAO", StringComparison.OrdinalIgnoreCase)
                ? "Condição lógica"
                : title.Contains("EXPRESSAO", StringComparison.OrdinalIgnoreCase)
                    ? "Expressão em XBASE a executar"
                    : title;
            sb.AppendLine($"--- {label} ---");
            sb.AppendLine(content);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string NormalizeCode(object? value)
    {
        if (value is null or DBNull)
        {
            return "";
        }

        if (value is IFormattable f)
        {
            return Convert.ToDecimal(f, CultureInfo.InvariantCulture)
                .ToString("0", CultureInfo.InvariantCulture);
        }

        var s = Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim() ?? "";
        if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            || decimal.TryParse(s, NumberStyles.Any, CultureInfo.GetCultureInfo("pt-PT"), out d))
        {
            return d.ToString("0", CultureInfo.InvariantCulture);
        }

        return s;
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
            _ => IsPhcTrue(Convert.ToString(value, CultureInfo.InvariantCulture))
        };
    }
}
