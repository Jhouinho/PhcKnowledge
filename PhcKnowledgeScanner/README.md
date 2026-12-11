# PhcKnowledgeScanner


> **Contrato actual com o PHC Knowledge — 21-11-2026:** o Scanner mantém autonomia e não consulta o histórico central. Produz capturas completas dentro do âmbito declarado, com cobertura explícita, identidade e proveniência. Mantém a recolha REL/DTL. O ZIP é apenas transporte temporário; após materialização verificada, os dados e artefactos originais ficam no SQL Server central e o ZIP é eliminado. Ver [decisões aprovadas](../docs/architecture/decisoes-aprovadas-2026-11-21.md).

Componente autónomo de recolha técnica de instalações PHC, incluído no monorepo **PHC Knowledge**.

O Scanner continua a ser uma aplicação independente do ponto de vista funcional e de execução: pode ser instalado e executado sem iniciar a plataforma PHC Knowledge. A sua localização e versionamento, contudo, são neste repositório, em `PhcKnowledgeScanner/`.

> **Estado atual:** Desktop WPF + CLI, collector estrutural SQL, personalizações PHC, relações declaradas (`dbo.rel` / `dbo.dtl`), Database Schema Snapshot (metadados estruturais versionáveis, com proteção de privacidade) e Dashboard com perfil de utilização / dimensões de stock (cores, tamanhos, lotes).

## Responsabilidades

- Ligar a uma base de dados PHC em modo read-only.
- Recolher inventário técnico, definições de personalizações e relações.
- Preservar conteúdos originais, metadados, proveniência e limitações da recolha.
- Manter workspace local SQLite e artefactos locais.
- Produzir exportações que evoluirão para o contrato IKP.
- No Desktop, resumir a captura no **Dashboard** (não existe página «Monitor»): KPIs, saúde, perfil de utilização e aviso textual de dimensões de stock quando detectadas.

## Desktop — Dashboard e dimensões de stock

Durante o inventário SQL, a recolha faz um probe read-only com `EXISTS` (sem contagens totais) sobre `SX` / `SGC` / `SGT` / `SL` / `ST` e grava `phc.stock_dimensions`. O Dashboard mostra uma única frase por instalação, por exemplo `Esta instalação usa cores, tamanhos e lotes.`, só com os sinais detectados; se nenhum estiver activo, o aviso não aparece. Lotes seguem a mesma regra que cores e tamanhos.

Detalhe: [Dashboard, dimensões de stock e monitorização](docs/desktop-dashboard-stock-dimensions-2026-12-11.md).

O Scanner **não** mantém o conhecimento central nem executa a importação na plataforma. O PHC Knowledge recebe e valida os pacotes produzidos pelo Scanner. O Scanner não depende do backend, da base de dados central SQL Server nem do runtime da plataforma.

## Stack

| Item | Escolha |
| --- | --- |
| Runtime | .NET 10 |
| UI desktop | WPF nativa Windows |
| Host headless | CLI |
| Workspace | SQLite + ficheiros de artefactos |
| SQL | Microsoft.Data.SqlClient, apenas leitura |

## Projetos

```text
src/
  PhcKnowledgeScanner.Abstractions/
  PhcKnowledgeScanner.Application/
  PhcKnowledgeScanner.Engine/
  PhcKnowledgeScanner.Collectors/
  PhcKnowledgeScanner.Workspace/
  PhcKnowledgeScanner.Analysis/
  PhcKnowledgeScanner.Export/
  PhcKnowledgeScanner.Desktop/
  PhcKnowledgeScanner.Cli/
tests/
  PhcKnowledgeScanner.Engine.Tests/
  PhcKnowledgeScanner.Tests/
tools/
  ValidateRelationalKnowledge/
```

## Comandos

A partir da raiz do monorepo, consultar o [README principal](../README.md). Para trabalhar isoladamente a partir desta pasta:

```bash
dotnet build PhcKnowledgeScanner.sln
dotnet test PhcKnowledgeScanner.sln
dotnet run --project src/PhcKnowledgeScanner.Desktop
```

## Princípios

- SQL apenas leitura.
- Factos originais, relações derivadas e inferências mantêm-se separados.
- Sem truncagem silenciosa; limitações e issues devem ser registadas.
- Passwords não são guardadas em ficheiros, logs, manifestos ou ZIPs.
- Schema Snapshot partilhável contém metadados; definições SQL completas são opcionais e sujeitas a validação de privacidade.

## Documentação

- [Arquitetura](docs/architecture.md)
- [Schema Snapshot](docs/database-schema-snapshot.md)
- [Dashboard Desktop — dimensões de stock](docs/desktop-dashboard-stock-dimensions-2026-12-11.md)
- [Estado do projecto](docs/PROJECT-STATUS.md)
- [Decisões](docs/decisions/)
- [Protocolo de validação funcional](../docs/architecture/scanner-functional-validation-protocol-2026-11-24.md) — duas recolhas reais, CS default e base PHC com desenvolvimento, pela CLI `scan-ikp`. O Desktop e o comando `scan` não produzem o ZIP IKP.
