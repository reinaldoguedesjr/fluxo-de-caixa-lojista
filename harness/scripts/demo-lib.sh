#!/usr/bin/env bash
# Funções comuns ao smoke e às demonstrações de falha sobre o ambiente do Compose. Dependem só de docker, curl,
# grep e sed. Os endereços são os publicados pelo docker-compose.yml.

source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

MANAGEMENT_URL="${MANAGEMENT_URL:-http://localhost:5100}"
CONSOLIDATION_URL="${CONSOLIDATION_URL:-http://localhost:5200}"
WORKER_URL="${WORKER_URL:-http://localhost:5300}"
RABBITMQ_URL="${RABBITMQ_URL:-http://localhost:15672}"
WORK_QUEUE="consolidation.entry-recorded"
DEAD_LETTER_QUEUE="consolidation.entry-recorded.dlq"
# Prazo das leituras de /health: com um banco parado, o check do PostgreSQL só desiste depois que a resolução de
# nome do container falha (cerca de 5 s no Docker em Linux), e a resposta demora mais que isso.
HEALTH_TIMEOUT=20

# Credenciais do broker: .env se existir, senão os padrões do docker-compose.yml.
if [[ -f "$HARNESS_ROOT/.env" ]]; then
  # shellcheck disable=SC1091
  set -a; source "$HARNESS_ROOT/.env"; set +a
fi
RABBITMQ_USER="${RABBITMQ_USER:-cashflow}"
RABBITMQ_PASSWORD="${RABBITMQ_PASSWORD:-cashflow-dev}"

# Data contábil das demonstrações: ontem em UTC, porque a gestão recusa datas futuras no fuso de São Paulo.
demo_date() {
  date -u -d yesterday +%F 2>/dev/null || date -u -v-1d +%F
}

# Normaliza a saída do curl: quando a conexão falha ele imprime 000 e sai com erro; aqui sempre saem três dígitos.
three_digits() {
  [[ "$1" =~ ^[0-9]{3}$ ]] && echo "$1" || echo 000
}

# Código HTTP de um GET; 000 quando o serviço não responde.
http_status() {
  local code
  code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 5 "$1" 2>/dev/null)" || true
  three_digits "$code"
}

# Primeiro valor numérico de uma chave em um JSON, compacto (APIs) ou indentado (/health). Ex.: json_number "$body" entriesCount
json_number() {
  local value
  value="$(printf '%s' "$1" | grep -o "\"$2\": *[0-9]*" | head -1 | sed 's/.*: *//')"
  echo "${value:-0}"
}

# Primeiro valor textual de uma chave em um JSON, compacto ou indentado. Ex.: json_string "$body" state
json_string() {
  printf '%s' "$1" | grep -o "\"$2\": *\"[^\"]*\"" | head -1 | sed 's/^[^:]*: *"\(.*\)"$/\1/'
}

# Espera uma condição (comando) passar dentro do prazo em segundos. Imprime o tempo gasto.
wait_until() {
  local timeout="$1" description="$2"
  shift 2
  local started elapsed
  started="$(date +%s)"
  until "$@"; do
    elapsed=$(( $(date +%s) - started ))
    if (( elapsed >= timeout )); then
      echo "FALHA: '$description' não aconteceu em ${timeout}s"
      return 1
    fi
    sleep 1
  done
  echo "ok: $description em $(( $(date +%s) - started ))s"
}

ready_is() { [[ "$(http_status "$1/health/ready")" == "$2" ]]; }

# Uso: post_entry Credit 100.00 2026-12-12  -> imprime o código HTTP
post_entry() {
  local body code
  body="{\"type\":\"$1\",\"amount\":$2,\"date\":\"$3\"}"
  code="$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 -X POST "$MANAGEMENT_URL/api/entries" -H 'Content-Type: application/json' -d "$body" 2>/dev/null)" || true
  three_digits "$code"
}

