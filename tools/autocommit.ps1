# Automatic local commits for SysSpecs.
#   powershell -ExecutionPolicy Bypass -File tools\autocommit.ps1          # commit pending changes once
#   powershell -ExecutionPolicy Bypass -File tools\autocommit.ps1 -Watch   # keep checking every 60 s
param(
    [switch]$Watch,
    [int]$IntervalSeconds = 60
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

function Invoke-AutoCommit {
    $status = git status --porcelain
    if (-not $status) { return $false }

    git add -A
    $files = @(git diff --cached --name-only)
    if ($files.Count -eq 0) { return $false }

    $summary = ($files | Select-Object -First 5) -join ', '
    if ($files.Count -gt 5) { $summary += " (+$($files.Count - 5) more)" }
    $message = "auto: update $summary`n`nCo-Authored-By: Claude Haiku 5.5 <noreply@anthropic.com>"

    $tmp = [System.IO.Path]::GetTempFileName()
    [System.IO.File]::WriteAllText($tmp, $message, (New-Object System.Text.UTF8Encoding($false)))
    git commit -q -F $tmp
    Remove-Item $tmp -ErrorAction SilentlyContinue
    Write-Host ("[{0}] committed {1} file(s)" -f (Get-Date -Format 'HH:mm:ss'), $files.Count)
    return $true
}

if (-not $Watch) {
    Invoke-AutoCommit | Out-Null
    exit 0
}

while ($true) {
    try { Invoke-AutoCommit | Out-Null } catch { Write-Warning $_ }
    Start-Sleep -Seconds $IntervalSeconds
}
