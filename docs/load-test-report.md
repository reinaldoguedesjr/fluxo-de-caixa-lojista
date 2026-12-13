# Relatório de carga (CA-14 e matriz D4)

Execução de 2026-12-13, commit da etapa 7, sobre o ambiente do `docker-compose.yml` (dois PostgreSQL, RabbitMQ, três hosts em Release) com a sobreposição `docker-compose.load.yml`. Tudo o que está aqui saiu de `harness/scripts/load.sh`; os logs completos estão em `harness/evidence/load-*.log` e os resumos do k6 em `harness/evidence/load/`.

## Ambiente

| Item | Valor |
|---|---|
| Máquina | Intel Core i5-8500T (6 núcleos, 2,1 GHz), Windows 10, Docker Desktop com 6 CPUs e 11 GiB |
| Onde roda o quê | Bancos, broker, hosts **e o k6** na mesma máquina, em containers; os números incluem a concorrência do gerador de carga pelos mesmos núcleos |
| Gerador | `grafana/k6:2.4.0` dentro da rede do Compose, falando com os hosts por nome de serviço, sem passar pela porta publicada |
| Perfil | `constant-arrival-rate`: 50 iterações/s por 2 min, VUs alocadas conforme a latência exigir (50 pré-alocadas, até 200) |
| Dados | Volumes persistentes entre execuções: a data da carga já tinha milhares de lançamentos consolidados; o teste confere deltas, não totais |

Limitações: uma única máquina, sem rede real, sem réplica da API de gestão, uma execução por célula. Os valores servem para comparar configurações entre si e para mostrar ordem de grandeza, não como capacidade de produção.

## O que cada cenário mede

- **Leitura** (`read-balances.js`): 50 `GET /api/daily-balances/{data}`/s por 2 min. Critério CA-14: erro abaixo de 5%; p95 reportado.
- **Escrita** (`write-entries.js`): 50 `POST /api/entries`/s por 2 min, crédito ou débito com valor aleatório. Critério CA-14: 100% aceitos (201) e 100% consolidados, lag p95 reportado. Em paralelo, uma VU registra uma sonda por vez em uma data só dela e cronometra até o `entriesCount` daquele dia avançar na API de consolidação: é o lag lançamento → saldo naquele instante, incluindo relay, fila, Worker e a leitura. Ao fim, o harness espera o saldo bater com `já consolidados + aceitos` e mede quanto tempo isso levou depois do último POST (drenagem).
- **Worker parado no meio** (`write -o 60`): a mesma escrita, com o Worker parado aos 30 s e religado 60 s depois. Mede o acúmulo na fila e o tempo de drenagem após a volta.
- **Matriz D4** (`matrix`): a escrita para réplicas do Worker {1, 2} × dispatch {1, 4, 8}, uma célula por vez, ambiente recriado entre elas.

## Resultados

### Leitura: 50 consultas/s por 2 min (CA-14, parte a)

| Requisições | Falhas | p50 | p95 | p99 |
|---|---|---|---|---|
| 6001 | 0 (0.00%) | 2.5 ms | 3.7 ms | 7.4 ms |

Critério atendido com folga: erro 0% e p95 de poucos milissegundos. A consulta é um `SELECT` por chave primária mais a soma do acumulado; a API de consolidação não foi o gargalo em nenhum cenário. Evidência: `harness/evidence/load-read.log`.

### Escrita: 50 lançamentos/s por 2 min (CA-14, parte b), antes e depois do ADR-0014

A primeira execução, com o relay publicando uma mensagem por vez, aceitou tudo e não perdeu nada, mas não dava conta da vazão: a Outbox subiu até 519 pendentes em 70 s, só então começou a cair, e o lag lançamento → saldo passou de 10 s no p95. A causa e a decisão estão no [ADR-0014](adr/ADR-0014-pool-de-canais-no-relay.md). A segunda linha é a mesma célula (1 réplica, dispatch 4) depois da mudança, já como parte da matriz.

| Relay | Aceitos (201) | Recusados | POST p95 | Lag p50 | Lag p95 | Lag p99 | Outbox pendente (máx.) | Fila (máx.) | Drenagem após o k6 |
|---|---|---|---|---|---|---|---|---|---|
| Um confirm por vez (antes) | 6001 | 0 | 92.3 ms | 4.2 s | 10.0 s | 10.7 s | 519 | 0 | 1 s |
| Pool de 8 canais (depois) | 6001 | 0 | 80.2 ms | 116.0 ms | 617.0 ms | 1.4 s | 74 | 10 | 1 s |

Nos dois casos, 100% dos lançamentos aceitos chegaram ao saldo e a DLQ terminou vazia; a diferença é quanto tempo isso levou. A sonda de lag registrou apenas 21 medições antes (cada uma esperava segundos) e 102 depois. A latência do POST não mudou: a gestão grava e responde sem esperar o broker, por desenho (RNF-1). Evidências: `harness/evidence/load-write-r1-d4-antes-do-pool.log` e `harness/evidence/load-write-r1-d4.log`.

### Matriz D4: réplicas do Worker × dispatch, a 50 lançamentos/s

