# Equivalente PowerShell de demo-lib.sh: funções comuns ao smoke e às demonstrações sobre o ambiente do Compose.
# Cada script chama Invoke-Logged, que grava a saída em harness/evidence/<nome>.log com o mesmo cabeçalho dos .sh.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'lib.ps1')
$script:Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:ManagementUrl = 'http://localhost:5100'
$script:ConsolidationUrl = 'http://localhost:5200'
$script:WorkerUrl = 'http://localhost:5300'
$script:RabbitMqUrl = 'http://localhost:15672'
$script:WorkQueue = 'consolidation.entry-recorded'
$script:DeadLetterQueue = 'consolidation.entry-recorded.dlq'

$script:RabbitMqUser = 'cashflow'
$script:RabbitMqPassword = 'cashflow-dev'
$envFile = Join-Path $script:Root '.env'
if (Test-Path $envFile) {
    foreach ($line in Get-Content $envFile) {
        if ($line -match '^\s*RABBITMQ_USER=(.+)$') { $script:RabbitMqUser = $Matches[1].Trim() }
        if ($line -match '^\s*RABBITMQ_PASSWORD=(.+)$') { $script:RabbitMqPassword = $Matches[1].Trim() }
    }
}

function Get-DemoDate { (Get-Date).ToUniversalTime().AddDays(-1).ToString('yyyy-MM-dd') }

function Invoke-Logged([string]$Name, [scriptblock]$Body) {
    $log = Join-Path $script:Root "harness\evidence\$Name.log"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    Set-Location $script:Root
    $commit = (git rev-parse --short HEAD 2>$null); if (-not $commit) { $commit = 'sem git' }
    $header = "# $Name`n# data (UTC): $((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))`n# commit: $commit`n# comando: $Name.ps1`n"
    $header | Tee-Evidence -Path $log
    $status = 0
    try { & $Body 2>&1 | Tee-Evidence -Path $log -Append } catch { $_ | Out-String | Tee-Evidence -Path $log -Append; $status = 1 }
    if ($script:Failed) { $status = 1 }
    "# código de saída: $status" | Tee-Evidence -Path $log -Append
    exit $status
}

function Fail([string]$Message) { Write-Output "FALHA: $Message"; $script:Failed = $true }

function Get-HttpStatus([string]$Url) {
    try { return [int](Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 5).StatusCode }
    catch { if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode } else { return 0 } }
}

# Prazo de 20 s: com um banco parado, o check do PostgreSQL em /health só desiste depois que a resolução de nome do
# container falha (cerca de 5 s no Docker em Linux).
function Get-Json([string]$Url, [string]$User, [string]$Password) {
    try {
        $headers = @{}
        if ($User) { $headers['Authorization'] = 'Basic ' + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("$User`:$Password")) }
        return (Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 20 -Headers $headers).Content | ConvertFrom-Json
    } catch {
        if ($_.Exception.Response) { try { $reader = New-Object IO.StreamReader($_.Exception.Response.GetResponseStream()); return $reader.ReadToEnd() | ConvertFrom-Json } catch { } }
        return $null
    }
}

# Escreve "ok: ..." ou "FALHA: ..." (e marca $script:Failed); não devolve valor, para que a saída chegue à evidência
# sem "| Out-Null" e quem precisa desistir consulte $script:Failed.
function Wait-Until([int]$TimeoutSeconds, [string]$Description, [scriptblock]$Condition) {
    $started = Get-Date
    while (-not (& $Condition)) {
        if (((Get-Date) - $started).TotalSeconds -ge $TimeoutSeconds) { Fail "'$Description' não aconteceu em ${TimeoutSeconds}s"; return }
        Start-Sleep -Seconds 1
    }
    Write-Output ("ok: $Description em {0}s" -f [int]((Get-Date) - $started).TotalSeconds)
}

