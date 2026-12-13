#!/usr/bin/env bash
# Smoke do ambiente do Compose: os três hosts prontos, a policy real aplicada à fila de trabalho, um crédito e um
# débito registrados na gestão e refletidos no saldo da consolidação, DLQ vazia. Exige o ambiente de pé (compose-up).
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"

smoke() {
  local date before body after
  date="$(demo_date)"

  section "Prontidão dos três hosts"
  wait_environment_ready

  section "Policy efetiva da fila de trabalho (ADR-0009): a fila não pode existir sem DLX"
  policy_has_dlx() { queue_json "$WORK_QUEUE" | grep -q '"dead-letter-exchange":"cashflow.dlx"'; }
  wait_until 60 "policy efetiva visível na API de gerenciamento" policy_has_dlx
  queue_json "$WORK_QUEUE" | grep -o '"effective_policy_definition":{[^}]*}'

  section "Crédito de 1000.00 e débito de 300.00 em $date"
  before="$(entries_count "$date")"
  echo "lançamentos já consolidados no dia: $before"
  [[ "$(post_entry Credit 1000.00 "$date")" == "201" ]] || { echo "FALHA: crédito recusado"; return 1; }
  [[ "$(post_entry Debit 300.00 "$date")" == "201" ]] || { echo "FALHA: débito recusado"; return 1; }
  wait_until 15 "dois lançamentos a mais no saldo do dia" entries_count_is "$date" "$((before + 2))"
  body="$(daily_balance "$date")"
  echo "$body"

  section "DLQ"
  after="$(queue_ready "$DEAD_LETTER_QUEUE")"
  echo "mensagens na DLQ: $after"
  [[ "$after" == "0" ]] || { echo "FALHA: DLQ deveria estar vazia"; return 1; }

  echo
  echo "SMOKE OK"
}

run_logged smoke smoke
