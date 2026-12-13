#!/usr/bin/env bash
# Independência no outro sentido: com a gestão parada, a consolidação continua respondendo o saldo e o Worker segue
# pronto; ao religar, a gestão volta a aceitar lançamentos e eles chegam ao saldo. Exige o ambiente de pé (compose-up).
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

demo() {
  local date before
  date="$(demo_date)"
  wait_environment_ready
  before="$(entries_count "$date")"

  section "Parando a gestão"
  compose stop management-api
  wait_until 30 "gestão fora" ready_is "$MANAGEMENT_URL" 000
  echo "lançamento com a gestão parada: HTTP $(post_entry Credit 1.00 "$date") (esperado 000: não há quem responda)"
  echo "API de consolidação /health/ready: $(http_status "$CONSOLIDATION_URL/health/ready")"
  echo "Worker /health/ready: $(http_status "$WORKER_URL/health/ready")"
  echo "saldo do dia $date segue disponível: $(daily_balance "$date")"
  [[ "$(http_status "$CONSOLIDATION_URL/health/ready")" == "200" && "$(http_status "$WORKER_URL/health/ready")" == "200" ]] \
    || { echo "FALHA: a consolidação deveria seguir pronta"; return 1; }

  section "Religando a gestão"
  compose start management-api
  wait_until 60 "gestão pronta" ready_is "$MANAGEMENT_URL" 200
  [[ "$(post_entry Credit 7.00 "$date")" == "201" ]] || { echo "FALHA: lançamento recusado após religar"; return 1; }
  wait_until 30 "lançamento consolidado" entries_count_is "$date" "$((before + 1))"
  echo "saldo do dia depois: $(daily_balance "$date")"

  echo
  echo "DEMO OK: a consolidação não depende da gestão, e a gestão volta a operar sem intervenção"
}

run_logged demo-management-down demo