| Réplicas | Dispatch | Aceitos | POST p95 | Lag p50 | Lag p95 | Lag p99 | Fila (máx.) | Outbox (máx.) | Drenagem |
|---|---|---|---|---|---|---|---|---|---|
| 1 | 1 | 6001 | 70.9 ms | 117.0 ms | 500.1 ms | 1.4 s | 0 | 64 | 0 s |
| 1 | 4 | 6001 | 80.2 ms | 116.0 ms | 617.0 ms | 1.4 s | 10 | 74 | 1 s |
| 1 | 8 | 6001 | 92.9 ms | 117.0 ms | 668.0 ms | 1.1 s | 0 | 135 | 0 s |
| 2 | 1 | 6001 | 108.2 ms | 116.0 ms | 307.6 ms | 2.3 s | 0 | 36 | 0 s |
| 2 | 4 | 6001 | 110.8 ms | 118.0 ms | 806.5 ms | 1.6 s | 73 | 36 | 1 s |
| 2 | 8 | 6001 | 108.3 ms | 116.0 ms | 827.6 ms | 1.6 s | 25 | 77 | 1 s |

Leitura honesta: a 50/s **nenhuma célula se distingue das outras**. O lag p50 é o mesmo (cerca de 117 ms, que é o caminho relay → fila → Worker → leitura quando ninguém espera por ninguém) e as diferenças no p95 e no p99 (entre 300 ms e 830 ms, entre 1,1 s e 2,3 s) estão dentro do ruído de uma máquina que também roda o gerador de carga e os bancos; a fila de trabalho ficou perto de zero o tempo todo. Em outras palavras: o consumidor não é o gargalo nessa taxa, nem com uma réplica e um handler. Os parâmetros iniciais de D4 (prefetch 16, dispatch 4, duas réplicas) ficam como estão: a segunda réplica é para disponibilidade, não para vazão.

Para diferenciar as células é preciso saturar o consumidor, e o cenário de Worker parado faz isso de graça: ao religar, ele encontra milhares de mensagens na fila e drena no máximo que consegue.

### Worker parado 60 s no meio da carga: drenagem por célula

Mesma escrita de 2 min, com o Worker parado aos 30 s e religado aos 90 s (ele leva cerca de 10 s para voltar a consumir). Enquanto está parado, a gestão continua aceitando (100% de 201), o relay continua publicando e a fila de trabalho acumula cerca de 50 mensagens por segundo. A "taxa de consumo" é estimada pelas amostras da fila entre o pico e o fim do k6: queda da fila por segundo mais as 50/s que ainda chegavam.

| Worker | Aceitos | Fila no pico | Consumo durante a drenagem, com carga chegando | Drenagem após o k6 | Lag p99 (sondas presas na fila) |
|---|---|---|---|---|---|
| 1 réplica, dispatch 1 | 6000 | 3180 (t=+102 s) | 100 msg/s | 7 s | 52 s |
| 1 réplica, dispatch 4 | 6000 | 3060 (t=+102 s) | 141 msg/s | 1 s | 53 s |
| 2 réplicas, dispatch 8 | 6001 | 3127 (t=+105 s) | 98 msg/s | 5 s | 55 s |

Três leituras:

1. **Nada se perde e ninguém intervém.** Nas três execuções, 100% do que foi aceito chegou ao saldo poucos segundos depois do fim da carga, com a DLQ vazia. É o CA-07 sob carga.
2. **O consumo satura entre 100 e 160 mensagens por segundo nesta máquina, em qualquer célula.** Uma réplica com um handler drena na mesma faixa que duas réplicas com oito. A explicação está no dado, não no Worker: todos os lançamentos da carga são do mesmo dia, e cada mensagem faz `UPSERT` na mesma linha de `daily_balances`, dentro de uma transação que também grava a inbox. O lock dessa linha serializa os handlers, e mais paralelismo vira fila no banco. É o risco "contenção na linha do dia corrente" previsto no SDD (§12), agora medido; a evolução documentada (agregar em memória por lote antes do `UPSERT`) continua sendo o próximo passo se a vazão de um único dia precisar passar disso. Com lançamentos espalhados por vários dias, as linhas são diferentes e o paralelismo volta a valer.
3. **O lag p99 dessas execuções não é defeito.** As sondas que caíram na fila durante a parada esperaram até um minuto, como deveriam: a medida mostra que o sistema guarda e entrega, não que esconde.

## Conclusão

- CA-14 (a): 50 consultas/s por 2 min com 0% de erro e p95 de 3,7 ms.
- CA-14 (b): 50 lançamentos/s por 2 min, 100% aceitos e 100% consolidados, lag p95 de 0,3 a 0,8 s conforme a célula, depois do ADR-0014; antes dele, 10 s.
- Matriz D4: indistinguível a 50/s; os padrões (prefetch 16, dispatch 4, duas réplicas) ficam, com a segunda réplica justificada por disponibilidade, não por vazão.
- O teste de carga mudou o sistema uma vez (pool de canais no relay) e deixou medido o limite seguinte (linha única do dia no consumidor), com a solução já desenhada e fora do escopo desta entrega.


