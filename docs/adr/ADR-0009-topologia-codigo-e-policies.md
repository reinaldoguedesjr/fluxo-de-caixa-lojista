# ADR-0009: Topologia do RabbitMQ dividida entre código e policies

**Status:** Aceito. **Data:** 2026-12-13 (decisão D5 da proposta de mensageria, de 2026-12-10).

## Contexto

A fila de trabalho `consolidation.entry-recorded` precisa de parâmetros operacionais: `delivery-limit` (D1 = 10), dead-letter exchange e routing key, `dead-letter-strategy = at-least-once`, `overflow = reject-publish` e `max-length = 1.000.000` (D3). Há dois lugares para declará-los: argumentos `x-*` na declaração da fila, feitos pelo código, ou uma policy do broker.

Argumentos de declaração são imutáveis: mudar qualquer um exige apagar a fila (com as mensagens) ou criar outra. Policies mudam em execução, sem perder mensagens. Por outro lado, o tipo da fila (`x-queue-type = quorum`) **só** pode ser fixado na declaração; nenhuma policy altera isso.

## Decisão

- **O código declara a estrutura**, em `CashFlowTopology.DeclareAsync`: exchange `cashflow.events` (topic), exchange `cashflow.dlx` (direct), filas `consolidation.entry-recorded` e `consolidation.entry-recorded.dlq` com o único argumento `x-queue-type = quorum`, e os dois bindings. A declaração é idempotente e é feita tanto pelo publisher da gestão quanto pelo consumidor do Worker, de modo que a ordem de subida dos processos não importa.
- **A policy declara os parâmetros operacionais**, em `deploy/rabbitmq/definitions.json`, carregado pelo broker na subida (`rabbitmq.conf` aponta `load_definitions`). Uma única policy, `consolidation-entry-recorded-work`, com padrão ancorado `^consolidation\.entry-recorded$` e `apply-to: quorum_queues`, contendo as seis chaves. O padrão ancorado impede que a DLQ case com a policy e herde um DLX apontando para ela mesma.
- O **mesmo arquivo** sobe o broker dos testes de integração (Testcontainers com `WithResourceMapping` arquivo a arquivo): os testes exercitam a policy real, e a fixture falha na subida se a policy não existir.

## Alternativas

- **Tudo por argumentos de fila no código.** Primeira proposta do agente. Rejeitada pela pessoa (D5): trocar o delivery-limit em produção exigiria recriar a fila.
- **Tudo por policy, inclusive o tipo.** Impossível: tipo de fila não é policy.
- **Argumentos de DLX também no código, como redundância à policy.** Argumento vence policy sem erro de precondição, então a redundância protegeria contra um broker que subisse sem o arquivo. Rejeitada por ora: duas fontes para a mesma verdade; a mitigação escolhida é o smoke da etapa 5 consultar `effective_policy_definition` e falhar sem `dead-letter-exchange`.

## Consequências

- Delivery limit, tamanho máximo e estratégia de dead-letter mudam por `rabbitmqctl set_policy` ou pela API de gerenciamento, sem deploy e sem perder mensagens.
- Um broker que subir **sem** `definitions.json` dá à fila o delivery-limit padrão (20) e nenhum DLX: mensagens que excederem o limite serão descartadas. Risco aceito e mitigado pelo Compose como única forma documentada de subir o ambiente e pelo smoke da etapa 5.
- O teste T21 (`RabbitMqTopologyTests`) verifica a policy efetiva com as seis chaves e que a DLQ não herda policy; o T6 (`DeliveryLimitTests`) prova o caminho `delivery_limit → DLQ` contra o broker real.
