# PHC Knowledge

Plataforma para transformar conhecimento técnico PHC disperso em conhecimento reutilizável, relacionado, pesquisável e sustentado por evidências e proveniência.

O repositório é o monorepo canónico da plataforma e do **PhcKnowledgeScanner**. O Scanner é uma aplicação autónoma de recolha read-only; não é executado pelo Knowledge em runtime.

## Estado do repositório — 10-12-2026

- **Branch de referência:** `main`
- **Último commit verificado:** `80ee06341200b68b512ec45b54ab794fcbe60312`
- **Últimas integrações:** [PR #44 — consolidação e handoff](https://github.com/Jhouinho/PhcKnowledge/pull/44) e [PR #45 — classificação SX.stock](https://github.com/Jhouinho/PhcKnowledge/pull/45), ambas integradas em 10-12-2026.
- **Natureza do trabalho de 10-12:** consolidação documental e investigação PHC; não corresponde a uma nova entrega de código da plataforma.
- **Ponto único de retoma:** [Consolidação e ponto de retoma — 10-12-2026](docs/knowledge/consolidacao-conhecimento-handoff-2026-12-10.md).

O estado acima é uma referência documental consultada em 10-12-2026; não implica que todos os circuitos PHC estejam validados em runtime nem que exista deployment.

## Direcção e fronteiras

O objectivo é **transformar experiência técnica e conhecimento PHC em património reutilizável**. O valor central está na reutilização de conhecimento, não em produzir apenas documentação de instalações.

- Plataforma central: .NET / ASP.NET Core, React + TypeScript e Microsoft SQL Server.
- Scanner: aplicação autónoma, recolha PHC read-only, workspace SQLite local e exportação IKP.
- O Knowledge não depende do workspace SQLite do Scanner em runtime.
- SQLite é local ao Scanner; SQL Server é a base central. PostgreSQL está excluído. A edição/versão concreta de SQL Server permanece por decidir.
- O pacote IKP é transportado manualmente e tratado segundo o contrato de importação; não versionar capturas, ZIPs nem dados proprietários de clientes.

## Estrutura

- `PhcKnowledgeScanner/` — Scanner Desktop, recolha e exportação.
- `src/` — plataforma central, importação, Host HTTP e Portal.
- `tests/` — testes da plataforma.
- `docs/architecture/` — decisões, contratos e direcção do produto.
- `docs/knowledge/` — índices, matrizes e continuidade do conhecimento.
- `docs/audits/` — investigações técnicas e funcionais.
- `docs/research/` — relatórios de investigação e fontes de trabalho.
- `docs/sql/` — guiões SQL, exclusivamente read-only quando assim identificado.

## Navegação prioritária

1. **[Handoff e ponto de retoma 10-12-2026](docs/knowledge/consolidacao-conhecimento-handoff-2026-12-10.md)** — decisões de âmbito, evidências consolidadas, lacunas e próximos passos. Começar aqui ao retomar o trabalho.
2. [Matriz de origens OL — PHC Gestão](docs/knowledge/matriz-origens-ol-phc-gestao-2026-12-10.md) — classificação das origens de movimentos efectivos OL e respectivas condições.
3. [Índice de investigação funcional PHC](docs/knowledge/indice-investigacao-funcional-phc-continuidade-2026-11-27.md) — mapa dos relatórios, evidências e estado por domínio.
4. [Classificação SX.stock nas instalações analisadas](docs/audits/classificacao-instalacoes-sx-stock-familia-2026-12-10.md) — resultados comportamentais, limites e hipóteses ainda não demonstradas.
5. [Grafo funcional e estrutural PHC](docs/audits/grafos-phc-funcional-e-estrutural-2026-11-25.md) — relações funcionais e predicados observados; não é um ERD físico nem afirma FKs inexistentes.

## Âmbito activo e exclusões

- **FE e POS estão excluídos** da investigação activa. Documentos antigos que os mencionem são histórico, não reabertura de âmbito.
- **PHC Manufactor não é prioridade nem dependência.** A investigação de produção incide exclusivamente no PHC Gestão.
- Dossiers internos: usar **BO / BO2 / BI**; não manter VO como prioridade autónoma sem evidência independente.
- Não repetir consultas SQL já respondidas. Pedir/realizar consultas apenas para dúvidas concretas dependentes de configuração, dados ou comportamento de uma instalação.
- Distinguir sempre documentação PHC, código standard, configuração instalada, observação empírica e interpretação funcional.
- Não converter ausência de evidência em prova de ausência; não generalizar resultados de uma instalação para todas.

## Principais áreas de conhecimento

- FT / FI / TD e movimentos de tesouraria.
- BO / BO2 / BI, dossiers, reservas e movimentos de stock.
- SL / ST / SA, transferências, grelhas SX/SXX e inventários.
- OD / OL e reconciliação bancária BA / BL / BR / BX / BABR.
- Ciclo de devolução de títulos CH / CHL / OY / OX / OL / CC.
- Pré-cativação BIPRECAT e mecanismo de criação/conversão ainda por localizar.

O estado e as lacunas de cada área estão descritos nos documentos de navegação acima. Documentação consolidada não significa validação funcional integral.

## Desenvolvimento

Requisito: .NET SDK 10.0.403 ou posterior compatível com `global.json`.

A partir da raiz:

```bash
dotnet restore PhcKnowledge.sln
dotnet build PhcKnowledge.sln --no-restore
dotnet test PhcKnowledge.sln --no-build
```

O Scanner mantém também a sua solução em `PhcKnowledgeScanner/PhcKnowledgeScanner.sln`.

Para o Portal React, consultar o `package.json` e as instruções em `src/PhcKnowledge.Portal/` antes de executar os scripts locais.

## Pull requests e histórico

As PRs integradas são a fonte de alterações incorporadas em `main`. PRs antigas ainda abertas não devem ser integradas ou fechadas em lote: algumas contêm trabalho substituído, outras podem preservar alterações úteis ou decisões que precisam de recuperação isolada.

A PR #20 do Incremento C é histórica e foi substituída pela reconciliação integrada na [PR #28](https://github.com/Jhouinho/PhcKnowledge/pull/28). A PR #30 contém decisões/documentação divergentes que o handoff manda recuperar isoladamente; não integrar a PR inteira sem revisão. Consultar o estado actual das [pull requests abertas](https://github.com/Jhouinho/PhcKnowledge/pulls) antes de qualquer acção.

## Método de investigação

Cada investigação deve identificar a pergunta, base/versão, âmbito, fontes, factos observados, condições de código, dados da instalação, interpretação, incertezas e próximos passos. O trabalho sobre bases PHC é read-only; não executar testes destrutivos nem versionar dados ou artefactos proprietários.

As orientações transversais permanecem em [PROJECT_GUIDELINES.md](PROJECT_GUIDELINES.md) e as decisões normativas em [Decisões arquitecturais aprovadas](docs/architecture/decisoes-aprovadas-2026-11-21.md).
