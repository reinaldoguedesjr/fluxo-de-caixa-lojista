#!/usr/bin/env bash
# Carga com k6 sobre o ambiente do Compose (CA-14 e matriz D4). O k6 roda pela imagem grafana/k6 dentro da rede
# do Compose (docker-compose.load.yml); nada é instalado na máquina. Cada execução grava
# harness/evidence/load-<nome>.log e, em harness/evidence/load/, o resumo JSON do k6 e um chave=valor.
#
#   load.sh read                         50 consultas/s de saldo diário por 2 min (erro < 5%, p95 reportado)
#   load.sh write [-r N] [-d N] [-o S]   50 lançamentos/s por 2 min com N réplicas do Worker (1) e dispatch N (4);
#                                        -o S para o Worker por S segundos no meio da carga e mede a drenagem
#   load.sh matrix                       write para réplicas {1, 2} × dispatch {1, 4, 8}, mais a tabela comparativa
#
# LOAD_RATE (50) e LOAD_DURATION (2m) ajustam o alvo. Ao terminar, o ambiente volta ao padrão (1 Worker com porta).
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"
docker info >/dev/null 2>&1 || { echo "Docker não está em execução." >&2; exit 2; }

export CASHFLOW_LOAD=1
LOAD_DIR="$EVIDENCE_DIR/load"
mkdir -p "$LOAD_DIR"

hardware() {
  local mem; mem="$(docker info --format '{{.MemTotal}}')"
  echo "docker: $(docker info --format '{{.NCPU}} CPUs, {{.OperatingSystem}}'), $(( mem / 1073741824 )) GiB"
  echo "host: $(uname -s -m)"
  if command -v lscpu >/dev/null 2>&1; then
    lscpu | grep -E 'Model name' | sed 's/ \{2,\}/ /g'
  elif command -v powershell.exe >/dev/null 2>&1; then
    echo "cpu: $(powershell.exe -NoProfile -Command '(Get-CimInstance Win32_Processor).Name' | tr -d '\r')"
  fi
  echo "alvo: ${LOAD_RATE:-50} req/s por ${LOAD_DURATION:-2m}"
}

workers_healthy() { compose ps consolidation-worker --format '{{.Health}}' 2>/dev/null | grep -c healthy || true; }
workers_healthy_is() { [[ "$(workers_healthy)" == "$1" ]]; }

kv_value() { grep "^$2=" "$LOAD_DIR/$1.kv" 2>/dev/null | head -1 | cut -d= -f2; }

# Amostra a fila de trabalho, a Outbox pendente e a DLQ a cada 5 s, em segundo plano, para a evidência.
start_sampler() {
  SAMPLER_FILE="$(mktemp)"
  (
    t0="$(date +%s)"
    while true; do
      echo "t=+$(( $(date +%s) - t0 ))s fila=$(queue_ready "$WORK_QUEUE") outbox_pendentes=$(outbox_pending) dlq=$(queue_ready "$DEAD_LETTER_QUEUE")"
      sleep 5
    done
  ) >"$SAMPLER_FILE" 2>/dev/null &
  SAMPLER_PID=$!
}

stop_sampler() {
  kill "$SAMPLER_PID" 2>/dev/null || true
  wait "$SAMPLER_PID" 2>/dev/null || true
  section "Amostras a cada 5 s (fila de trabalho, Outbox pendente, DLQ)"
  cat "$SAMPLER_FILE"
  rm -f "$SAMPLER_FILE"
}

# Garante N réplicas do Worker saudáveis com o dispatch pedido. O `up` recria o Worker quando o dispatch muda.
prepare_workers() {
  local replicas="$1" dispatch="$2"
  export CASHFLOW_DISPATCH="$dispatch"
  compose up -d --no-build --wait --wait-timeout 180 --scale consolidation-worker="$replicas" >/dev/null 2>&1 \
    || echo "aviso: o Compose reportou serviço não saudável; aguardando pelas sondas"
  wait_until 120 "gestão pronta" ready_is "$MANAGEMENT_URL" 200
  wait_until 120 "API de consolidação pronta" ready_is "$CONSOLIDATION_URL" 200
  wait_until 120 "$replicas Worker(s) saudável(is)" workers_healthy_is "$replicas"
  compose ps consolidation-worker
  echo "dispatch configurado: $(compose exec -T consolidation-worker printenv Consumer__DispatchConcurrency 2>/dev/null | tr -d '\r')"
}

run_read() {
  section "Hardware e alvo"
  hardware
  section "Ambiente"
  prepare_workers 1 4
  local date; date="$(demo_date)"
  echo "data consultada: $date (lançamentos consolidados: $(entries_count "$date"))"
  # MSYS_NO_PATHCONV: no Git Bash do Windows, sem isso o caminho /scripts/... dentro do container vira C:/Program Files/Git/scripts.
  section "k6: leitura"
  MSYS_NO_PATHCONV=1 compose run --rm --no-deps -e LOAD_RUN=read -e LOAD_DATE="$date" k6 run --quiet /scripts/read-balances.js
}

