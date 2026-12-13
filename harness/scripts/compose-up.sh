#!/usr/bin/env bash
# Sobe o ambiente completo com o Docker Compose e só retorna quando os seis serviços estão saudáveis.
# Mostra o estado final dos containers e as versões em uso. Com --observability, inclui o Aspire Dashboard
# (docker-compose.observability.yml) e os hosts passam a exportar métricas, traces e logs para ele.
[[ "${1:-}" == "--observability" ]] && export CASHFLOW_OBSERVABILITY=1
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"
docker info >/dev/null 2>&1 || { echo "Docker não está em execução." >&2; exit 2; }

compose_up() {
  compose version
  compose up --build --wait --wait-timeout 300
  echo
  compose ps
}

run_logged compose-up compose_up
