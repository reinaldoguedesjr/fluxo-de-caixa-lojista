#!/usr/bin/env bash
# Revisão de segredos antes de publicar o repositório (AGENTS.md, regra 7; docs/threat-model.md). Varre o histórico
# inteiro do git, e não só a árvore atual, porque o que entrou em qualquer commit continua acessível no repositório
# público. Falha (código 1) com qualquer achado; a saída é a evidência da revisão.
#
#   1. Nenhum arquivo que nunca deveria ser versionado entrou em commit algum: o enunciado em PDF, .env, chaves e
#      certificados.
#   2. Nenhuma linha adicionada em qualquer commit tem padrão de token ou chave conhecido (GitHub, AWS, Slack, Google,
#      JWT, chave privada PEM, URI de banco ou broker com senha literal).
#   3. As credenciais de desenvolvimento (cashflow-dev, troque-me) só aparecem, em todo o histórico, nos arquivos que
#      as declaram como tal; a senha real do broker fica no hash do definitions.json e em variável de ambiente.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

# Arquivos onde a credencial de desenvolvimento é declarada como tal (README, exemplo de .env, padrões do Compose,
# scripts do harness e o apoio de teste que sobe o broker com as mesmas definições), mais estes dois scripts, que
# contêm o texto como padrão de busca, e o SDD, cujo checklist de publicação citou os valores uma vez (commit
# 5773480): o histórico não é reescrito, então o arquivo fica na lista.
DEV_CREDENTIAL_ALLOWLIST=(
  README.md
  .env.example
  docker-compose.yml
  docs/SDD.md
  harness/scripts/demo-lib.sh
  harness/scripts/demo-lib.ps1
  harness/scripts/secrets-scan.sh
  harness/scripts/secrets-scan.ps1
  tests/CashFlow.TestSupport/RabbitMq/RabbitMqTestServer.cs
)

FORBIDDEN_PATHS='\.pdf$|(^|/)\.env$|\.pfx$|\.p12$|\.pem$|\.key$|\.jks$|(^|/)id_(rsa|ed25519|ecdsa)(\.pub)?$|(^|/)secrets?\.(json|ya?ml)$'
TOKEN_PATTERNS='ghp_[A-Za-z0-9]{36}|github_pat_[A-Za-z0-9_]{22,}|gh[osur]_[A-Za-z0-9]{36}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY|xox[baprs]-[A-Za-z0-9-]{10,}|sk-[A-Za-z0-9]{32,}|AIza[0-9A-Za-z_-]{35}|eyJ[A-Za-z0-9_-]{20,}\.eyJ[A-Za-z0-9_-]{20,}|(postgres(ql)?|amqps?|mongodb|redis|mysql)://[^:/$@{%[:space:]]+:[^@$%{[:space:]]+@'

secrets_scan() {
  local findings=0 commits files hits

  commits="$(git rev-list --all | wc -l | tr -d ' ')"
  echo "commits no histórico: $commits; arquivos rastreados agora: $(git ls-files | wc -l | tr -d ' ')"

  echo
  echo "== 1. Arquivos que nunca deveriam ter sido versionados (todo o histórico)"
  files="$(git log --all --name-only --pretty=format: | sort -u | grep -E "$FORBIDDEN_PATHS" || true)"
  if [[ -n "$files" ]]; then echo "ACHADO:"; echo "$files"; findings=$((findings + 1)); else echo "ok: nenhum .pdf, .env, chave ou certificado em commit algum"; fi
  grep -qE '^\.env$' .gitignore && echo "ok: .env está no .gitignore" || { echo "ACHADO: .env não está no .gitignore"; findings=$((findings + 1)); }

  echo
  echo "== 2. Padrões de token ou chave em linhas adicionadas (todo o histórico)"
  hits="$(git log --all -p --no-color --format='commit %h' | grep -E '^(\+|commit )' | grep -E -B0 "$TOKEN_PATTERNS" || true)"
  if [[ -n "$hits" ]]; then echo "ACHADO:"; echo "$hits" | head -40; findings=$((findings + 1)); else echo "ok: nenhum padrão de token, chave privada ou URI com senha literal"; fi

  echo
  echo "== 3. Credenciais de desenvolvimento só onde são declaradas como tal (todo o histórico)"
  # Histórico inteiro mais a árvore de trabalho, para o achado aparecer antes do commit, não só no CI.
  files="$( { git grep -l -I -e 'cashflow-dev' -e 'troque-me' $(git rev-list --all) -- . 2>/dev/null | cut -d: -f2-; git grep -l -I -e 'cashflow-dev' -e 'troque-me' -- . 2>/dev/null; } | sort -u)"
  local unexpected=""
  while IFS= read -r path; do
    [[ -z "$path" ]] && continue
    printf '%s\n' "${DEV_CREDENTIAL_ALLOWLIST[@]}" | grep -qxF "$path" || unexpected+="$path"$'\n'
  done <<< "$files"
  echo "arquivos com a credencial de desenvolvimento em algum commit:"
  echo "$files" | sed 's/^/  /'
  if [[ -n "$unexpected" ]]; then echo "ACHADO: fora da lista esperada:"; printf '%s' "$unexpected" | sed 's/^/  /'; findings=$((findings + 1)); else echo "ok: só nos arquivos esperados"; fi
  if git ls-files 'src/**/appsettings*.json' | xargs grep -n -i '"password": *"[^"]' >/dev/null 2>&1; then
    echo "ACHADO: appsettings versionado com senha preenchida"; findings=$((findings + 1))
  else
    echo "ok: nenhum appsettings versionado tem senha preenchida (vem de variável de ambiente)"
  fi

  echo
  if (( findings == 0 )); then echo "REVISÃO DE SEGREDOS OK: nada a remover antes de publicar"; else echo "REVISÃO DE SEGREDOS COM $findings ACHADO(S)"; return 1; fi
}

run_logged secrets-scan secrets_scan
