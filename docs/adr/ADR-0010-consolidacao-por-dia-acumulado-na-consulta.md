# ADR-0010: Consolidação por dia; acumulado calculado na consulta

**Status:** Aceito. **Data:** 2026-12-12; implementado na etapa 4.

## Contexto

O enunciado pede o saldo diário consolidado. Há duas leituras possíveis: o resultado do dia (créditos menos débitos daquele dia) e o saldo acumulado até o dia (o "fechamento", que depende de todos os dias anteriores). A API devolve os dois (SDD §7.2). A pergunta é o que se guarda e o que se calcula.

Lançamentos chegam fora de ordem e podem ser retroativos (um lançamento de ontem registrado hoje). Se o acumulado fosse guardado por dia, um retroativo exigiria recalcular todos os dias seguintes, em cascata, dentro do consumidor, com concorrência entre réplicas.

## Decisão

A tabela `daily_balances` guarda **só os totais do próprio dia**: `total_credits`, `total_debits`, `entries_count`, `updated_at`. Cada evento soma a sua contribuição ao dia dele com um único UPSERT atômico; a operação é comutativa, então a ordem de chegada não importa e um retroativo toca uma linha só.

O **acumulado é calculado na leitura**: a consulta de um período traz os dias com lançamentos e o saldo anterior ao início (`SUM(total_credits - total_debits) WHERE entry_date < @from`), e a aplicação percorre os dias, preenchendo os vazios com zeros e somando o líquido de cada um ao acumulado corrente. Um dia sem lançamentos devolve zeros e `consolidatedAt` nulo; o período é limitado a 366 dias.

A idempotência mora ao lado: `processed_messages` com chave em `message_id` e índice único em `entry_id`, gravada na mesma transação do UPSERT, de modo que uma entrega repetida ou uma republicação da Outbox não soma duas vezes (proposta de mensageria, D7).

## Alternativas

- **Guardar o acumulado por dia:** leitura mais barata, escrita em cascata com retroativos e contenção entre Workers. O custo de uma soma sobre, no máximo, alguns milhares de linhas por consulta é desprezível perto disso.
- **Guardar lançamento a lançamento na consolidação e somar na leitura:** duplicaria a tabela de lançamentos da gestão em outro banco e faria a leitura crescer com o volume; a consolidação deixaria de ser uma projeção agregada.
- **Window function (`SUM() OVER (ORDER BY entry_date)`) direto no SQL:** equivalente; a soma ficou na aplicação porque é ela que precisa inserir os dias vazios, e assim a regra é testada sem banco.

## Consequências

- Escrita O(1) por evento, independente do histórico; leitura proporcional ao tamanho do período mais uma agregação sobre os dias anteriores.
- `closingBalance` de um dia muda sempre que qualquer dia anterior muda, por construção, sem cascata de escrita (CA-05).
- A tabela de saldos cresce um registro por dia com movimento; a inbox cresce um por evento, e a retenção dela fica para evolução (SDD §12).
