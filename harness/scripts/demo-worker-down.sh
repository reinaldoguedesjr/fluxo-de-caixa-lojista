#!/usr/bin/env bash
# CA-07: com o Worker parado, a gestão continua aceitando lançamentos e os eventos acumulam na fila; ao religar,
# todos são consolidados exatamente uma vez. Exige o ambiente de pé (compose-up).
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

COUNT=20

demo() {
  local date before ready_before
  date="$(demo_date)"
  wait_environment_ready
  before="$(entries_count "$date")"
  ready_before="$(queue_ready "$WORK_QUEUE")"
  echo "saldo do dia $date antes: $(daily_balance "$date")"

  section "Parando o Worker"
  compose stop consolidation-worker
  wait_until 30 "sonda do Worker fora" ready_is "$WORKER_URL" 000

  section "Registrando $COUNT créditos de 2.50 com o Worker parado"
  post_entries "$COUNT" Credit 2.50 "$date"
  echo "gestão /health/ready: $(http_status "$MANAGEMENT_URL/health/ready") (RNF-1: a gestão não depende da consolidação)"
  wait_until 30 "$COUNT eventos aguardando na fila" queue_ready_is "$WORK_QUEUE" "$((ready_before + COUNT))"
  echo "saldo do dia ainda o anterior: entriesCount=$(entries_count "$date") (último saldo conhecido)"

  section "Religando o Worker"
  compose start consolidation-worker
  wait_until 60 "Worker pronto" ready_is "$WORKER_URL" 200
  wait_until 60 "$COUNT lançamentos a mais no saldo" entries_count_is "$date" "$((before + COUNT))"
  echo "saldo do dia depois: $(daily_balance "$date")"
  wait_until 30 "fila de trabalho vazia (as estatísticas do broker atualizam a cada 5 s)" queue_ready_is "$WORK_QUEUE" 0
  echo "DLQ: $(queue_ready "$DEAD_LETTER_QUEUE")"
  [[ "$(queue_ready "$DEAD_LETTER_QUEUE")" == "0" ]] || { echo "FALHA: DLQ deveria estar vazia"; return 1; }
  consumer_summary

  echo
  echo "DEMO OK: $COUNT lançamentos aceitos com o Worker parado e consolidados uma vez ao religar"
}

run_logged demo-worker-down demo
