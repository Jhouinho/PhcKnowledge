# Scanner Desktop — Dashboard, dimensões de stock e monitorização

**Data:** 2026-12-11  
**Âmbito:** `PhcKnowledgeScanner` (Desktop WPF + collector SQL)  
**Branch de origem:** `feature/scanner-desktop-health-ux-2026-12-11` (PR #50)

Documento de referência para o que o Desktop mostra sobre a instalação após uma recolha, incluindo a detecção de **cores**, **tamanhos** e **lotes**. Complementa [PROJECT-STATUS.md](PROJECT-STATUS.md) e o [README do Scanner](../README.md).

## Páginas do Desktop (não existe «Monitor»)

O Scanner Desktop **não** tem uma página, módulo ou comando chamado **Monitor**. A navegação actual é:

| Tag / página | Função |
| --- | --- |
| Ligação | Ligação SQL Server e arranque da recolha |
| Recolha | Progresso e estado da execução em curso |
| **Dashboard** | Resumo da última recolha / workspace: KPIs, perfil de utilização, saúde (lixo, colunas), alertas e aviso de dimensões de stock |
| Inventário | Tabelas da captura |
| Explorador | Objectos técnicos e personalizações |
| Análise | Relações declaradas e derivadas |
| Exportação | Export ZIP / IKP |

O **Dashboard** é a superfície de monitorização da captura no Desktop: lê o workspace SQLite já recolhido; não consulta a instalação PHC em contínuo nem o Host do Knowledge.

> Nota: `PackageReceiptOperationsMonitor` pertence ao **PhcKnowledge.Host** (recepção IKP), não ao Scanner Desktop. Ver [package-receipt-host-operations](../../docs/architecture/package-receipt-host-operations-2026-11-17.md).

## Dimensões de stock — probe na recolha

Durante o inventário de tabelas (`SqlServerStructureCollector`), a recolha faz um probe **SELECT-only com `EXISTS`** (sem `COUNT_BIG`) e materializa o objecto `phc.stock_dimensions` (`ObjectId` estável: `phc.stock_dimensions:installation`). O tooltip mostra evidência booleana (ex.: «SX.cor com valor não vazio»), não totais.

| Sinal | Evidência preferida | Tabelas / colunas |
| --- | --- | --- |
| Cores | Valor não vazio e/ou catálogo com pelo menos uma linha | `SX.cor`, `SGC` |
| Tamanhos | Idem | `SX.tam`, `SGT` |
| Lotes | Idem (mesmo critério de «usado») | `SL.lote`, `ST.usalote` |

Estados por dimensão: `used` | `not_used` | `absent` | (em fallback antigo) `unknown`.

Código: `CollectStockDimensionSignalsAsync` em `PhcKnowledgeScanner.Collectors` / SQL; análise em `StockDimensionAnalytics`.

**Exportação:** o objecto `phc.stock_dimensions` é análise local do Dashboard (`DashboardLocalAnalysis`). Fica no workspace SQLite para a UI e **não** entra no ZIP de personalizações nem no pacote IKP / Object Index. O inventário de tabelas (ex.: `SX`, `SGC`) continua a ser exportado normalmente. Candidatos a lixo e alertas de saúde são calculados só no render do Dashboard — não são objectos persistidos nem ficheiros de exportação.

### Workspaces antigos (sem o objecto probe)

Se o workspace não tiver `phc.stock_dimensions`, o Desktop estima a partir do inventário de tabelas (ex.: linhas em `SGC`/`SGT`). **Lotes** e confirmação por valores em `SX`/`SL` ficam incompletos até **nova recolha**.

## Aviso textual no Dashboard

Em vez de chips separados, o Dashboard mostra **uma frase** sob o cabeçalho da instalação, só com sinais em estado **usado**:

| Sinais usados | Frase |
| --- | --- |
| só cores | `Esta instalação usa cores.` |
| cores + tamanhos | `Esta instalação usa cores e tamanhos.` |
| os três | `Esta instalação usa cores, tamanhos e lotes.` |
| nenhum | *(nada é mostrado)* |

Ordem fixa na frase: **cores → tamanhos → lotes**. Lotes entram na mesma regra que cores e tamanhos (sem tratamento especial na UI).

Implementação: `StockDimensionAnalytics.FormatUsageNotice` / `StockDimensionProfile.UsageNotice`; render em `DashboardPresenter.RenderInstallMeta` (`PanelInstallMeta`).

## Relação com o resto do Dashboard (PR #50)

Na mesma linha de trabalho, o Dashboard também apresenta:

- perfil heurístico de utilização (módulos, volumes, alertas de consistência);
- candidatos a lixo e carga de colunas vs limite PHC 255;
- exclusão de pacotes conhecidos (ex.: Syslog KApps / `u_kapps*`) dos candidatos a lixo;
- **lixo sem `dbo.dic`:** só padrões de nome (BACKUP%/tmp/cópia/teste); o catálogo embutido `phc_official_tables.txt` (~80 nomes) **não** marca lixo — evita falsos positivos em tabelas core ausentes dessa lista (ex.: `sx`, `sa`, `sgc`).

Esses blocos são independentes do aviso de dimensões; todos consomem objectos já no workspace.

## Testes

`PhcKnowledgeScanner.Tests.StockDimensionAnalyticsTests` cobre o probe vs fallback e a composição das frases (incluindo lotes no mesmo formato).
