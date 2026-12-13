#!/usr/bin/env bash
# Derruba o ambiente do Compose e apaga os volumes dos bancos e do broker. Não grava evidência.
source "$(dirname "${BASH_SOURCE[0]}")/demo-lib.sh"
compose down -v --remove-orphans
