# Evidência isolada — divergência SX.stock entre exportações de triggers

**Data:** 2026-12-10  
**Origem da pista:** [PR #42](https://github.com/Jhouinho/PhcKnowledge/pull/42) (não integrada)  
**Método:** revalidação local das duas exportações presentes no repositório; sem merge da PR; sem atribuir causa (versão/módulo/custom).  
**Documento canónico de SX/SXX:** [investigacao-tecnica-stock-grelhas-sx-sxx-2026-11-26.md](investigacao-tecnica-stock-grelhas-sx-sxx-2026-11-26.md)

## 1. Fontes comparadas (ficheiros no workspace)

| Fonte | Caminho | SHA1 actual (2026-12-10) | Escrita `SX.stock` |
|---|---|---|---|
| A — baseline desta linha | `docs/sources/triggers phc.sql` | `ca91659d0c978a42706b3eaa8f61ef1af3fbf0f9` | **Não** |
| B — exportação Scanner | `PhcKnowledgeScanner/triggers phc.sql` | `a3a527b38659e10558f621cc9945bfe06ffa0310` | **Sim** em `tr_sl_*` |

Os SHA citados na PR #42 diferem destes; os valores acima foram recalculados nesta passagem. Não identificar a instalação da Fonte B no repositório público.

## 2. Fonte A — o que existe e o que falta

Confirmado nesta exportação:
- `tr_sgc_update` / `tr_sgt_update`: actualizam `SX.cor` / `SX.tam`.
- `tr_sgc_delete` / `tr_sgt_delete`: eliminam linhas SX pela dimensão removida (`DELETE SX FROM SX ...`).
- Triggers `tr_sl_*`: actualizam `ST`/`SA`; **zero** `SX.stock`, **zero** `INSERT INTO SX`, **zero** `SXX`.

Nota: a PR #42 afirmava que a Fonte A não referia SX de todo; isso **não** se verifica no ficheiro actual (há SGC/SGT). A conclusão correcta para A é: **não mantém `SX.stock`**, mas **mantém dimensões de catálogo**.

## 3. Fonte B — manutenção de `SX.stock` e criação de combinações

Revalidado em `PhcKnowledgeScanner/triggers phc.sql`:

### 3.1 `tr_sl_insert` / `tr_sl_update` / `tr_sl_delete`

- **Criação:** `INSERT INTO SX (sxstamp, armazem, ref, cor, tam, ststamp)` quando a combinação falta e dimensões estão preenchidas (insert/update). O INSERT **não** lista `stock` (valor inicial = default do schema; em CSDefault o default de `stock` é 0).
- **Saldo:** `UPDATE SX SET sx.stock = sx.stock ± qtt` com a mesma regra de sentido que ST/SA: `cm < 50` entrada, caso contrário saída.
- **Filtro temporal:** ramos sujeitos a `datalc >= @@STICLASTDATE` (corte derivado de STIC), como nos acumulados ST/SA.
- **Transferências:** na Fonte B, a actualização de SX **não** exige `trfa=0` (ao contrário de `ST.stock`). Interpretação coerente: SA/SX redistribuem por armazém/grelha; ST global fica estável quando `trfa=1`.

### 3.2 Compromissos em SX via BI/BO2 (distintos de `SX.stock`)

Na Fonte B, `tr_bi_*` / anulação `tr_bo2_update` mantêm em SX:
- `rescli`, `resfor`, `rescat`, `qttrec`
- podem criar linha SX com esses campos quando falta a combinação

Não confundir compromissos com stock físico.

### 3.3 SXX

Nas duas fontes: **nenhuma** referência a `SXX` nos triggers SL/BI/BO2/SGC/SGT analisados.

## 4. Riscos estáticos da Fonte B (não reproduzidos)

1. Criação SX em statements multi-linha: `IF NOT EXISTS` sobre o conjunto `inserted` pode impedir criação de combinações em falta se já existir pelo menos uma.
2. Ramos `rescat` sem a mesma agregação por combinação que `rescli`/`resfor`/`qttrec`.
3. Mistura de condições `cor/tam` parciais vs exigência de ambos no INSERT.

## 5. Cruzamento com schema CSDefault (já recolhido)

- PK SX `(ref, armazem, cor, tam)` alinha com a chave usada nos UPDATE da Fonte B.
- Default `stock = 0` torna o INSERT sem coluna `stock` inicializável a zero nesta baseline.
- Triggers instalados na CSDefault têm definição não legível; **não** se prova que a instalação tenha a Fonte A ou a Fonte B.

## 6. Conclusão reutilizável

1. **Não** afirmar genericamente que «os triggers SL não mantêm SX».
2. Nesta linha de trabalho, a **Fonte A** não escreve `SX.stock`; a **Fonte B** escreve.
3. A causa da divergência **não** está demonstrada.
4. SXX continua sem escritor nestas exportações.
5. A PR #42 permanece **fora** da main; este documento recupera apenas evidência revalidada.

## 7. Próximo passo / continuação

Classificação comportamental local (2026-12-10):  
[classificacao-instalacoes-sx-stock-familia-2026-12-10.md](classificacao-instalacoes-sx-stock-familia-2026-12-10.md).

Onde há grelhas em uso nas bases analisadas, `SX.stock` reconcilia com o somatório assinado de SL (modelo Fonte B / equivalente). Definições instaladas continuam ilegíveis — documentar sempre a fonte SQL quando for textual.
