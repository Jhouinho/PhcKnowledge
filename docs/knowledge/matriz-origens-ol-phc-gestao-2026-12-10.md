# Matriz de origens de OL — PHC Gestão

**Data:** 2026-12-10  
**Estado:** conhecimento reutilizável — análise estática do script standard; validação funcional/runtime pendente onde indicado  
**Base de referência do script:** `docs/sources/triggers phc.sql`  
**Detalhe histórico:** [Investigação de tesouraria OD/OL](../research/od-ol-tesouraria-ba-fe.md)  
**Âmbito:** movimentos efectivos `OL`. FE/POS excluídos. Não há conversão genérica `OD → OL`.

## 1. Como ler esta matriz

| Classificação | Significado |
|---|---|
| origem directa | O trigger da tabela cria/actualiza OL a partir dos dados da própria operação |
| origem directa condicional | A criação depende de flags/configuração/estado explícitos |
| só OD | Escreve previsões em OD; sem INSERT directo de OL encontrado |
| só limpeza | Elimina OL associado; criação/UPDATE de OL não encontrados |
| paralelo OD+OL | A mesma operação mantém OD (pendente) e cria OL (liquidação) em ramos distintos |

Camadas de evidência:
1. **Estático** — comportamento lido no script de triggers.
2. **Configuração** — valores observados numa instalação (quando citados).
3. **Funcional pendente** — semântica de negócio ou transição ainda por validar.

Não generalizar o script standard para todas as instalações. Triggers instalados podem estar encriptados ou diferir.

## 2. Matriz canónica

| Origem | `OL.origem` / ligação | INSERT | UPDATE | DELETE | Condições principais | Classificação | Lacuna funcional |
|---|---|---|---|---|---|---|---|
| FT | `FT` / `OL.ftstamp` | Sim | Actualiza; pode inserir; anulação elimina | Via anulação/eliminação associada | `TD.lancaol=1`; dados TD/FT2/FT3/OC | origem directa condicional | Ramos condicionais e validação em instalação |
| RE | `RE` / `restamp` (+ 2.º local) | No update quando processado | Cria/actualiza | Elimina associados | `process=1` e `TSRE.movinc=0`; pode 2.º local | origem directa condicional | Runtime; séries com `movinc` diferente |
| RD | `RD` / `rdstamp` | Sim | Actualiza | Limpa OL/CC/CH | `TSRD.regrd` define entrada vs devolução; cheque pode criar CH | origem directa | Runtime |
| PD | `PD` / `pdstamp` | Sim | Actualiza | Limpa OL/FC | Valor `total - ivacativado`; cheque → CHF | origem directa | Runtime |
| PO | `PO` / `postamp` (+ 2.º local) | Quando processado | Cria/actualiza/remove conforme `process` | Limpa OL/FC | `process=1`; possível 2.º OL (`totol2`/`etotol2`) | origem directa condicional | Runtime |
| LM / LR | `LR` / stamps do título/operação | Sim (CM elegíveis) | Sim (CM + `currec`) | Limpa associados | OL para CM de cobrança; OD em paralelo para saldo pendente | paralelo OD+OL | Semântica completa dos CM |
| LO / LP | `LP` / stamps do título/operação | Sim (CM 4/29/6) | Sim | Limpa associados | OL para pagamento/encargos; OD pendente; `cm=22` cria FC | paralelo OD+OL | Semântica completa dos CM |
| PR | `PR` / `OL.prstamp = PR.prstamp` | Sim se `lol=1` | DELETE se deixa `lol=1`; INSERT se passa a `lol=1`; UPDATE se mantém `lol=1` | Limpa OL por `prstamp` | `PR.lol=1`; documento Cheque/Dinheiro conforme `contado` | origem directa condicional | Semântica funcional de `lol` e circuito PR |
| VY | — (OD) | Não em OL | Não em OL | — | `tr_vy_*` escreve OD quando `valornp`/`evalornp` ≠ 0 | só OD | Assimetría OR/AND insert vs update em OD |
| VZ | `VZ` / `OL.vzstamp` | Sim se `process=1` | Remove se `process=0`; actualiza/cria se processado | Limpa OL | Pagamento de comissões processado | origem directa condicional | Runtime |
| OX | `OX` / `OL.oxstamp`; 2.º lado `substring('C'+oxstamp,1,25)` | Até 2 OL (`contado` / `ocontado`) | Actualiza pelos stamps | Limpa por `oxstamp` | Transferência tesouraria; `transf=1` | origem directa condicional | Validar dois lados e mudanças de configuração |
| OLBB | `BB` / `OL.olbbstamp`; 2.º lado `substring('C'+olbbstamp,1,25)` | Até 2 OL (`contado1` / `contado2`) | Actualiza lados existentes | Limpa por `olbbstamp` | Transferência bancária; local `'B'`; `transf=1` | origem directa condicional | UPDATE não cria nem elimina em transição 0↔valor; semântica BB |
| OW | `OW` / `OL.owstamp` | Cabeçalho | Sincroniza conforme modo | Limpa | Sem ligação OZ/PO/RE; (`ollinhas=0`) ou (`ollinhas=1` e `owliolcod=0`) | origem directa condicional | Modos funcionais e ecrãs |
| OWLI | `OW` / `OL.owlistamp` (+ `owstamp`) | Por linha | Pode eliminar/recriar conforme modo | Limpa linha | OW em modo linhas: `ollinhas=1` e `owliolcod=1`; sem OZ/PO/RE | origem directa condicional | Não tratar como duplicado de OW |
| GPC | `GPC` / `OL.gpcstamp` | Sim se `olbancos=1` | Sincroniza activação/valores | Limpa OL; também limpa refs em PR | `olbancos=1` | origem directa condicional | Semântica GPC/bancos |
| FACA | `FACA` / `OL.facastamp` | Se `valor`/`evalor` ≠ 0 | UPDATE de OL existente (sem INSERT de reposição) | Limpa | JOIN OC por `olcodigo` | origem directa condicional | Transição zero → valor após criação |
| FACC | `FACC` / `OL.faccstamp` | Se comissão ≠ 0 | Elimina e recria | Limpa | `totalcom`/`etotalcom` ≠ 0 | origem directa condicional | Runtime |
| FACD | `FACD` / `OL.facdstamp` | Se custo ≠ 0 | Elimina e recria | Limpa | `totalcust`/`etotalcust` ≠ 0 | origem directa condicional | Runtime |
| CHL | conforme ramo | Em ramos específicos (`cm=3`, etc.) | — | — | Aceitação inicial CHL `cm=1` não cria segundo OL; alguns `cm=3` podem | origem directa condicional | Não generalizar `cm=3`; ver devolução de títulos |
| CHF | associado | — | — | Limpa OD/OL associados | `tr_chf_delete` limpa OD `origem='CHF'` e OL | só limpeza / efeito associado | Criação de OL por CHF não fechada nesta matriz |
| FO | `fostamp` | Não encontrado | Não encontrado | Limpa OL por `fostamp` | Compras a fornecedores criam FC | só limpeza | Origem do OL eventualmente limpo por localizar |

