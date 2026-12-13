#!/usr/bin/env bash
# Testes de integração e ponta a ponta com Testcontainers. Exigem Docker em execução.
# Os dois projetos rodam em sequência porque compartilham os containers por suíte, não entre suítes.
# A suíte ponta a ponta passa a rodar na etapa 4, quando os dois sistemas existirem.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
docker info >/dev/null 2>&1 || { echo "Docker não está em execução." >&2; exit 2; }
run_logged test-integration dotnet test tests/CashFlow.IntegrationTests -c Release --nologo
# run_logged test-e2e dotnet test tests/CashFlow.EndToEndTests -c Release --nologo