# Registra N lançamentos e exige 201 em todos. Uso: post_entries 20 Credit 1.00 <data>
post_entries() {
  local count="$1" type="$2" amount="$3" date="$4" i status failures=0
  for ((i = 1; i <= count; i++)); do
    status="$(post_entry "$type" "$amount" "$date")"
    [[ "$status" == "201" ]] || { failures=$((failures + 1)); echo "lançamento $i: HTTP $status"; }
  done
  echo "lançamentos aceitos: $((count - failures)) de $count"
  (( failures == 0 ))
}

daily_balance() { curl -s --max-time 5 "$CONSOLIDATION_URL/api/daily-balances/$1"; }

entries_count() { json_number "$(daily_balance "$1")" entriesCount; }

entries_count_is() { [[ "$(entries_count "$1")" == "$2" ]]; }

queue_json() { curl -s --max-time 5 -u "$RABBITMQ_USER:$RABBITMQ_PASSWORD" "$RABBITMQ_URL/api/queues/%2F/$1"; }

queue_ready() { json_number "$(queue_json "$1")" messages_ready; }

broker_api_is() { [[ "$(http_status "$RABBITMQ_URL/api/overview")" == "$1" ]]; }

queue_ready_is() { [[ "$(queue_ready "$1")" == "$2" ]]; }

health_json() { curl -s --max-time "$HEALTH_TIMEOUT" "$1/health"; }

worker_state() { json_string "$(health_json "$WORKER_URL")" state; }

# O check "consumer" do Worker em uma linha (estado, motivo e contadores), a partir do JSON indentado do /health.
consumer_summary() {
  health_json "$WORKER_URL" | tr -d '\n\r' | sed 's/[[:space:]]\{1,\}/ /g' \
    | grep -o '"name": "consumer".*"channelFailures": [0-9]*' | head -1 || true
}

worker_state_is() { [[ "$(worker_state)" == "$1" ]]; }

management_health_status() { json_string "$(health_json "$MANAGEMENT_URL")" status; }

management_health_is() { [[ "$(management_health_status)" == "$1" ]]; }

outbox_pending() { json_number "$(health_json "$MANAGEMENT_URL")" pendingMessages; }

# Sempre com o mesmo conjunto de arquivos: se o dashboard de observabilidade está de pé (ou foi pedido), a
# sobreposição entra em toda chamada, senão um `compose up` recriaria os hosts sem as variáveis do OTLP.
compose() {
  local files=(-f docker-compose.yml)
  if [[ "${CASHFLOW_OBSERVABILITY:-}" == "1" ]] || docker ps --format '{{.Names}}' 2>/dev/null | grep -q '^cashflow-aspire-dashboard-1$'; then
    files+=(-f docker-compose.observability.yml)
  fi
  # Carga (harness/scripts/load.sh): k6 na rede do Compose e Worker escalável.
  [[ "${CASHFLOW_LOAD:-}" == "1" ]] && files+=(-f docker-compose.load.yml)
  (cd "$HARNESS_ROOT" && docker compose "${files[@]}" "$@")
}

# Garante o ambiente inteiro de pé (religa o que uma demonstração anterior tenha deixado parado) e espera as três
# sondas em 200. O `--wait` do Compose desiste assim que vê um container "unhealthy", e o Worker fica assim enquanto
# o banco que acabou de religar não volta; por isso o erro é tolerado e quem decide são as sondas abaixo.
wait_environment_ready() {
  compose up -d --no-build --wait --wait-timeout 120 >/dev/null 2>&1 \
    || echo "aviso: o Compose reportou serviço não saudável ao religar; aguardando a recuperação pelas sondas"
  wait_until 90 "gestão pronta" ready_is "$MANAGEMENT_URL" 200
  wait_until 90 "API de consolidação pronta" ready_is "$CONSOLIDATION_URL" 200
  wait_until 90 "Worker pronto (consumindo)" ready_is "$WORKER_URL" 200
}

section() { echo; echo "== $1"; }
