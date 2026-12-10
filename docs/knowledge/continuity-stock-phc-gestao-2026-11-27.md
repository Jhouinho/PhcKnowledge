# Ponto de continuidade — investigação de stocks PHC Gestão

**Data:** 27-11-2026  
**Repositório:** `Jhouinho/PhcKnowledge`  
**Estado de integração:** conteúdo relevante integrado na `main` pela PR #40; PR #34 substituída/fechada. Esta nota é continuidade histórica, não indicação de branch activa.  
**Documento-base:** `docs/knowledge/phc-stock-production-investigation-handoff-2026-11-25.md`  
**Investigação complementar:** `docs/audits/investigacao-tecnica-stock-grelhas-sx-sxx-2026-11-26.md`

## Âmbito activo

A continuação desta investigação deve concentrar-se no **PHC Gestão** e no funcionamento dos movimentos e saldos de stock. O PHC Manufactor deixa de ser uma dependência ou prioridade da investigação. A informação Manufactor já recolhida mantém-se apenas como contexto histórico/complementar; não deve orientar as conclusões sobre o PHC Gestão.

## Conhecimento já consolidado

- `BI`, `FI` e `FN` são três origens identificadas de movimentos `SL`, sob condições/configurações distintas.
- `SL` representa movimentos; `ST` contém acumulados globais por artigo; `SA` contém acumulados por artigo/armazém.
- No circuito de transferência observado em `tr_bi_insert`, uma linha BI pode originar dois movimentos SL: principal em `BI.armazem` com `TS.cmstocks`, e complementar em `BI.ar2mazem` com `TS.cm2stocks`; o segundo usa `SL.slstamp = 'T' + BI.bistamp`.
- O tratamento de `SL.trfa` nos triggers de stock distingue os acumulados globais dos saldos por armazém. A interpretação funcional é que a transferência redistribui stock entre armazéns sem alterar o total global, mas os sinais/códigos CM2 ainda têm de ser confirmados.
- Reservas/cativações e quantidades especiais não devem ser confundidas com movimentos físicos.
- A investigação de `SX/SXX` concluiu que o mecanismo de actualização de `SX.stock` continua por localizar; não assumir que os triggers SL o actualizam.
- A configuração previamente observada para o dossier `TS.ndos = 5` inclui `TS.stocks = 1`, `TS.cmstocks = 98` e `TS.cm2stocks = 48`. Foi também observada a ligação `TS.tsstamp = TS2.ts2stamp`. Estes valores são evidência já recolhida, não devem ser novamente pedidos sem necessidade.

## Pendências SQL — estado 2026-12-10

Guião: [`docs/sql/pendentes-transferencias-stock-phc-gestao-2026-11-27.sql`](../sql/pendentes-transferencias-stock-phc-gestao-2026-11-27.sql)  
Resultados e interpretação: [`docs/audits/resultados-sql-transferencias-cm2-biprecat-2026-12-10.md`](../audits/resultados-sql-transferencias-cm2-biprecat-2026-12-10.md)

| Pergunta | Valor em `CSDefault202603` |
|---|---|
| `TS.trfa` (ndos=5) | **1** |
| `TS.producao` | **0** |
| `TS2.trocaequi` | **0** |
| Identificador CM2 | coluna **`cm`**; descrição `cmdesc` |
| CM2 98 | Saida p/trf; `mudapcpond=0`; `mudapcult=0`; `entrada=0` |
| CM2 48 | Entrada p/trf; `mudapcpond=0`; `mudapcult=1`; `entrada=1` |

Confirmação prévia mantida: `stocks=1`, `cmstocks=98`, `cm2stocks=48`, ligação `TS.tsstamp=TS2.ts2stamp`.

**Interpretação fechada ao nível de configuração:** movimento principal (armazém origem) = 98/saída; complementar (destino) = 48/entrada; com `trfa=1`, `ST.stock` global não deve variar e `SA` redistribui. Sem linhas BI/SL nesta base para reconciliar uma transferência real.

Não repetir o guião nesta base salvo mudança de configuração.

## Próxima sequência de trabalho

1. ~~Fechar pendências SQL de TS/TS2/CM2~~ — concluído em 2026-12-10.
2. Sentido de `cmstocks`/`cm2stocks` fechado para o dossier 5 (98 saída / 48 entrada).
3. Reconciliação `TS → BI → SL → SA/ST` e reversões: apenas em cópia descartável com dados; não nesta CSDefault vazia de BO/BI.
4. Schema SX/SXX fechado em 2026-12-10 ([investigação SX/SXX §13](../audits/investigacao-tecnica-stock-grelhas-sx-sxx-2026-11-26.md)); falta mecanismo de `SX.stock` e lançamento de inventário.

## Regras de rigor

- Distinguir evidência directa no SQL, documentação funcional, inferência e validação em runtime.
- Não inferir o sinal de um movimento pelo nome do campo ou código; confirmar a configuração CM2.
- Não inventar colunas: confirmar primeiro o esquema real.
- Não assumir que ausência de uma operação num ficheiro de triggers significa ausência de funcionalidade no PHC.
- Não executar alterações em produção; testes de alteração/anulação exigem ambiente controlado.
- Actualizar a documentação canónica e o grafo de relações quando uma conclusão for demonstrada.

## Estado do repositório

O conteúdo de stock foi integrado na `main` pela PR #40; a PR #34 foi substituída/fechada. O guião SQL está versionado na `main`. Não retomar a branch antiga nem criar branches por cada conjunto de pendências.

## Como retomar num chat novo

Começar por ler este documento e o documento-base/auditoria referidos no cabeçalho. Não repetir a investigação desde o início. Se ainda não houver acesso ao SQL Server, continuar a análise estática dos triggers. Quando houver acesso, executar o guião SQL indicado em “Pendências SQL” e fechar apenas as lacunas com os resultados reais.


## Actualização de continuidade — 10-12-2026

- A PR #40 integrou na main o trabalho de stock/transferências; a PR #34 foi substituída/fechada. A referência à antiga branch foi corrigida.
- O guião SQL foi executado em `CSDefault202603`; resultados em [resultados-sql-transferencias-cm2-biprecat-2026-12-10.md](../audits/resultados-sql-transferencias-cm2-biprecat-2026-12-10.md).
- Dossier 5: `trfa=1`, `producao=0`, `trocaequi=0`, CM2 98=saída / 48=entrada.
- Próximo: SX/SXX/inventário ou teste controlado de transferência noutra base; FE/POS excluídos.
- Consultar docs/knowledge/consolidacao-conhecimento-handoff-2026-12-10.md para a matriz global.
