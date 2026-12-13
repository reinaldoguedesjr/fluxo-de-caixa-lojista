# Guia de arquitetura e instruções de execução

Documento de direcionamento técnico, versão 1.0, escrito pelo autor antes do início da implementação para orientar o agente de IA. Convertido do original `.docx`; o conteúdo é o mesmo. Decisões posteriores que alteraram este guia estão registradas no [SDD](SDD.md) e nos [ADRs](adr/).

**Objetivo:** construir uma solução C#/.NET funcional, testável, resiliente e bem documentada para gestão de lançamentos financeiros e consolidação diária, demonstrando decisões de engenharia justificadas, sem complexidade gratuita.

## 1. Contexto e objetivo do desafio

O desafio solicita uma aplicação para que um lojista registre créditos e débitos e consulte um relatório com o saldo consolidado diariamente. O enunciado exige C#, testes automatizados, boas práticas de engenharia, separação de responsabilidades, README com instruções de execução e publicação do código em repositório público no GitHub.

Requisitos não funcionais que devem orientar a arquitetura:

- A aplicação de gestão de lançamentos deve continuar operante mesmo se o sistema de consolidação diária falhar.
- O sistema de consolidação deve suportar 50 chamadas por segundo, tolerando perda máxima de 5% dessas requisições.

O enunciado também cita como opcionais diagramas, processamento assíncrono/mensageria e containers. A proposta deste documento é utilizar mensageria e Docker Compose porque eles ajudam a demonstrar o desacoplamento e a execução reproduzível da solução. Essa escolha deve ser validada e justificada no SDD e em ADRs.

## 2. Diretriz arquitetural

Adotar Clean Architecture dentro de cada contexto e comunicação orientada a eventos entre gestão e consolidação. Os componentes de execução (API e Worker) são hosts independentes; não são camadas da Clean Architecture.

| Conceito | Aplicação no projeto | Motivo |
|---|---|---|
| Clean Architecture | Domain, Application, Infrastructure | Isolar regras de negócio e manter dependências apontando para dentro |
| Event-Driven Architecture | Eventos publicados via RabbitMQ | Desacoplar a confirmação de lançamentos do processamento da consolidação |
| Hosts independentes | Consolidation.Api e Consolidation.Worker | Permitir ciclo de vida, recursos e escala independentes |
| Transactional Outbox | Persistência do lançamento e evento na mesma transação | Evitar inconsistência entre gravar dados e publicar mensagem |
| Docker Compose | Subir APIs, Worker, bancos e RabbitMQ localmente | Facilitar execução e avaliação reproduzíveis |

## 3. Decisão importante: Worker como projeto independente

O Consolidation.Worker deve ser um projeto executável separado do Consolidation.Api. Ele é um host de processamento em background, não uma camada de domínio ou aplicação.

Responsabilidades:

- Consolidation.Api: expor endpoints HTTP para consulta de saldos e relatórios consolidados.
- Consolidation.Worker: consumir eventos do RabbitMQ, executar os casos de uso de consolidação e tratar falhas/reprocessamentos.
- Consolidation.Application: definir casos de uso e contratos necessários ao processamento e à consulta.
- Consolidation.Domain: conter entidades, objetos de valor e regras centrais de negócio.
- Consolidation.Infrastructure: implementar persistência, acesso a dados e integração com mensageria.

Justificativa operacional: separar os processos permite escalar ou reiniciar os consumidores sem escalar/reiniciar as instâncias HTTP na mesma proporção. Também evita que processamento intensivo em background concorra diretamente com o atendimento de consultas no mesmo processo. A separação deve ser mantida simples e proporcional ao escopo.

Experiência prática que motivou a decisão: em sistemas anteriores, hospedar Workers dentro da API pode criar acoplamento operacional. Ao escalar a API, escala-se também o processamento em background, mesmo quando a necessidade de capacidade é diferente. Esta solução evita repetir esse acoplamento.

## 4. Arquitetura proposta

