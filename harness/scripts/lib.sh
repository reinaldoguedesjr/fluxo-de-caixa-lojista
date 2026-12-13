#!/usr/bin/env bash
# Funções comuns aos scripts do harness. Cada script grava sua saída em harness/evidence/<nome>.log,
# sobrescrevendo a execução anterior; o histórico fica no git.

set -euo pipefail

HARNESS_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
EVIDENCE_DIR="$HARNESS_ROOT/harness/evidence"

# Uso: run_logged <nome-da-evidencia> <comando...>
# Executa o comando a partir da raiz do repositório, mostra a saída e a grava com cabeçalho de data e commit.
run_logged() {
  local name="$1"
  shift
  local log="$EVIDENCE_DIR/$name.log"
  mkdir -p "$EVIDENCE_DIR"
  cd "$HARNESS_ROOT"
  {
    echo "# $name"
    echo "# data (UTC): $(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "# commit: $(git rev-parse --short HEAD 2>/dev/null || echo 'sem git')"
    echo "# comando: $*"
    echo
    "$@"
  } 2>&1 | tee "$log"
  local status="${PIPESTATUS[0]}"
  echo "# código de saída: $status" | tee -a "$log"
  return "$status"
}
