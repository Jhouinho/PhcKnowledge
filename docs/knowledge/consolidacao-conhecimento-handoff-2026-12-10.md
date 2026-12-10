# PHC Knowledge — consolidação e ponto de retoma

**Data:** 2026-12-10  
**Repositório:** Jhouinho/PhcKnowledge  
**Objectivo:** preservar o conhecimento adquirido, corrigir o ponto de situação e permitir retomar o trabalho num chat novo sem repetir investigações.

## 1. Decisões de âmbito que prevalecem

- **FE e POS estão excluídos do âmbito activo.** Não continuar a investigação funcional/técnica de FE, fecho/reabertura de caixa ou funcionalidades POS. O relatório histórico docs/research/od-ol-tesouraria-ba-fe.md é preservado como registo do trabalho anterior; a sua existência não reabre o tema.
- **PHC Manufactor não é dependência nem prioridade.** A investigação de produção deve incidir exclusivamente no PHC Gestão.
- Para dossiers internos, usar BO/BO2/BI. Não manter VO como prioridade autónoma sem evidência específica que demonstre essa entidade e investigação independente.
- Não criar branches por tema. Esta consolidação usa uma única branch e uma única PR; a main só muda após revisão/integração.
- Não repetir consultas já respondidas. Pedir SQL apenas para dúvidas concretas que dependam de configuração, dados ou comportamento de uma instalação.

## 2. Origens de OL — conhecimento já disponível

**Fonte canónica reutilizável:** [matriz-origens-ol-phc-gestao-2026-12-10.md](matriz-origens-ol-phc-gestao-2026-12-10.md).  
O relatório docs/research/od-ol-tesouraria-ba-fe.md permanece como detalhe histórico; a matriz consolida a classificação e fecha o detalhe estático de PR e OLBB:

| Origem | Evidência encontrada | Estado |
|---|---|---|
| PR | tr_pr_insert cria OL; UPDATE cria/actualiza/elimina conforme PR.lol; DELETE elimina o movimento associado. | Estudado tecnicamente; faltava integrar na navegação. |
| VY | Triggers criam/actualizam OD; não foi encontrada criação directa de OL nos triggers VY. | Origem de previsão OD, não origem directa OL. |
| VZ | Cria OL quando process=1; UPDATE pode criar/actualizar/eliminar conforme estado. | Estudado tecnicamente. |
| OX | Dois movimentos potenciais de transferência, um por cada lado; UPDATE/DELETE pelos stamps correspondentes. | Estudado tecnicamente; validar funcionalmente os dois lados/configurações. |
| OLBB | Criação, actualização e eliminação de movimentos OL de transferência. | Estudado tecnicamente; semântica funcional e condições por validar. |
| OW/OWLI | Lançamento no cabeçalho ou nas linhas, condicionado por ollinhas, owliolcod e ligações a OZ/PO/RE. | Estudado tecnicamente; validar modos funcionais. |
| GPC | Cria OL quando olbancos=1; sincroniza activação, valores e eliminação. | Estudado tecnicamente. |
| FACA | Cria OL quando há valor; UPDATE observado actualiza movimento existente, sem INSERT de reposição. | Parcial; validar transição de zero para valor. |
| FACC | Cria OL quando existem valores de comissão; UPDATE elimina e recria. | Estudado tecnicamente. |
| FACD | Cria OL quando existem valores de custo; UPDATE elimina e recria. | Estudado tecnicamente. |

O inventário não é necessariamente exaustivo de todas as origens presentes no script. Outras origens identificadas noutros pontos (RD, PD, PO, RE, CHF, VR, TB, LO/LM e outras) não devem ser re-investigadas sem pergunta concreta. Distinguir sempre origem directa de OL de origem de previsão OD.

## 3. BIPRECAT — separar conhecimento funcional e mecanismo técnico

**Conhecimento funcional documentado:**
- Cativo reserva stock existente para uma encomenda de cliente.
- Pré-cativo associa encomenda de cliente a quantidades ainda encomendadas a fornecedor.
- Conversão em cativo pode ser automática ou manual conforme configuração.
- O Monitor de Cativação é o processo funcional documentado.

**Evidência SQL observada (actualizada 2026-12-10):**
- BIPRECAT é eliminada em `tr_bi_delete`, `tr_bi_update` (passagem a conferência) e `tr_bo2_update` (anulação lógica).
- Limpeza por lado: `bistampfor` com `resfor=1` e `TS2.precativo=1`; `bistampcli` com `rescli=1` e `TS.cativo=1`.
- Varredura alargada do SQL versionado no repositório: zero INSERT/UPDATE de BIPRECAT; zero escritas a EBIPRECAT.
- REL declara `BIPRECAT.bistamp=bi.bistamp`; não fundir com `bistampfor`/`bistampcli` sem catálogo físico.

