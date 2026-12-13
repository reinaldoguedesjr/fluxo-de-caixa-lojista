#!/usr/bin/env bash
# Compila a solução em Release. Avisos são erros (Directory.Build.props), então um build verde significa
# zero avisos de compilador, analisadores e estilo.
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
run_logged build dotnet build CashFlow.slnx -c Release --nologo
