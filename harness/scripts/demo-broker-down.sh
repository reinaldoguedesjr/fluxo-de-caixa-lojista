#!/usr/bin/env bash
# CA-08: com o RabbitMQ parado, a gestão continua aceitando lançamentos, /health/ready dela segue 200 e /health
# reporta Degraded com os eventos pendentes na Outbox; ao religar, a Outbox zera e o saldo bate. Exige o ambiente de pé.
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

COUNT=20

demo() {
  local date before health
  date="$(demo_date)"
  wait_environment_ready
  before="$(entries_count "$date")"
  echo "saldo do dia $date antes: $(daily_balance "$date")"

  section "Parando o RabbitMQ"
  compose stop rabbitmq
  wait_until 30 "API de gerenciamento do broker fora" bash -c "[[ \$(curl -s -o /dev/null -w '%{http_code}' --max-time 3 '$RABBITMQ_URL/api/overview') == 000 ]]"

  section "Registrando $COUNT débitos de 1.25 com o broker parado"
  post_entries "$COUNT" Debit 1.25 "$date"
  echo "gestão /health/ready: $(http_status "$MANAGEMENT_URL/health/ready") (prontidão depende só do PostgreSQL da gestão)"
  wait_until 30 "gestão Degraded com eventos pendentes" management_health_is Degraded
  health="$(curl -s "$MANAGEMENT_URL/health")"
  echo "gestão /health: status=$(json_string "$health" status) pendingMessages=$(json_number "$health" pendingMessages)"
  echo "Worker /health/ready: $(http_status "$WORKER_URL/health/ready") (sem broker o Worker não consome, logo não está pronto)"

  section "Religando o RabbitMQ"
  compose start rabbitmq
  wait_until 90 "gestão saudável de novo" management_health_is Healthy
  echo "Outbox pendente: $(outbox_pending)"
  wait_until 60 "$COUNT lançamentos a mais no saldo" entries_count_is "$date" "$((before + COUNT))"
  wait_until 60 "Worker pronto" ready_is "$WORKER_URL" 200
  echo "saldo do dia depois: $(daily_balance "$date")"
  wait_until 30 "fila de trabalho vazia" queue_ready_is "$WORK_QUEUE" 0
  echo "DLQ: $(queue_ready "$DEAD_LETTER_QUEUE")"

  echo
  echo "DEMO OK: $COUNT lançamentos aceitos com o broker parado, publicados e consolidados ao religar"
}

run_logged demo-broker-down demo
