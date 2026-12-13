# Equivalente PowerShell de compose-up.sh. Sobe o ambiente e só retorna quando os seis serviços estão saudáveis.
. (Join-Path $PSScriptRoot 'demo-lib.ps1')
docker info *> $null
if ($LASTEXITCODE -ne 0) { Write-Error 'Docker não está em execução.'; exit 2 }

Invoke-Logged 'compose-up' {
    Invoke-Compose version
    Invoke-Compose up --build --wait --wait-timeout 300
    if ($LASTEXITCODE -ne 0) { Fail 'docker compose up' }
    Write-Output ''
    Invoke-Compose ps
}
