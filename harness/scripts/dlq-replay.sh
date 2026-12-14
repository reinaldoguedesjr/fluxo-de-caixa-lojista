#!/usr/bin/env bash
# Reprocessamento da DLQ (proposta de mensageria §4.4). Move as mensagens de consolidation.entry-recorded.dlq de volta
# ao exchange cashflow.events com um shovel dinâmico do próprio broker (plugin rabbitmq_shovel, ligado sob demanda no
# container). O shovel lê o tamanho da fila ao começar, move exatamente essas mensagens com confirmação (ack-mode
# on-confirm) e se apaga ao terminar; nada fica configurado no broker depois. Uma mensagem ainda inválida volta à DLQ
# pelo mesmo caminho de sempre; uma já aplicada é reconhecida pela inbox do consumidor e não soma de novo.
#
#   ./dlq-replay.sh          move o que estiver na DLQ e mostra as contagens antes e depois
#   ./dlq-replay.sh --demo   antes, semeia a DLQ com um evento válido (como se tivesse morrido antes de uma correção
#                            do consumidor) e um inválido, e confere: o válido chega ao saldo, o inválido volta à DLQ;
#                            ao final, esvazia a DLQ para não contaminar o smoke e as demonstrações
#
# A senha do broker entra na URI do shovel; com uma senha fora de [A-Za-z0-9-_.~] no .env, codifique-a para URL antes.
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

EVENTS_EXCHANGE="cashflow.events"
DEAD_LETTER_EXCHANGE="cashflow.dlx"
ROUTING_KEY="entry.recorded.v1"
SHOVEL_NAME="dlq-replay"

broker() { compose exec -T rabbitmq "$@"; }

# UUID aleatório sem depender de uuidgen (ausente no Git Bash do Windows).
new_uuid() {
  if [[ -r /proc/sys/kernel/random/uuid ]]; then cat /proc/sys/kernel/random/uuid; return; fi
  od -An -tx1 -N16 /dev/urandom | tr -d ' \n' | sed 's/^\(.\{8\}\)\(.\{4\}\)\(.\{4\}\)\(.\{4\}\)\(.\{12\}\)$/\1-\2-\3-\4-\5/'
}

# Publica pela API de gerenciamento. Uso: publish <exchange> <routing-key> <propriedades JSON> <corpo JSON>
publish() {
  local payload body
  payload="$(printf '%s' "$4" | sed 's/"/\\"/g')"
  body="{\"properties\":$3,\"routing_key\":\"$2\",\"payload\":\"$payload\",\"payload_encoding\":\"string\"}"
  curl -s --max-time 10 -u "$RABBITMQ_USER:$RABBITMQ_PASSWORD" -H 'Content-Type: application/json' \
    -X POST "$RABBITMQ_URL/api/exchanges/%2F/$1/publish" -d "$body"
  echo
}

queue_unacked() { json_number "$(queue_json "$1")" messages_unacknowledged; }

purge_queue() { curl -s --max-time 10 -u "$RABBITMQ_USER:$RABBITMQ_PASSWORD" -X DELETE "$RABBITMQ_URL/api/queues/%2F/$1/contents" -o /dev/null -w '%{http_code}'; echo; }

work_queue_drained() { [[ "$(queue_ready "$WORK_QUEUE")" == "0" && "$(queue_unacked "$WORK_QUEUE")" == "0" ]]; }

shovel_gone() { ! broker rabbitmqctl -q list_parameters 2>/dev/null | grep -q "$SHOVEL_NAME"; }

shovel_definition() {
  local uri="amqp://$RABBITMQ_USER:$RABBITMQ_PASSWORD@localhost/%2F"
  printf '{"src-protocol":"amqp091","src-uri":"%s","src-queue":"%s","src-delete-after":"queue-length","ack-mode":"on-confirm",' "$uri" "$DEAD_LETTER_QUEUE"
  printf '"dest-protocol":"amqp091","dest-uri":"%s","dest-exchange":"%s","dest-exchange-key":"%s"}' "$uri" "$EVENTS_EXCHANGE" "$ROUTING_KEY"
}

