#!/usr/bin/env bash
# Testes unitários, de arquitetura e de contrato. Não precisam de Docker.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
run_logged test-unit dotnet test tests/CashFlow.UnitTests -c Release --nologo
