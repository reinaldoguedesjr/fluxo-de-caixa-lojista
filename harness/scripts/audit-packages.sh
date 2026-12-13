#!/usr/bin/env bash
# Auditoria de dependências: lista pacotes (diretos e transitivos) com vulnerabilidades conhecidas no feed do NuGet e
# falha se houver algum. A saída legível fica na evidência; a decisão usa o JSON, que não depende do idioma do SDK.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

audit() {
  dotnet restore CashFlow.slnx --nologo -v q
  dotnet list CashFlow.slnx package --vulnerable --include-transitive
  local report
  report="$(dotnet list CashFlow.slnx package --vulnerable --include-transitive --format json)"
  if grep -q '"vulnerabilities"' <<<"$report"; then
    echo "FALHA: há pacotes com vulnerabilidades conhecidas (detalhe acima)."
    return 1
  fi
  echo "AUDITORIA OK: nenhum pacote com vulnerabilidade conhecida."
}

run_logged audit-packages audit
