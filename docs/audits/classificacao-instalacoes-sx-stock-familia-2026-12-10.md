# Classificação de instalações — família SX.stock (A vs B)

**Data:** 2026-12-10  
**Método:** read-only em SQL Server local; definições de triggers ilegíveis em todas as bases consultadas; classificação por **comportamento de dados** + ficheiros de exportação.  
**Não identifica clientes** nos resultados publicados — apenas nomes técnicos de bases locais de análise.

## 1. Limite das definições instaladas

Em todas as bases listadas abaixo, `OBJECT_DEFINITION` de `tr_sl_*` / `tr_bi_*` devolve NULL (corpo não legível). Não foi possível classificar A/B pelo texto do trigger instalado.

Exportações de referência no repositório:
- **Fonte A:** `docs/sources/triggers phc.sql` — sem `SX.stock` nos `tr_sl_*`
- **Fonte B:** `PhcKnowledgeScanner/triggers phc.sql` — com `SX.stock` e criação de combinações

## 2. Sondagem comportamental

Heurística (sem expor referências):
1. Contar `SL` com cor e tamanho preenchidos (`sl_grid`).
2. Contar `SX` com `stock <> 0`.
3. Numa amostra de combinações SX com stock ≠ 0, comparar  
   `SX.stock` vs `SUM(CASE WHEN SL.cm < 50 THEN SL.qtt ELSE -SL.qtt END)` na mesma chave `(ref, armazem, cor, tam)`.

Esta fórmula é a da Fonte B nos `tr_sl_*`. Um match sistemático **não prova** que o trigger instalado seja byte-a-byte a Fonte B (pode ser aplicação ou outra rotina equivalente), mas demonstra manutenção activa de `SX.stock` alinhada com esse modelo.

## 3. Resultados por base

| Base (técnica) | SL | SX | SX stock≠0 | SL com grelha | Match amostra SX↔SL | Classificação |
|---|---:|---:|---:|---:|---|---|
| CSDefault202603 | 0 | 0 | 0 | 0 | — | Indeterminada (vazia) |
| dfblock | 70206 | 0 | 0 | 0 | — | Indeterminada (sem movimentos de grelha) |
| Digicanola | 159197 | 0 | 0 | 0 | — | Indeterminada (sem movimentos de grelha) |
| ecoinside2026 | 2108 | 0 | 0 | 0 | — | Indeterminada (sem movimentos de grelha) |
| blivo2026 | 84659 | 2494 | 96 | 6429 | **96/96** | **Comportamento compatível com Fonte B** |
| fairutale20250311 | 11693 | 20437 | 673 | 7349 | **200/200** | **Comportamento compatível com Fonte B** |
| Rosueto_20260506 | 3731 | 930 | 115 | 836 | **115/115** | **Comportamento compatível com Fonte B** |

Nenhuma base local mostrou o padrão «muitos SL de grelha + SX.stock sistematicamente desalinhado ou sempre zero com linhas SX», que seria o candidato comportamental a Fonte A com grelhas em uso.

## 4. Conclusões

1. Onde há grelhas em uso nas bases locais analisadas, **`SX.stock` está reconciliável a 100% com o somatório assinado de SL** na amostra.
2. Isso torna operacionalmente correcto, para essas bases, assumir manutenção de saldo por grelha no modelo Fonte B / equivalente — **sem** afirmar identidade do script encriptado.
3. Bases sem `cor`/`tam` em SL não permitem classificar a família do trigger.
4. A CSDefault continua útil para schema/config, não para runtime de grelhas.

## 5. Próximos passos

1. Quando houver exportação descriptografada de uma instalação «compatível B», comparar SHA/corpo com a Fonte B.
2. Procurar uma instalação com grelhas e `SX.stock` que **não** reconcilie com SL — seria evidência comportamental de outro mecanismo (ou Fonte A + manutenção aplicacional).
3. SXX e lançamento de inventário continuam lacunas independentes.

## 6. Relação com a PR #42

A evidência textual A/B foi recuperada em [evidencia-isolada-sx-stock-fontes-triggers-2026-12-10.md](evidencia-isolada-sx-stock-fontes-triggers-2026-12-10.md). Este documento acrescenta classificação comportamental local. A PR #42 não precisa de permanecer aberta para esse conteúdo.
