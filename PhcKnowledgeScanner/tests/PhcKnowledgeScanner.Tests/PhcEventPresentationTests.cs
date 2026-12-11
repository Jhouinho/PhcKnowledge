using PhcKnowledgeScanner.Collectors.Phc;

namespace PhcKnowledgeScanner.Tests;

public class PhcEventPresentationTests
{
    [Theory]
    [InlineData(3, "correr uma expressão")]
    [InlineData(1, "enviar um email")]
    [InlineData("2", "mensagem interna")]
    public void FormatReacao_maps_phc_desktop_codes(object code, string expectedFragment)
    {
        var text = PhcEventPresentation.FormatReacao(code);
        Assert.Contains(expectedFragment, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FormatLegacyDump_rewrites_event_headers_to_phc_labels()
    {
        var legacy =
            """
            * EVENTO
            * stamp: ADM23041837040,466316916
            * resumo: HCA :: Procedimentos envio de email
            * ecran: HCA_CCMAIL
            * qevento: Consultar
            * reacao: 3
            * pdescricao: True
            * estado: Activo
            * inactivo: False

            *=== CONDICAO (econdicao) ===
            .t.

            *=== EXPRESSAO (expressao) ===
            Public PvEmpresa
            """;

        var formatted = PhcEventPresentation.FormatLegacyDump(legacy);
        Assert.NotNull(formatted);
        Assert.Contains("Descrição: HCA :: Procedimentos envio de email", formatted);
        Assert.Contains("Ecrã: HCA_CCMAIL", formatted);
        Assert.Contains("Evento fixo: Consultar", formatted);
        Assert.Contains("correr uma expressão", formatted);
        Assert.Contains("--- Condição lógica ---", formatted);
        Assert.Contains("--- Expressão em XBASE a executar ---", formatted);
        Assert.Contains("Public PvEmpresa", formatted);
        Assert.DoesNotContain("* qevento:", formatted);
    }

    [Fact]
    public void BuildBody_includes_no_interno_and_reaction_label()
    {
        var body = PhcEventPresentation.BuildBody(
            "Desktop",
            "ADM1.2",
            "HCA :: Procedimentos envio de email",
            "HCA_CCMAIL",
            "Consultar",
            3,
            true,
            false,
            "Public x",
            ".t.",
            "",
            "20028",
            "0",
            null);

        Assert.Contains("Nº Interno: 20028", body);
        Assert.Contains("Reacção: 3 — correr uma expressão", body);
        Assert.Contains("A expressão é um programa: Sim", body);
    }
}
