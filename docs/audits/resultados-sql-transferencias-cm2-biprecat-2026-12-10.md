# Resultados SQL read-only — transferências CM2 e BIPRECAT

**Data:** 2026-12-10  
**Base:** `CSDefault202603` (instância local)  
**Modo:** apenas SELECT / metadados  
**Guião de origem:** `docs/sql/pendentes-transferencias-stock-phc-gestao-2026-11-27.sql`  
**Script auxiliar:** `tools/run_csdefault_readonly_queries.ps1` (credenciais via `ConsoleApp/appsettings.Local.json`, sem password no repositório)

## 1. Respostas às perguntas de continuidade Stock

| Pergunta | Resultado em CSDefault202603 |
|---|---|
| `TS.trfa` no dossier 5 | **1** |
| `TS.producao` no dossier 5 | **0** |
| `TS2.trocaequi` associado | **0** |
| Campos que identificam códigos CM2 | Coluna **`cm`** (numeric); descrição em **`cmdesc`** |
| `mudapcpond` / `mudapcult` para 98 e 48 | Ver tabela abaixo |
| Reflexo em SL / SA / ST | Ver interpretação §3 |

### 1.1 Dossier `TS.ndos = 5`

| Campo | Valor |
|---|---|
| `nmdos` | Trf entre armazéns |
| `tsstamp` = `TS2.ts2stamp` | `GEN99072646967.366000005` |
| `stocks` | 1 |
| `cmstocks` | 98 |
| `cm2stocks` | 48 |
| `trfa` | 1 |
| `producao` | 0 |
| `cativo` / `rescli` / `resfor` | 0 / 0 / 0 |
| `TS2.trocaequi` | 0 |
| `TS2.precativo` | 0 |

Confirma a evidência prévia (`stocks=1`, `cmstocks=98`, `cm2stocks=48`) e fecha `trfa`/`producao`/`trocaequi`.

### 1.2 CM2 — códigos 98 e 48

Esquema `dbo.CM2` (14 colunas): `cm2stamp`, `cmdesc`, `cm`, `mudapcpond`, `mudapcult`, auditoria, `marcada`, `obrigacpsl`, `entrada`.

| `cm` | `cmdesc` | `mudapcpond` | `mudapcult` | `entrada` |
|---:|---|---:|---:|---:|
| 98 | Saida p/trf | 0 | 0 | 0 |
| 48 | Entrada p/trf | 0 | 1 | 1 |

## 2. Interpretação (estática + configuração observada)

Cruzamento com `docs/sources/triggers phc.sql` (`tr_bi_insert` / `tr_sl_*`):

1. **Dois movimentos SL** quando `TS.stocks=1` e `TS.trfa=1`:  
   - principal em `BI.armazem` com `TS.cmstocks` → **98 / Saida p/trf**;  
   - complementar em `BI.ar2mazem` com `TS.cm2stocks` → **48 / Entrada p/trf** (`SL.slstamp` derivado `T`+`bistamp`).
2. **Direcção quantitativa:** nos triggers SL, `cm<50` trata-se como sentido «entrada» no cálculo de stock e `cm>=50` como «saída». Isto alinha com `CM2.entrada` (48→1, 98→0).
3. **`trfa=1`:** actualização de `ST.stock` exige `trfa=0`. Nesta transferência o total global em ST **não** deve variar; `SA.stock` redistribui entre armazéns.
4. **`mudapcpond=0`** em ambos: estes códigos não activam o ramo de preço médio ponderado quando esse ramo exige `mudapcpond=1`.
5. **`mudapcult=1` só em 48:** o código de entrada de transferência pode participar na actualização do último custo, mas os caminhos observados em `tr_sl_*` restringem recalculos com `trfa=0` (salvo excepções de parâmetro). Não afirmar efeito de custo nesta instalação sem teste controlado.
6. **`producao=0` e `trocaequi=0`:** o ramo que substitui o código principal por `cm2stocks` (produção/troca de equipamento) **não** se aplica a este dossier 5.

Limite: `BI`/`BO`/`SL` estão vazios nesta base; não houve reconciliação transaccional de uma transferência real.

## 3. BIPRECAT — esquema físico na instalação

### 3.1 Colunas `dbo.BIPRECAT`

`biprecatstamp`, `bostampcli`, `bostampfor`, `bistampcli`, `bistampfor`, `ousrinis`, `ousrdata`, `ousrhora`, `usrinis`, `usrdata`, `usrhora`, `marcada`, `bostamp`

- PK: `pk_biprecat` em `biprecatstamp`
- Contagem: **0** linhas

### 3.2 Colunas `dbo.EBIPRECAT`

`ebiprecatstamp`, `bostampcli`, `bostampfor`, `bistampcli`, `bistampfor`, `bostamp`, `ebostamp`, auditoria, `marcada`

- PK: `pk_ebiprecat` em `ebiprecatstamp`
- Contagem: **0** linhas

### 3.3 `BI2.precatstamp`

Existe em `dbo.BI2` (char 25). Continua **sem prova** de pertencer ao mesmo circuito operacional que BIPRECAT.

### 3.4 REL vs físico

REL oficial declara `BIPRECAT.bistamp = bi.bistamp`. No catálogo físico de `CSDefault202603` **não existe** coluna `BIPRECAT.bistamp`; existem `bistampcli` e `bistampfor`. A declaração REL não deve ser usada como predicado físico único.

### 3.5 Objectos programáveis / triggers instalados

- Pesquisa em `sys.sql_modules` (definições legíveis) por BIPRECAT/SX/SXX: **0** hits.
- `OBJECT_DEFINITION` dos triggers `tr_bi_*`, `tr_sl_*`, `tr_bo2_update` devolve NULL nesta instalação (comportamento compatível com encriptação/definição não legível), pelo que a ausência de hits **não** prova ausência de lógica — o script standard versionado continua a ser a fonte legível de limpezas BIPRECAT.

Escrita INSERT/UPDATE de BIPRECAT: continua por localizar fora do SQL legível (aplicação / objectos não legíveis).

## 4. Próximos passos concretos

1. Actualizar continuidade Stock / grafo com `trfa=1` e papéis CM2 98/48 (feito nesta continuidade documental).
2. Sem dados BI/SL nesta base: não forçar teste de transferência aqui; usar cópia descartável se for necessário validar SA/ST e `mudapcult`.
3. BIPRECAT: com esquema fechado, a lacuna restante é o mecanismo de escrita (aplicação); não repetir varredura de triggers versionados.
4. Retomar SX/SXX estaticamente ou com pesquisas específicas agora que CM2/transferência está fechada ao nível de configuração.

## 5. Proveniência

Consultas executadas em 2026-12-10 sobre `CSDefault202603`. Resultados brutos locais (não versionados por `.gitignore` de `artifacts/`) sob `docs/artifacts/sql-csdefault-2026-12-10/` quando gerados pela máquina de análise.
