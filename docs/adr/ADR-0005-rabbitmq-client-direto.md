# ADR-0005: Integração com RabbitMQ via RabbitMQ.Client direto, sem framework de mensageria

**Status:** Aceito em 2026-12-10 (v1.0). Revisão v1.1 do mesmo dia em aprovação.
**Decisores:** autor do desafio, com análise assistida por IA.
**Numeração:** provisória. Conjunto previsto: 0001 Clean Architecture por contexto; 0002 Dois sistemas independentes (Management e Consolidation); 0003 Integração assíncrona por eventos; 0004 Transactional Outbox; 0005 este documento; 0006 Worker como host separado; 0007 PostgreSQL por contexto; 0008 Topologia RabbitMQ por código e policies.

## Histórico

| Versão | Data | Mudança |
|---|---|---|
| 1.0 | 2026-12-10 | Proposta inicial: RabbitMQ.Client direto em vez de MassTransit. Aprovada na mesma data, com sete decisões de parâmetros a confirmar. |
| 1.1 | 2026-12-10 | Decisões D1 a D7 incorporadas (ver proposta técnica §0). Acrescentados: separação de `Contracts` e `Messaging.RabbitMq`; topologia dividida entre código e `definitions.json`; trade-offs de concorrência de canal e de policies. |

## Contexto

O sistema precisa publicar eventos de lançamento financeiro da Management API e consumi-los no Consolidation Worker com entrega at-least-once, idempotência no consumidor, retry, dead-letter e recuperação de conexão. O guia inicial sugeria MassTransit sobre RabbitMQ.

Fatos verificados em 2026-12-10:

- **MassTransit v9** é comercial e exige licença; o NuGet descreve o produto como "commercial and must be licensed". Quem clonar o repositório precisaria de uma chave para rodar o Compose.
- **MassTransit v8** permanece Apache 2.0, mas a manutenção oficial encerra após 2026, no mês seguinte à entrega deste desafio. Existe um fork comunitário (OpenTransit) ainda sem versão de produção.
- **RabbitMQ.Client 7.3.0** (novembro de 2026) é o cliente oficial, Apache 2.0 / MPL 2.0, API assíncrona, com publisher confirms rastreados pela biblioteca, recuperação automática de conexão e topologia, e `ConsumerDispatchConcurrency`.
- **Rebus** (MIT) e **Wolverine** foram considerados.

A superfície de mensageria é pequena: um tipo de evento, dois exchanges, uma fila de trabalho, uma DLQ, um consumidor.

## Decisão

Usar **RabbitMQ.Client 7.x diretamente**, encapsulado em um projeto compartilhado de infraestrutura (`BuildingBlocks.Messaging.RabbitMq`) separado dos contratos de evento (`BuildingBlocks.Contracts`), e assumir a responsabilidade pelos mecanismos de confiabilidade especificados na [proposta técnica de mensageria v1.1](../proposals/01-mensageria-rabbitmq.md).

Parâmetros decididos (v1.1): delivery-limit 10; pausa do consumidor em indisponibilidade de infraestrutura; dead-lettering at-least-once com `reject-publish` e `max-length` 1.000.000; prefetch 16, dispatch 4, duas réplicas de Worker como ponto de partida; exchanges, bindings e `x-queue-type` declarados por código, demais parâmetros por policy em `definitions.json`; FluentAssertions 7.2.2; inbox sem limpeza automática no escopo do desafio.

## Alternativas consideradas

| Opção | Prós | Contras | Veredito |
|---|---|---|---|
| **MassTransit 8.x** | Maduro; retry, outbox EF, DLQ (`_error`), test harness in-memory; conhecido por avaliadores | Fim de manutenção após 2026; upgrade só para versão comercial; abstrai os mecanismos que o desafio quer ver demonstrados | Rejeitado |
| **MassTransit 9.x** | Suporte ativo | Exige chave de licença em runtime, inclusive para quem clona e roda localmente | Rejeitado |
| **Rebus** | MIT, leve, transporte RabbitMQ atual (10.x sobre RabbitMQ.Client 7), retries e error queue prontos | Esconde confirms, QoS e topologia; comunidade menor; não resolve a Outbox | Viável, não escolhido |
| **Wolverine** | Moderno, outbox integrado | Licenciamento por porte de empresa desde 2025; mais um conceito (mediator + bus) | Rejeitado |
| **RabbitMQ.Client direto** | Sem risco de licença ou fim de vida; controle explícito de confirms, ack/nack, prefetch, quorum, recuperação; o código demonstra o entendimento que o enunciado avalia | Toda a responsabilidade é nossa; mais código a testar; sem test harness pronto | **Escolhido** |

## Trade-offs assumidos

Ao não usar um framework, o projeto assume diretamente:

