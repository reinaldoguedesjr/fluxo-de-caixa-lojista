# Fluxo de Caixa do Lojista

Solução em C# / .NET 10 para o desafio técnico de Desenvolvedor de Software: um lojista registra créditos e débitos e consulta o saldo consolidado por dia. Dois sistemas independentes, integrados por eventos, de modo que o registro de lançamentos continua funcionando mesmo com a consolidação, o banco dela ou o próprio broker fora do ar.

> **Estado atual: etapas 0 e 1 de 8 concluídas.** Existem a fundação da solução (projetos, convenções, testes de arquitetura, scripts de verificação, CI), a documentação de desenho e o núcleo da gestão de lançamentos: entidade `Entry` com suas invariantes, casos de uso de registro e consulta, validadores e o contrato do evento `entry.recorded.v1`, tudo coberto por testes unitários. **Ainda não há persistência, API funcional, mensageria nem Docker Compose.** Este README é atualizado a cada etapa e só descreve o que já existe e foi verificado. O plano completo está em [docs/SDD.md](docs/SDD.md), seção 13.

## Visão em um minuto

- **Management** registra lançamentos imutáveis e grava, na mesma transação, um evento em uma Transactional Outbox.
- Um relay publica o evento no **RabbitMQ** com confirmação do broker.
- **Consolidation.Worker** consome o evento de forma idempotente e atualiza o saldo do dia com um UPSERT atômico.
- **Consolidation.Api** responde o saldo consolidado por dia e por período.

Decisões e justificativas: [docs/architecture.md](docs/architecture.md), [docs/adr/](docs/adr/) e [docs/SDD.md](docs/SDD.md).

## Pré-requisitos

| Ferramenta | Versão | Para quê |
|---|---|---|
| .NET SDK | 10.0.404 ou superior na linha 10.0 (ver `global.json`) | Compilar e testar |
| Docker e Docker Compose | Docker 24+ | Testes de integração e ambiente local (a partir da etapa 2) |
| Bash ou PowerShell | | Scripts em `harness/scripts` |

## Como executar

### Compilar e rodar os testes que não dependem de Docker

```bash
./harness/scripts/build.sh
./harness/scripts/test-unit.sh
```

Em PowerShell: `.\harness\scripts\build.ps1` e `.\harness\scripts\test-unit.ps1`.

Ou diretamente:

```bash
dotnet build CashFlow.slnx -c Release
dotnet test tests/CashFlow.UnitTests -c Release
```

Cada script grava a saída em `harness/evidence/` com data e commit, e é o mesmo comando que o CI executa.

### Subir o ambiente completo

Entra na etapa 5 com `docker compose up --build --wait`. Ainda não disponível.

## Estrutura do repositório

```
src/
  BuildingBlocks/CashFlow.BuildingBlocks.Messaging.RabbitMq   infraestrutura de mensageria compartilhada
  Management/     Domain, Application, Infrastructure, Api    gestão de lançamentos
  Consolidation/  Domain, Application, Infrastructure, Api, Worker   consolidação diária
tests/
  CashFlow.UnitTests          unitários, arquitetura, contrato
  CashFlow.IntegrationTests   Testcontainers: PostgreSQL e RabbitMQ reais
  CashFlow.EndToEndTests      os dois sistemas juntos, cenários de falha
  CashFlow.TestSupport        ambiente comum das suítes com containers
docs/                         SDD, arquitetura, ADRs, propostas técnicas, fluxo de trabalho com IA
harness/                      scripts de verificação e evidências das execuções
.github/workflows/ci.yml      build com avisos como erro e testes unitários
```

## Regras de negócio já implementadas

Decididas no SDD (§2) porque o enunciado não as fixa, e verificadas por testes em `tests/CashFlow.UnitTests/Management`:

- Lançamento tem tipo `Credit` ou `Debit` e valor sempre positivo; o sinal nunca vai no valor.
- Valor com no máximo duas casas decimais e teto de `numeric(18,2)`; `10.000` é aceito e normalizado para `10.00`, `10.001` é rejeitado.
- Data contábil informada pelo cliente sem hora; data futura é rejeitada, e "hoje" é calculado no fuso `America/Sao_Paulo`, configurável.
- Descrição opcional, até 200 caracteres, aparada nas pontas.
- Lançamentos são imutáveis: não há alteração nem exclusão; correção é um novo lançamento do tipo oposto.
- Erros de validação apontam o campo em camelCase, com mensagem em português, e todos são devolvidos de uma vez.

## Convenções

- Identificadores de código em inglês; comentários, commits, logs, mensagens de erro e documentação em português.
- Avisos de compilador, analisadores e estilo são erros de build.
- Um tipo por arquivo, arquivo com o nome do tipo, namespace espelhando a pasta. Verificado por teste.
- Dependências apontam para dentro: hosts → Infrastructure → Application → Domain. Verificado por teste.

## Como este projeto foi construído

Com direcionamento humano e implementação assistida por IA, em etapas pequenas, cada uma com plano aprovado antes do código e build e testes reais depois. O processo, o que foi decidido por pessoa e o que foi delegado estão em [docs/ai-workflow.md](docs/ai-workflow.md). As instruções que o agente segue estão em [AGENTS.md](AGENTS.md).

## Limitações e melhorias futuras

Lista mantida na seção 12 do [SDD](docs/SDD.md) e consolidada aqui na etapa final.
