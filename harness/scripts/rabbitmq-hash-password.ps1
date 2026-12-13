# Equivalente PowerShell de rabbitmq-hash-password.sh. Gera o password_hash no formato rabbit_password_hashing_sha256.
# Uso: .\rabbitmq-hash-password.ps1 -Password <senha> [-SaltHex cafe4c0d]
param(
    [Parameter(Mandatory = $true)] [string] $Password,
    [string] $SaltHex
)
if (-not $SaltHex) { $SaltHex = -join ((1..4) | ForEach-Object { (Get-Random -Maximum 256).ToString("x2") }) }
$salt = [byte[]] -split ($SaltHex -replace "..", "0x`$& ")
$passwordBytes = [System.Text.Encoding]::UTF8.GetBytes($Password)
$sha = [System.Security.Cryptography.SHA256]::Create()
$digest = $sha.ComputeHash($salt + $passwordBytes)
[Convert]::ToBase64String($salt + $digest)