## 3. Detalhe dos gaps fechados nesta sessão (PR / OLBB)

### 3.1 PR — `tr_pr_insert` / `tr_pr_update` / `tr_pr_delete`

Evidência estática em `docs/sources/triggers phc.sql`:

- **INSERT:** cria OL com `olstamp=prstamp`, `origem='PR'`, valores `valorol`/`evalorol`/`mvalorol`, quando `inserted.lol=1`.
- **UPDATE:**  
  - elimina OL se o PR deixa de estar em `lol=1`;  
  - insere OL se passa a `lol=1` e ainda não existia no deleted com `lol=1`;  
  - actualiza OL se mantém `lol=1`.
- **DELETE:** `DELETE FROM OL WHERE ol.prstamp = deleted.prstamp`.
- Predicado observado: `OL.prstamp = PR.prstamp` (e `OL.olstamp = PR.prstamp` na criação).

Não inferir o significado de negócio de `lol` além da condição booleana observada no trigger.

### 3.2 OLBB — `tr_olbb_insert` / `tr_olbb_update` / `tr_olbb_delete`

- **INSERT:** até dois movimentos com `origem='BB'`, `transf=1`, `local='B'`:  
  - lado 1: `olstamp=olbbstamp`, saída (`said`), se `contado1>0`;  
  - lado 2: `olstamp=substring('C'+olbbstamp,1,25)`, entrada (`entr`), se `contado2>0`.
- **UPDATE:** actualiza cada lado pelos stamps acima quando `contado1`/`contado2>0`. Não contém INSERT de reposição nem DELETE por transição para zero.
- **DELETE:** limpa todos os OL com `ol.olbbstamp = deleted.olbbstamp`.
- Predicados: `OL.olbbstamp = OLBB.olbbstamp`; segundo lado por stamp derivado `C+olbbstamp`.

## 4. Distinções obrigatórias

1. **OD ≠ OL.** OD é previsão/pendente; OL é movimento efectivo.
2. **VY → OD**, não OL directa. VZ é a origem directa de OL no circuito de comissões processadas.
3. **FO** não é origem de criação com a evidência actual.
4. **OW e OWLI** são modos do mesmo circuito documental, não duas origens independentes genéricas.
5. **OX e OLBB** podem gerar dois movimentos de transferência; validar lados e contas antes de generalizar.
6. Efeitos derivados de OL (BA quando `contado>0`, FE quando `local='C'`) existem no código, mas **FE está fora do âmbito activo** desta continuidade.

## 5. Fontes

| Fonte | Uso |
|---|---|
| `docs/sources/triggers phc.sql` | Evidência estática dos triggers |
| [od-ol-tesouraria-ba-fe.md](../research/od-ol-tesouraria-ba-fe.md) | Detalhe FT/RE/LM/LO/RD/PD/PO/FO e secção 22 |
| [investigacao-ciclo-devolucao-titulos-2026-11-27.md](../audits/investigacao-ciclo-devolucao-titulos-2026-11-27.md) | CH/CHL/OY/OX empíricos |
| [handoff 10-12-2026](consolidacao-conhecimento-handoff-2026-12-10.md) | Decisões de âmbito e lacunas |

## 6. Próximos passos (apenas lacunas desta matriz)

Sem repetir a varredura já feita:

1. Validar funcionalmente FACA (zero → valor), OX/OLBB (dois lados) e OW/OWLI (modos).
2. Cruzar Enciclopédia para PR, GPC, FACA/FACC/FACD e OLBB antes de fechar a semântica.
3. Não reabrir FE/POS.
4. Para stock/CM2, usar o guião SQL de transferências quando houver acesso à base.