1. **Publisher confirms e `mandatory`:** configurar o canal, tratar `PublishException` (nack ou return) e decidir o destino da linha da Outbox em cada caso. Timeout por publicação para o caso de conexão bloqueada pelo broker, que não gera erro.
2. **Exclusão mútua no canal (v1.1):** o guia oficial do cliente exige exclusão mútua para publicação em canal compartilhado e para ack/nack com dispatch concorrente, e proíbe ack múltiplo nesse modo. Um framework faz isso internamente; aqui são `SemaphoreSlim` explícitos (`_gate` no publisher, `ChannelGate` no consumer) e `multiple: false` sempre. O erro, se cometido, aparece como exceção de conexão por interleaving de frames ou double-ack, difícil de diagnosticar. Mitigação: teste de soak T20 e teste unitário de reentrância do `ChannelGate`.
3. **Política de retry:** classificar falhas em poison, transitória, indisponibilidade de infra e commit ambíguo; implementar backoff em processo e pausa do consumidor com coordenação de handlers em andamento. Um framework daria retry declarativo em uma linha, mas não distinguiria commit ambíguo de poison.
4. **Dead-lettering e policies (v1.1):** declarar exchanges, bindings e `x-queue-type` no código e provisionar delivery-limit, DLX, dead-letter-strategy, overflow e max-length por policy em `definitions.json`. Riscos específicos: (a) importação em nó limpo não cria vhost nem usuário padrão, então o arquivo precisa trazê-los; (b) se o arquivo não for carregado, a fila nasce sem DLX e mensagens que excedam o limite são descartadas silenciosamente; (c) importação no boot não sobrescreve objetos existentes em volume persistido. Mitigações: smoke test e cenário T21 verificam a policy efetiva; health check opcional `topology`; script de reaplicação; Testcontainers monta as mesmas definições. Alternativa registrada e não adotada: manter `x-dead-letter-exchange` também como argumento de declaração, já que argumento vence policy sem erro de precondição.
5. **Recuperação:** cobrir o que a recuperação automática não cobre, conforme o guia oficial: conexão inicial, canais fechados por exceção de canal (não são recuperados nem após a conexão voltar), publicação durante recuperação (rejeitada, sem buffer), acks com delivery tag obsoleto, desligamento gracioso.
6. **Idempotência:** tabela de inbox na mesma transação do efeito. Nenhum framework resolve isso por completo.
7. **Serialização e envelope:** contrato, versionamento no routing key, propagação de `traceparent`.
8. **Testes:** sem harness in-memory, os testes de integração usam Testcontainers e o broker real, com as mesmas definições do Compose. Mais lentos, porém fiéis.
9. **Manutenção:** acompanhar mudanças de comportamento do broker. Exemplo concreto: a partir do RabbitMQ 4.3, `basic.nack` com requeue não incrementa `x-delivery-count`; o desenho de retry foi construído sobre esse fato.
10. **Um projeto a mais (v1.1):** `BuildingBlocks.Messaging.RabbitMq` existe para que `Contracts` fique livre de transporte e para que a topologia tenha um único dono. Alternativa de duplicar em cada `Infrastructure` foi rejeitada porque a topologia precisa ser idêntica nos dois lados.

Mitigação geral: todos os pontos estão especificados na proposta técnica com cenários de teste numerados (T1 a T21) e serão implementados em etapas pequenas, com build e testes reais a cada etapa.

## Consequências

**Positivas**

- Qualquer avaliador roda `docker compose up` sem licença, chave ou conta.
- O repositório mostra, em código legível, como confirms, ack/nack, prefetch, quorum queues, policies, DLQ e recuperação funcionam. Responde aos critérios de "qualidade do código" e "decisões técnicas transparentes" do enunciado.
- Nenhuma dependência do projeto está em fim de vida ou sob mudança de licença.
- A camada própria tem interface pequena (`IEventPublisher`, handler de caso de uso); trocar por um framework é mudança local.
- Policies em `definitions.json` separam parâmetros operacionais do código: ajustar delivery-limit ou max-length não exige recompilar.

**Negativas**

- Mais código de infraestrutura: estimativa revisada de 600 a 800 linhas de produção após a v1.1, e volume maior de testes.
- Dois lugares definem a fila (código e policy). O smoke test é o que mantém os dois coerentes.
- Recursos que um framework oferece de graça (sagas, request/response, scheduling) exigiriam implementação se um dia fossem necessários. Hoje não são.

## Critérios de revisão desta decisão

Reabrir se: surgir um segundo contexto consumidor com necessidades de orquestração (saga); o número de tipos de evento passar de cinco; ou um framework open source com manutenção ativa oferecer outbox e inbox integrados ao EF Core sem licença comercial.