```
Cliente
  |
  +--> Management.Api
         |
         +--> Management.Application
         +--> Management.Domain
         +--> Management.Infrastructure
                  |
                  +--> PostgreSQL Management
                  +--> Outbox (mesma transação do lançamento)
                            |
                            v
                       Outbox Publisher
                            |
                            v
                         RabbitMQ
                            |
                            v
                    Consolidation.Worker
                            |
                            +--> Consolidation.Application
                            +--> Consolidation.Domain
                            +--> Consolidation.Infrastructure
                                      |
                                      +--> PostgreSQL Consolidation

Cliente --> Consolidation.Api --> Consolidation.Application
                                  --> Consolidation.Domain
                                  --> Consolidation.Infrastructure
                                             |
                                             +--> PostgreSQL Consolidation
```

A API de gestão não deve chamar a API de consolidação de forma síncrona para concluir um lançamento. O lançamento é persistido e o evento correspondente é registrado na Outbox na mesma transação. A publicação e a consolidação acontecem de forma assíncrona.

## 5. Estrutura inicial sugerida do repositório

```
CashFlow/
├── src/
│   ├── Management/ (Api, Application, Domain, Infrastructure)
│   ├── Consolidation/ (Api, Worker, Application, Domain, Infrastructure)
│   └── BuildingBlocks/Contracts/
├── tests/ (UnitTests, IntegrationTests, ArchitectureTests)
├── docs/ (SDD.md, architecture.md, threat-model.md, ADRs/)
├── harness/scripts/
├── docker-compose.yml
├── AGENTS.md
└── README.md
```

A estrutura é uma referência inicial, não uma obrigação cega. O agente deve avaliar se BuildingBlocks/Contracts é realmente necessário e evitar criar projetos ou abstrações sem responsabilidade clara.

## 6. Stack tecnológica preferencial

| Área | Preferência |
|---|---|
| Linguagem / runtime | C# / .NET 10, se permitido e disponível; caso contrário, versão LTS aceita pelo ambiente |
| APIs | ASP.NET Core Web API |
| Persistência | PostgreSQL e Entity Framework Core |
| Mensageria | RabbitMQ e MassTransit |
| Testes | xUnit; FluentAssertions se compatível com a versão escolhida; NSubstitute |
| Containers | Docker e Docker Compose |
| Logs / telemetria | Serilog e OpenTelemetry, com escopo proporcional ao desafio |
| Teste de carga | k6 ou ferramenta equivalente |

## 7. Regras técnicas e riscos que precisam ser tratados

### 7.1 Integridade financeira

- Utilizar decimal para valores monetários; nunca float ou double.
- Definir regras de precisão, escala e arredondamento.
- Validar valor, tipo de lançamento, data e demais campos.
- Definir se lançamentos são imutáveis e como estornos/correções serão representados.
- Definir se o relatório mostra movimento líquido do dia ou saldo acumulado de fechamento.
- Definir fuso horário e regra de corte do dia financeiro.
- Não inventar regras ausentes: registrar dúvidas e premissas no SDD.

### 7.2 Outbox e entrega de eventos

- Salvar o lançamento e o registro Outbox na mesma transação de banco.
- Publicar eventos pendentes com um processo confiável e observável.
- Tratar falha entre publicação e marcação da Outbox; duplicidade de entrega é possível.
- Implementar consumidor idempotente com identificador único do evento.
- Definir política de retry, backoff e Dead Letter Queue.
- Documentar estratégia de reprocessamento e recuperação após indisponibilidade.

### 7.3 Concorrência e consolidação

- Garantir que eventos repetidos não dupliquem valores consolidados.
- Tratar eventos atrasados e lançamentos retroativos conforme regra definida.
- Considerar múltiplos Workers concorrentes.
- Proteger atualizações de saldo contra condições de corrida.
- Definir como reconstruir ou recalcular uma consolidação, se necessário.

### 7.4 Performance

- Criar teste de carga reproduzível para 50 requisições por segundo.
- Medir throughput, latências p50/p95/p99, erros e taxa de sucesso.
- Testar cenário normal e, se viável, indisponibilidade/recuperação do consumidor.
- Não afirmar capacidade ou resultados sem executar e registrar os testes.
- Distinguir requisição HTTP aceita de evento efetivamente processado; documentar consistência eventual.

### 7.5 Segurança e observabilidade

- Configuração por ambiente e segredos fora do repositório.
- Validação de entrada e tratamento centralizado de erros.
- Logs estruturados e correlation/trace identifiers.
- Health checks para dependências relevantes.
- Métricas de fila, idade da mensagem mais antiga, falhas, retries e processamento.
- Não incluir dados financeiros sensíveis desnecessários nos logs.

