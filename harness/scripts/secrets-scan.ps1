# Equivalente PowerShell de secrets-scan.sh: revisão de segredos em todo o histórico do git antes de publicar.
# Falha (código 1) com qualquer achado. Veja as três verificações no cabeçalho do .sh.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$log = Join-Path $root 'harness\evidence\secrets-scan.log'
Set-Location $root
New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null

# Os dois scripts de varredura entram na lista porque contêm o texto como padrão de busca; o SDD, porque o checklist
# de publicação citou os valores uma vez (commit 5773480) e o histórico não é reescrito.
$allowlist = @('README.md', '.env.example', 'docker-compose.yml', 'docs/SDD.md', 'harness/scripts/demo-lib.sh', 'harness/scripts/demo-lib.ps1', 'harness/scripts/secrets-scan.sh', 'harness/scripts/secrets-scan.ps1', 'tests/CashFlow.TestSupport/RabbitMq/RabbitMqTestServer.cs')
$forbiddenPaths = '\.pdf$|(^|/)\.env$|\.pfx$|\.p12$|\.pem$|\.key$|\.jks$|(^|/)id_(rsa|ed25519|ecdsa)(\.pub)?$|(^|/)secrets?\.(json|ya?ml)$'
$tokenPatterns = 'ghp_[A-Za-z0-9]{36}|github_pat_[A-Za-z0-9_]{22,}|gh[osur]_[A-Za-z0-9]{36}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY|xox[baprs]-[A-Za-z0-9-]{10,}|sk-[A-Za-z0-9]{32,}|AIza[0-9A-Za-z_-]{35}|eyJ[A-Za-z0-9_-]{20,}\.eyJ[A-Za-z0-9_-]{20,}|(postgres(ql)?|amqps?|mongodb|redis|mysql)://[^:/$@{%\s]+:[^@$%{\s]+@'

function Invoke-Scan {
    $findings = 0
    $commits = @(git rev-list --all)
    Write-Output "commits no histórico: $($commits.Count); arquivos rastreados agora: $(@(git ls-files).Count)"

    Write-Output ''; Write-Output '== 1. Arquivos que nunca deveriam ter sido versionados (todo o histórico)'
    $files = @(git log --all --name-only --pretty=format: | Where-Object { $_ } | Sort-Object -Unique | Where-Object { $_ -match $forbiddenPaths })
    if ($files.Count -gt 0) { Write-Output 'ACHADO:'; $files; $findings++ } else { Write-Output 'ok: nenhum .pdf, .env, chave ou certificado em commit algum' }
    if ((Get-Content .gitignore) -contains '.env') { Write-Output 'ok: .env está no .gitignore' } else { Write-Output 'ACHADO: .env não está no .gitignore'; $findings++ }

    Write-Output ''; Write-Output '== 2. Padrões de token ou chave em linhas adicionadas (todo o histórico)'
    $hits = @(git log --all -p --no-color --format='commit %h' | Where-Object { $_ -match '^(\+|commit )' } | Where-Object { $_ -match $tokenPatterns })
    if ($hits.Count -gt 0) { Write-Output 'ACHADO:'; $hits | Select-Object -First 40; $findings++ } else { Write-Output 'ok: nenhum padrão de token, chave privada ou URI com senha literal' }

    Write-Output ''; Write-Output '== 3. Credenciais de desenvolvimento só onde são declaradas como tal (todo o histórico)'
    # Histórico inteiro mais a árvore de trabalho, para o achado aparecer antes do commit, não só no CI.
    $withCredential = @(@(git grep -l -I -e 'cashflow-dev' -e 'troque-me' $commits -- . 2>$null | ForEach-Object { $_.Substring($_.IndexOf(':') + 1) }) + @(git grep -l -I -e 'cashflow-dev' -e 'troque-me' -- . 2>$null) | Sort-Object -Unique)
    Write-Output 'arquivos com a credencial de desenvolvimento em algum commit:'
    $withCredential | ForEach-Object { Write-Output "  $_" }
    $unexpected = @($withCredential | Where-Object { $allowlist -notcontains $_ })
    if ($unexpected.Count -gt 0) { Write-Output 'ACHADO: fora da lista esperada:'; $unexpected | ForEach-Object { Write-Output "  $_" }; $findings++ } else { Write-Output 'ok: só nos arquivos esperados' }
    $filled = @(git ls-files 'src/**/appsettings*.json' | ForEach-Object { Select-String -Path $_ -Pattern '"password": *"[^"]' })
    if ($filled.Count -gt 0) { Write-Output 'ACHADO: appsettings versionado com senha preenchida'; $findings++ } else { Write-Output 'ok: nenhum appsettings versionado tem senha preenchida (vem de variável de ambiente)' }

    Write-Output ''
    if ($findings -eq 0) { Write-Output 'REVISÃO DE SEGREDOS OK: nada a remover antes de publicar'; $script:Status = 0 }
    else { Write-Output "REVISÃO DE SEGREDOS COM $findings ACHADO(S)"; $script:Status = 1 }
}

$commit = (git rev-parse --short HEAD 2>$null); if (-not $commit) { $commit = 'sem git' }
"# secrets-scan`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $commit`n# comando: secrets-scan.ps1`n" | Tee-Evidence -Path $log
$script:Status = 1
Invoke-Scan | Tee-Evidence -Path $log -Append
"# código de saída: $script:Status" | Tee-Evidence -Path $log -Append
exit $script:Status