# Uso: run_write <réplicas> <dispatch> <segundos de Worker parado, 0 para nenhum>
run_write() {
  local replicas="$1" dispatch="$2" outage="$3" run="write-r$1-d$2" k6_status=0 outage_pid=""
  (( outage > 0 )) && run="$run-outage$outage"
  section "Hardware e alvo"
  hardware
  section "Ambiente: $replicas réplica(s) do Worker, dispatch $dispatch"
  prepare_workers "$replicas" "$dispatch"
  local date initial; date="$(demo_date)"; initial="$(entries_count "$date")"
  echo "data dos lançamentos: $date (já consolidados antes da carga: $initial)"

  start_sampler
  if (( outage > 0 )); then
    (
      sleep 30
      echo "[falha injetada] t=+30s: parando o Worker por ${outage}s"
      compose stop consolidation-worker >/dev/null 2>&1
      sleep "$outage"
      echo "[falha injetada] t=+$((30 + outage))s: religando o Worker"
      compose start consolidation-worker >/dev/null 2>&1
    ) &
    outage_pid=$!
  fi

  section "k6: escrita"
  MSYS_NO_PATHCONV=1 compose run --rm --no-deps -e LOAD_RUN="$run" -e LOAD_DATE="$date" k6 run --quiet /scripts/write-entries.js || k6_status=$?
  local finished; finished="$(date +%s)"
  [[ -n "$outage_pid" ]] && wait "$outage_pid"

  section "Consolidação de tudo o que foi aceito"
  local accepted expected; accepted="$(kv_value "$run" accepted)"; expected=$(( initial + ${accepted:-0} ))
  echo "aceitos pelo k6: ${accepted:-?}; esperado no saldo: $expected"
  if wait_until 300 "100% consolidados ($expected no saldo de $date)" entries_count_is "$date" "$expected"; then
    local drain=$(( $(date +%s) - finished ))
    echo "drenagem após o fim do k6: ${drain}s"
    echo "drain_seconds=$drain" >>"$LOAD_DIR/$run.kv"
  else
    echo "FALHA: saldo parou em $(entries_count "$date")"
    k6_status=1
  fi
  echo "DLQ: $(queue_ready "$DEAD_LETTER_QUEUE") mensagem(ns)"
  stop_sampler
  return "$k6_status"
}

print_matrix() {
  echo "| Réplicas | Dispatch | Aceitos | POST p95 (ms) | Lag p50 (ms) | Lag p95 (ms) | Lag p99 (ms) | Sondas | Drenagem (s) |"
  echo "|---|---|---|---|---|---|---|---|---|"
  local r d run
  for r in 1 2; do
    for d in 1 4 8; do
      run="write-r$r-d$d"
      echo "| $r | $d | $(kv_value "$run" accepted) | $(kv_value "$run" post_p95_ms) | $(kv_value "$run" lag_p50_ms) | $(kv_value "$run" lag_p95_ms) | $(kv_value "$run" lag_p99_ms) | $(kv_value "$run" probes) | $(kv_value "$run" drain_seconds) |"
    done
  done
}

restore_environment() {
  unset CASHFLOW_LOAD CASHFLOW_DISPATCH
  compose up -d --no-build --wait --wait-timeout 120 --scale consolidation-worker=1 >/dev/null 2>&1 \
    || echo "aviso: o Compose reportou serviço não saudável ao restaurar o ambiente padrão" >&2
}
trap restore_environment EXIT

mode="${1:-}"; shift || true
replicas=1; dispatch=4; outage=0
while (( $# > 0 )); do
  case "$1" in
    -r|--replicas) replicas="$2"; shift 2 ;;
    -d|--dispatch) dispatch="$2"; shift 2 ;;
    -o|--worker-outage) outage="$2"; shift 2 ;;
    *) echo "argumento desconhecido: $1" >&2; exit 2 ;;
  esac
done

case "$mode" in
  read) run_logged load-read run_read ;;
  write)
    name="load-write-r$replicas-d$dispatch"; (( outage > 0 )) && name="$name-outage$outage"
    run_logged "$name" run_write "$replicas" "$dispatch" "$outage" ;;
  matrix)
    status=0
    for r in 1 2; do
      for d in 1 4 8; do
        run_logged "load-write-r$r-d$d" run_write "$r" "$d" 0 || status=1
      done
    done
    run_logged load-matrix print_matrix
    exit "$status" ;;
  *) echo "uso: load.sh read | write [-r N] [-d N] [-o S] | matrix" >&2; exit 2 ;;
esac
