# Funções comuns aos scripts PowerShell do harness (equivalente de lib.sh).
#
# O Tee-Object do PowerShell 5.1 grava UTF-16LE e não aceita -Encoding. A evidência precisa ser UTF-8 sem BOM e com
# quebra de linha LF, igual à gravada pelos .sh, para que o diff do git e o grep do CI leiam o mesmo arquivo seja qual
# for o shell que o produziu. Tee-Evidence faz o que Tee-Object fazia (mostra e grava), com essa codificação.
# Os .ps1 deste diretório têm BOM UTF-8 de propósito: sem ele, o PowerShell 5.1 lê o arquivo como ANSI e os
# acentos dos textos em português saem trocados.
$script:EvidenceEncoding = New-Object System.Text.UTF8Encoding($false)
# O dotnet e o docker escrevem UTF-8; sem isto o PowerShell 5.1 decodifica a saída deles na página de código OEM
# (850) e "Compilação" vira "Compila├º├úo" na evidência.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Get-GitCommit { $commit = git rev-parse --short HEAD 2>$null; if ($commit) { $commit } else { 'sem git' } }

function Tee-Evidence {
    param(
        [Parameter(Mandatory)][string]$Path,
        [switch]$Append,
        [Parameter(ValueFromPipeline)]$InputObject
    )
    begin {
        if (-not $Append) { [IO.File]::WriteAllText($Path, '', $script:EvidenceEncoding) }
        $writer = New-Object System.IO.StreamWriter($Path, $true, $script:EvidenceEncoding)
        $writer.NewLine = "`n"
    }
    process {
        $InputObject
        $text = if ($InputObject -is [string]) { $InputObject } else { ($InputObject | Out-String).TrimEnd("`r", "`n") }
        foreach ($line in ($text -split "`r?`n")) { $writer.WriteLine($line) }
    }
    end { $writer.Dispose() }
}
