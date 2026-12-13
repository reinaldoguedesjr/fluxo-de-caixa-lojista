#!/usr/bin/env bash
# T7 em ambiente real: com o PostgreSQL da consolidação parado, o Worker pausa o consumo (ready 503, estado Paused),
# as mensagens ficam na fila, a DLQ continua vazia e a gestão segue aceitando lançamentos; ao religar o banco, o
# Worker retoma sozinho e consolida tudo. Exige o ambiente de pé (compose-up).
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

COUNT=20

demo() {
  local date before ready_before health
  date="$(demo_date)"
  wait_environment_ready
  before="$(entries_count "$date")"
  ready_before="$(queue_ready "$WORK_QUEUE")"
  echo "saldo do dia $date antes: $(daily_balance "$date")"

  section "Parando o PostgreSQL da consolidação"
  compose stop postgres-consolidation
  echo "API de consolidação /health/ready: $(http_status "$CONSOLIDATION_URL/health/ready") (sem banco não há saldo para ler)"

  section "Registrando $COUNT créditos de 3.00 com o banco da consolidação parado"
  post_entries "$COUNT" Credit 3.00 "$date"
  echo "gestão /health/ready: $(http_status "$MANAGEMENT_URL/health/ready")"
  wait_until 60 "Worker em pausa (Paused)" worker_state_is Paused
  health="$(curl -s "$WORKER_URL/health")"
  echo "Worker /health/ready: $(http_status "$WORKER_URL/health/ready"); estado=$(json_string "$health" state); motivo=$(json_string "$health" pauseReason)"
  wait_until 60 "$COUNT mensagens devolvidas à fila, prontas" queue_ready_is "$WORK_QUEUE" "$((ready_before + COUNT))"
  echo "DLQ: $(queue_ready "$DEAD_LETTER_QUEUE") (banco fora nunca gera DLQ)"
  [[ "$(queue_ready "$DEAD_LETTER_QUEUE")" == "0" ]] || { echo "FALHA: DLQ deveria estar vazia"; return 1; }

  section "Religando o PostgreSQL da consolidação"
  compose start postgres-consolidation
  wait_until 90 "Worker pronto de novo (retomada automática)" ready_is "$WORKER_URL" 200
  wait_until 60 "$COUNT lançamentos a mais no saldo" entries_count_is "$date" "$((before + COUNT))"
  echo "saldo do dia depois: $(daily_balance "$date")"
  consumer_summary
  wait_until 30 "fila de trabalho vazia" queue_ready_is "$WORK_QUEUE" 0
  echo "DLQ: $(queue_ready "$DEAD_LETTER_QUEUE")"

  echo
  echo "DEMO OK: Worker pausou com o banco fora, nada foi perdido nem foi à DLQ, e retomou sozinho"
}

run_logged demo-consolidation-db-down demo