**Lacuna técnica real:**
- Criação, actualização e conversão técnica continuam por localizar — provavelmente fora dos triggers versionados (aplicação/Monitor ou objectos SQL não capturados).
- Não assumir que BI2.precatstamp e EBIPRECAT pertencem ao mesmo circuito sem prova.

Fonte canónica: docs/audits/investigacao-funcional-dossiers-internos-stock-cativo-precativo-2026-11-25.md §9.2. Não criar relatório paralelo.

## 4. Matriz de conhecimento por domínio

| Domínio | O que já está documentado | Lacuna que permanece |
|---|---|---|
| FT/FI/TD | Estrutura, configuração e condições dos triggers analisadas. | Ramos condicionais e validação em instalações concretas. |
| BO/BO2/BI | Dossiers, cópia, satisfação de linhas, obistamp, qtt2, reservas e anulação lógica documentados. | Fechar ramos condicionais e validar configurações/cenários reais. |
| BI/SL/ST/SA | Origens condicionais de movimentos e efeitos nos acumulados identificados. | Confirmar circuitos e reversões em ambiente controlado. |
| Transferências | ndos=5: stocks=1, cmstocks=98 (saída), cm2stocks=48 (entrada), trfa=1, producao=0, trocaequi=0; CM2 mudapcpond/mudapcult/entrada confirmados. | Reconciliação BI→SL→SA/ST e reversões em base com dados; não repetir guião nesta CSDefault. |
| STIC/STIL | Inventários físicos e ligação dos movimentos SL ao cabeçalho STIC documentados. | Algoritmo de lançamento, casos sem movimentos e relação por linha; não assumir 1:1 STIL/SL. |
| SAL | Estrutura de saldo detalhado por lote identificada. | Mecanismo que mantém os saldos por localizar. |
| SX | Schema CSDefault; A/B textuais; em 3 bases locais com grelhas `SX.stock` reconcilia 100% com SL assinado (comportamento tipo B). | Causa textual A vs B; prova de definição encriptada; SXX/inventário. |
| SXX | Schema quase gémeo de SX; PK só `sxxstamp`; REL a ST; 0 linhas; sem escritas A/B. | Papel operacional e sincronização com SX não demonstrados. |
| Produção PHC Gestão | Indicador BI.producao e contexto dos movimentos identificados. | Demonstrar circuito de consumo de componentes e entrada de produto acabado no PHC Gestão. Manufactor não é prova. |
| OD/OL | Distinção OD/OL; matriz canónica de origens em matriz-origens-ol-phc-gestao-2026-12-10.md (inclui PR/OLBB). | Validar funcionalmente lacunas marcadas na matriz; não assumir conversão genérica OD→OL. |
| BA/BL/BR/BX/BABR | Estrutura e ligações principais, reconciliação e riscos estáticos documentados. | Validação transaccional; tabelas BA/BR/BABR estavam vazias na baseline consultada; testar risco em tr_babr_delete e operações multi-linha. |
| CH/CHL/OY/OX/OL/CC | Dois cenários reais de devolução em cópia de testes; inversão de transferência em OL observada. | Origem de CHL.contado e efeitos compensatórios em CC/RE por esclarecer; não generalizar os dois cenários. |
| BIPRECAT | Esquema físico em CSDefault (lados cli/for + bostamps); limpezas documentadas; 0 linhas; escrita ausente no SQL legível. | Mecanismo de escrita/conversão (aplicação); papel de EBIPRECAT/BI2.precatstamp; REL `bistamp` ≠ colunas físicas. |

### 4.1 SX/SXX — divergência entre fontes

A PR #42 compara duas exportações:
- Baseline CSDefault202603: os triggers SL analisados não escrevem em SX/SXX.
- Fonte independente: tr_sl_insert/update/delete mantêm SX.stock; triggers BI/BO2 também mantêm compromissos SX (rescli, resfor, rescat, qttrec).

Conclusão: não afirmar genericamente que os triggers não mantêm SX. Há implementações divergentes entre fontes; a causa não está demonstrada. Não atribuir a diferença a versão, módulo ou personalização sem prova. SXX continua sem função operacional demonstrada. A PR #42 não foi integrada; a evidência revalidada está em docs/audits/evidencia-isolada-sx-stock-fontes-triggers-2026-12-10.md.

## 5. Correcções de navegação/documentação

