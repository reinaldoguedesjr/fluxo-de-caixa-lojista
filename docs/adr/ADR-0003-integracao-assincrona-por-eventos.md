# ADR-0003: Integração assíncrona por eventos via RabbitMQ

**Status:** Aceito. **Data:** 2026-12-12.

## Contexto

Com dois sistemas independentes (ADR-0002), a consolidação precisa saber de cada lançamento registrado sem que a gestão dependa da disponibilidade da consolidação. O enunciado lista mensageria como opcional e pede resiliência a 50 chamadas por segundo com perda máxima de 5%.

## Decisão

A gestão publica o evento `EntryRecorded` (routing key `entry.recorded.v1`) em um exchange `topic` do RabbitMQ. A consolidação consome de uma quorum queue durável, com entrega at-least-once, consumidor idempotente, retentativa e dead-letter queue. A publicação sai de uma Transactional Outbox (ADR-0004), nunca diretamente do caso de uso.

RabbitMQ foi escolhido em vez de Kafka ou de uma fila em banco porque: tem semântica de fila de trabalho com ack por mensagem, dead-lettering e limite de entregas nativos; a imagem com interface de administração facilita a demonstração; e o volume do desafio não justifica um log distribuído.

## Alternativas

- **Polling da consolidação sobre o banco da gestão:** acopla esquemas e viola ADR-0002.
- **Kafka:** excelente para reprocessamento e múltiplos consumidores; aqui há um consumidor e a necessidade central é fila de trabalho com DLQ. Infraestrutura desproporcional.
- **Fila em tabela do PostgreSQL com `SKIP LOCKED`:** viável e simples, mas a fila ficaria no banco de um dos dois sistemas, reintroduzindo acoplamento, e perderia a oportunidade de demonstrar mensageria, que é um opcional explicitamente valorizado.

## Consequências

- Perda de mensagens é zero por desenho: fila durável, confirms de publicação, ack manual. O requisito de 5% é superado e o relatório de carga demonstra.
- Ordem de processamento não é garantida com consumidores concorrentes. O domínio tolera: a consolidação diária é soma, comutativa e associativa.
- Duplicidade de entrega é possível e esperada; o consumidor é idempotente por `MessageId`.
- Escolha da biblioteca cliente e detalhes de confiabilidade: ADR-0005 e proposta técnica de mensageria.