function Post-Entry([string]$Type, [decimal]$Amount, [string]$Date) {
    $body = '{"type":"' + $Type + '","amount":' + $Amount.ToString([Globalization.CultureInfo]::InvariantCulture) + ',"date":"' + $Date + '"}'
    try { return [int](Invoke-WebRequest -Uri "$script:ManagementUrl/api/entries" -Method Post -ContentType 'application/json' -Body $body -UseBasicParsing -TimeoutSec 10).StatusCode }
    catch { if ($_.Exception.Response) { return [int]$_.Exception.Response.StatusCode } else { return 0 } }
}

function Post-Entries([int]$Count, [string]$Type, [decimal]$Amount, [string]$Date) {
    $failures = 0
    for ($i = 1; $i -le $Count; $i++) {
        $status = Post-Entry $Type $Amount $Date
        if ($status -ne 201) { $failures++; Write-Output "lançamento ${i}: HTTP $status" }
    }
    Write-Output "lançamentos aceitos: $($Count - $failures) de $Count"
    if ($failures -gt 0) { Fail 'lançamentos recusados' }
}

function Get-DailyBalance([string]$Date) { Get-Json "$script:ConsolidationUrl/api/daily-balances/$Date" }

function Get-EntriesCount([string]$Date) { $b = Get-DailyBalance $Date; if ($b) { [int]$b.entriesCount } else { -1 } }

function Get-QueueReady([string]$Queue) {
    $q = Get-Json "$script:RabbitMqUrl/api/queues/%2F/$Queue" $script:RabbitMqUser $script:RabbitMqPassword
    if ($q -and $null -ne $q.messages_ready) { [int]$q.messages_ready } else { -1 }
}

function Get-WorkerConsumer { $h = Get-Json "$script:WorkerUrl/health"; if ($h) { $h.checks | Where-Object { $_.name -eq 'consumer' } } }

function Get-WorkerState { $c = Get-WorkerConsumer; if ($c) { $c.data.state } else { '' } }

function Get-ManagementHealth { Get-Json "$script:ManagementUrl/health" }

function Get-OutboxPending { $h = Get-ManagementHealth; if ($h) { ($h.checks | Where-Object { $_.name -eq 'outbox-backlog' }).data.pendingMessages } else { -1 } }

# Sempre com o mesmo conjunto de arquivos: com o dashboard de pé (ou pedido via CASHFLOW_OBSERVABILITY=1), a
# sobreposição entra em toda chamada, senão um `compose up` recriaria os hosts sem as variáveis do OTLP.
function Invoke-Compose {
    Set-Location $script:Root
    $files = @('-f', 'docker-compose.yml')
    $dashboardUp = (docker ps --format '{{.Names}}' 2>$null) -contains 'cashflow-aspire-dashboard-1'
    if ($env:CASHFLOW_OBSERVABILITY -eq '1' -or $dashboardUp) { $files += @('-f', 'docker-compose.observability.yml') }
    # Carga (harness/scripts/load.ps1): k6 na rede do Compose e Worker escalável.
    if ($env:CASHFLOW_LOAD -eq '1') { $files += @('-f', 'docker-compose.load.yml') }
    docker compose @files @args
}

function Wait-EnvironmentReady {
    # Religa o que uma demonstração anterior tenha deixado parado. O --wait desiste ao ver um container "unhealthy"
    # (o Worker, enquanto o banco recém-religado não volta); o erro é tolerado e as sondas abaixo decidem.
    Invoke-Compose up -d --no-build --wait --wait-timeout 120 *> $null
    if ($LASTEXITCODE -ne 0) { Write-Output 'aviso: o Compose reportou serviço não saudável ao religar; aguardando a recuperação pelas sondas' }
    Wait-Until 90 'gestão pronta' { (Get-HttpStatus "$script:ManagementUrl/health/ready") -eq 200 }
    Wait-Until 90 'API de consolidação pronta' { (Get-HttpStatus "$script:ConsolidationUrl/health/ready") -eq 200 }
    Wait-Until 90 'Worker pronto (consumindo)' { (Get-HttpStatus "$script:WorkerUrl/health/ready") -eq 200 }
}

function Write-Section([string]$Title) { Write-Output ''; Write-Output "== $Title" }