replay() {
  local before
  before="$(queue_ready "$DEAD_LETTER_QUEUE")"
  echo "mensagens na DLQ antes: $before"
  if [[ "$before" == "0" ]]; then echo "DLQ vazia: nada a reprocessar"; return 0; fi

  broker rabbitmq-plugins enable --quiet rabbitmq_shovel >/dev/null || { echo "FALHA: não foi possível ligar o plugin rabbitmq_shovel"; return 1; }
  broker rabbitmqctl -q set_parameter shovel "$SHOVEL_NAME" "$(shovel_definition)" || { echo "FALHA: não foi possível criar o shovel"; return 1; }
  echo "shovel '$SHOVEL_NAME' criado: $DEAD_LETTER_QUEUE -> $EVENTS_EXCHANGE ($ROUTING_KEY), apaga-se após $before mensagens"
  wait_until 120 "shovel concluído e apagado pelo broker" shovel_gone || return 1
  wait_until 60 "fila de trabalho drenada pelo Worker" work_queue_drained || return 1
  # As estatísticas da API de gerenciamento atrasam alguns segundos em relação à fila.
  sleep 6
  echo "mensagens na DLQ depois (as que continuam inválidas voltaram): $(queue_ready "$DEAD_LETTER_QUEUE")"
}

dlq_replay() {
  local demo="${1:-}" date before_entries dlq_before valid_id entry_id poison_id now

  section "Prontidão dos três hosts"
  wait_environment_ready

  if [[ "$demo" == "--demo" ]]; then
    date="$(demo_date)"
    before_entries="$(entries_count "$date")"
    dlq_before="$(queue_ready "$DEAD_LETTER_QUEUE")"
    now="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

    section "Semeando a DLQ: um evento válido publicado direto no DLX (morreu antes de uma correção) e um inválido pelo caminho normal"
    valid_id="$(new_uuid)"; entry_id="$(new_uuid)"; poison_id="$(new_uuid)"
    publish "$DEAD_LETTER_EXCHANGE" "$DEAD_LETTER_QUEUE" \
      "{\"message_id\":\"$valid_id\",\"type\":\"$ROUTING_KEY\",\"content_type\":\"application/json\",\"delivery_mode\":2}" \
      "{\"eventId\":\"$valid_id\",\"entryId\":\"$entry_id\",\"type\":\"Credit\",\"amount\":1.00,\"entryDate\":\"$date\",\"occurredAt\":\"$now\"}"
    publish "$EVENTS_EXCHANGE" "$ROUTING_KEY" \
      "{\"message_id\":\"$poison_id\",\"type\":\"$ROUTING_KEY\",\"content_type\":\"application/json\",\"delivery_mode\":2}" \
      "{\"eventId\":\"$poison_id\",\"type\":\"Bonus\"}"
    wait_until 30 "DLQ com $((dlq_before + 2)) mensagens" queue_ready_is "$DEAD_LETTER_QUEUE" "$((dlq_before + 2))" || return 1
    echo "lançamentos consolidados em $date antes do replay: $before_entries"
  fi

  section "Replay da DLQ pelo shovel dinâmico"
  replay || return 1

  if [[ "$demo" == "--demo" ]]; then
    section "Conferência: o evento válido chegou ao saldo e só o inválido voltou à DLQ"
    wait_until 30 "um lançamento a mais no saldo de $date" entries_count_is "$date" "$((before_entries + 1))" || return 1
    wait_until 30 "DLQ com $((dlq_before + 1)) mensagem (o inválido voltou; o válido não)" queue_ready_is "$DEAD_LETTER_QUEUE" "$((dlq_before + 1))" || return 1
    echo "consumidor: $(consumer_summary)"

    section "Limpeza: a mensagem inválida da demonstração sai da DLQ, para o smoke e as outras demonstrações continuarem válidos"
    echo "purge da DLQ: HTTP $(purge_queue "$DEAD_LETTER_QUEUE")"
    wait_until 30 "DLQ vazia" queue_ready_is "$DEAD_LETTER_QUEUE" 0 || return 1
    echo
    echo "DLQ REPLAY OK"
  fi
}

run_logged dlq-replay dlq_replay "$@"
