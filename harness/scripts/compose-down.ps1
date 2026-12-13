# Equivalente PowerShell de compose-down.sh. Derruba o ambiente e apaga os volumes. Não grava evidência.
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
Invoke-Compose down -v --remove-orphans