## 8. Docker Compose

O Docker Compose deve subir os componentes necessários para executar e demonstrar o sistema localmente: Management API, Consolidation API, Consolidation Worker como container independente, PostgreSQL da gestão, PostgreSQL da consolidação e RabbitMQ, preferencialmente com interface de administração.

Utilizar health checks, volumes persistentes quando apropriado, variáveis de ambiente e dependências de inicialização bem definidas. Não confundir `depends_on` com garantia de que uma dependência está pronta para receber conexões.

## 9. Testes e demonstrações obrigatórias

- Testes unitários das regras de crédito, débito e cálculo de saldo.
- Testes de validação de entradas e datas.
- Testes de integração de persistência e APIs.
- Teste de integração da publicação/consumo de eventos.
- Teste de idempotência: o mesmo evento entregue duas vezes não duplica a consolidação.
- Teste de falha: parar o Worker/consolidação, continuar registrando lançamentos e depois recuperar o processamento.
- Teste de concorrência com múltiplos consumidores, verificando ausência de duplicidade e inconsistência.
- Teste de carga de 50 chamadas por segundo, com relatório real dos resultados.

## 10. Documentação e entregáveis

- README.md completo: pré-requisitos, comandos, execução local, Docker Compose, endpoints, exemplos e testes.
- SDD.md com requisitos, premissas, casos de uso, regras e critérios de aceite.
- Diagrama de arquitetura e diagrama do fluxo de eventos.
- ADRs para decisões relevantes, incluindo Worker separado, mensageria, Outbox e persistência.
- Threat model enxuto, com riscos e mitigação.
- Relatório de teste de carga, com ambiente, comandos e resultados.
- Repositório GitHub público, após revisão de segredos, configurações e conteúdo.
- Lista honesta de limitações e melhorias futuras.

## 11. Instruções de trabalho para o agente

Atue como Staff Software Engineer e arquiteto responsável pela implementação deste desafio. Leia este documento e o enunciado original antes de alterar qualquer arquivo.

1. Não comece codificando. Primeiro inspecione o ambiente, versões instaladas e estrutura existente.
2. Produza a primeira versão do SDD, identificando ambiguidades, premissas, riscos e critérios de aceite.
3. Apresente alternativas arquiteturais e trade-offs. Não trate as escolhas deste guia como dogmas: sinalize qualquer incompatibilidade ou custo desproporcional.
4. Mantenha Consolidation.Api e Consolidation.Worker como hosts executáveis independentes, compartilhando as bibliotecas de Application, Domain e Infrastructure necessárias.
5. Implemente por etapas pequenas, compiláveis e testáveis. Não gere toda a solução de uma só vez.
6. Antes de cada etapa principal, apresente o plano e os arquivos que pretende criar/alterar; aguarde aprovação.
7. Após cada etapa, compile, execute os testes pertinentes e informe resultados reais. Nunca invente sucesso de build, testes ou benchmark.
8. Não adicione MCP, agentes, filas adicionais, padrões ou abstrações sem benefício concreto e justificável.
9. Mantenha instruções do agente em AGENTS.md e scripts repetíveis de validação em harness/scripts.
10. Faça revisão crítica de segurança, concorrência, idempotência, consistência e observabilidade.
11. Ao final, prepare uma demonstração reproduzível do cenário de indisponibilidade e recuperação do Worker.

## 12. Primeira resposta esperada do agente

Antes de implementar, responda com: resumo do problema e dos requisitos explícitos; lista de ambiguidades de negócio que precisam de decisão; arquitetura proposta e justificativa; responsabilidade de cada projeto, especialmente API versus Worker; fluxo de dados desde o lançamento até a consolidação; estratégia de Outbox, idempotência, retry e recuperação; plano de testes, incluindo carga e falha/recuperação; riscos, trade-offs e itens que ficarão fora do escopo; plano de execução dividido em etapas.

## 13. Critério final de qualidade

A melhor entrega não é a que utiliza mais tecnologias ou possui mais projetos. É a menor solução que atende aos requisitos com clareza, integridade financeira, isolamento de falhas, capacidade demonstrável, testes reproduzíveis e documentação suficiente para outro desenvolvedor executá-la e entender suas decisões.

Princípio de trabalho: questionar antes de abstrair, medir antes de afirmar e documentar antes de justificar.
