# ADR-0004: Transactional Outbox com relay em processo

**Status:** Aceito. **Data:** 2026-12-12.

## Contexto

Gravar o lançamento no banco e publicar o evento no broker são duas operações em dois sistemas. Sem coordenação, há uma janela em que o lançamento existe e o evento nunca sai (publicação falhou após o commit) ou o evento sai e o lançamento não existe (publicação antes do commit, que depois falha). Para dados financeiros, nenhuma das duas é aceitável.

## Decisão

O caso de uso grava o lançamento e uma linha em `outbox_messages` **na mesma transação do banco de gestão**. Um `BackgroundService` dentro da `Management.Api`, o relay, lê as linhas pendentes, publica com confirms e marca `published_at` depois do ack do broker. Se o relay cair entre publicar e marcar, a mensagem é republicada e o consumidor idempotente descarta a duplicata.

Detalhes do relay: claim por `UPDATE ... FROM (SELECT ... FOR UPDATE SKIP LOCKED) RETURNING`, com lease (`locked_until`) para que N réplicas da API dividam o trabalho e para que uma linha presa por um relay morto volte a ser elegível; modo drenagem quando o lote vem cheio; sinal em processo após o commit para latência baixa, com polling de 500 ms como fallback; pausa adaptativa quando o broker recusa ou está indisponível. Não há limite de tentativas para falha de infraestrutura: o evento tem que sair; a métrica de idade da mensagem pendente mais antiga é o alarme.

## Alternativas

- **Publicar depois do commit, sem Outbox:** janela de perda. É o problema que a Outbox resolve.
- **Change Data Capture (Debezium) lendo o WAL do PostgreSQL:** robusto e sem polling, mas adiciona Kafka Connect ou equivalente ao ambiente. Desproporcional ao desafio.
- **Relay como processo separado:** escala independente da API, mas um quarto executável para um loop de poucas linhas não se justifica. Se a publicação virar gargalo, a extração é local.
- **Outbox de um framework (MassTransit):** descartado com o framework (ADR-0005).

## Consequências

- Garantia: todo lançamento commitado gera exatamente um evento publicado **pelo menos uma vez**.
- A API de gestão nunca espera o broker. Com RabbitMQ fora, responde 201 normalmente e `/health` reporta Degraded com a contagem de pendentes.
- Tabela `outbox_messages` cresce; limpeza de publicadas com mais de 7 dias é um job fora do caminho crítico.
- Testes cobrem: mensagem confirmada é marcada; não roteável fica pendente com erro; broker fora mantém a API pronta; queda entre publicar e marcar republica e o consumidor conta uma vez.