1. Excluir FE/POS das prioridades e do âmbito activo. Preservar o relatório histórico de OD/OL/FE sem o tratar como tarefa aberta.
2. Corrigir VO para BO/BO2/BI no âmbito de dossiers internos; não manter uma prioridade VO independente sem evidência nova.
3. Actualizar as origens OL: PR, VZ, OX, OLBB, OW/OWLI, GPC, FACA/FACC/FACD; classificar VY como origem de OD, não OL directa.
4. Actualizar BIPRECAT sem afirmar que o mecanismo de criação/conversão está conhecido.
5. No grafo estrutural, só desenhar arestas com predicados físicos observados. Relações funcionais/documentadas devem permanecer visualmente distintas.
6. Retirar Manufactor das prioridades de produção; manter a investigação no PHC Gestão.
7. Actualizar a continuidade de Stock: a PR #40 integrou o trabalho relevante; a PR #34 foi substituída/fechada e o guião SQL read-only está na main. Não indicar a antiga branch como activa.
8. D-024/D-025 foram recuperadas selectivamente para a proposta documental da branch `docs/recover-d024-d025-2026-12-10` e submetidas para revisão na PR própria. A PR #30 permanece aberta até essa recuperação ser revista e integrada; não integrar a PR #30 inteira.
9. A divergência SX da PR #42 foi recuperada como evidência isolada revalidada (`docs/audits/evidencia-isolada-sx-stock-fontes-triggers-2026-12-10.md`); a PR #42 em si não é integrada automaticamente.

## 6. Pendências concretas para a próxima sessão

### Sem computador / sem acesso SQL
- A matriz estática de origens OL está materializada em matriz-origens-ol-phc-gestao-2026-12-10.md; não repetir a varredura PR/OLBB/VZ/OX/OW/GPC/FACA.
- Validar apenas as lacunas funcionais marcadas na matriz (FACA, OX/OLBB, OW/OWLI) ou cruzar Enciclopédia para essas origens.
- BIPRECAT: a varredura SQL versionada da escrita está esgotada (só limpezas). Sem SQL de instalação, a próxima via é SX/SXX/inventário ou lacunas funcionais OL; com SQL, pedir esquema BIPRECAT + pesquisa de procedures/funções/views.
- Confrontar os relatórios específicos de SAL, SX/SXX, inventários, produção e devolução de títulos com o índice/grafo.
- Rever a PR de recuperação selectiva D-024/D-025; após integração, fechar a PR #30 como histórica/substituída, preservando branch e commits.

### Quando houver acesso à base
- Guião de transferências/CM2 **já executado** em CSDefault202603 (2026-12-10); ver docs/audits/resultados-sql-transferencias-cm2-biprecat-2026-12-10.md. Não repetir.
- Esquema BIPRECAT/EBIPRECAT já obtido na mesma passagem.
- Reversões de transferência e SX/SXX: só com consultas específicas ou cópia com dados; CSDefault sem BO/BI/SL.

## 7. Regras para continuar

- Não alterar dados PHC nem executar testes destrutivos.
- Não converter ausência de evidência em prova de ausência.
- Não generalizar resultados de uma instalação para todas.
- Não criar branches por cada área; manter uma única linha de consolidação documental.
- Não duplicar relatórios: actualizar a fonte canónica ou o índice/grafo.
- Preservar a distinção entre documentação PHC, código standard, configuração instalada, observação empírica e interpretação.
- Não reabrir FE/POS nem Manufactor como âmbito de investigação.

## 8. Ponto de entrada para o novo chat

Começar por este documento e depois ler:
1. docs/knowledge/matriz-origens-ol-phc-gestao-2026-12-10.md
2. docs/knowledge/indice-investigacao-funcional-phc-continuidade-2026-11-27.md
3. docs/audits/grafos-phc-funcional-e-estrutural-2026-11-25.md
4. docs/research/od-ol-tesouraria-ba-fe.md (usar apenas OD/OL/BA/BL/BR/BX/BABR; FE é histórico excluído)
5. docs/audits/investigacao-funcional-dossiers-internos-stock-cativo-precativo-2026-11-25.md
6. docs/knowledge/continuity-stock-phc-gestao-2026-11-27.md
7. docs/audits/investigacao-tecnica-stock-grelhas-sx-sxx-2026-11-26.md
8. docs/audits/investigacao-ciclo-devolucao-titulos-2026-11-27.md

**Não começar uma nova investigação de raiz.** Pacote #44 na main; classificação comportamental SX (tipo B nas bases com grelhas) em classificacao-instalacoes-sx-stock-familia-2026-12-10.md. Próximo: SXX/inventário, ou comparar exportação descriptografada com Fonte B.


## 9. D-024/D-025 — recuperação documental selectiva

A proposta recupera o objectivo de descoberta progressiva de conhecimento funcional (D-024) e a camada conceptual independente para persistir conhecimento derivado (D-025). A captura técnica continua a ser recolhida pelo Scanner e materializada no SQL Server segundo D-016; o ZIP é eliminado apenas após verificação integral. A eliminação do ZIP não elimina a captura materializada, os receipts, a proveniência ou o histórico.

A camada funcional guarda interpretações, relações, hipóteses e conclusões ligadas às evidências materializadas. Não define ainda schema físico, API, contrato de importação ou alterações ao Scanner. A PR #30 não deve ser integrada integralmente; a sua decisão e conteúdo são substituídos apenas depois da revisão e integração da PR selectiva.
