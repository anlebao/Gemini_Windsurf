<# : batch + powershell polyglot — double-click để cài bookmarklet "VanAn Portal Fill"
@echo off
title Cai dat bookmarklet VanAn Portal Fill
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -LiteralPath '%~f0' -Raw | Invoke-Expression"
pause
exit /b
#>
$ErrorActionPreference = 'Stop'
$ScriptUrl   = 'https://app2.khachvip.online/js/portal-fill.js?v=4'
$BookmarkName = 'VanAn Portal Fill'
$jsUrl = "javascript:(function(){var s=document.createElement('script');s.src='$ScriptUrl';document.body.appendChild(s);})();"

$targets = @(
    @{ Name = 'Chrome'; Proc = 'chrome';
       Path = "$env:LOCALAPPDATA\Google\Chrome\User Data\Default\Bookmarks" },
    @{ Name = 'Edge';   Proc = 'msedge';
       Path = "$env:LOCALAPPDATA\Microsoft\Edge\User Data\Default\Bookmarks" }
)

$done = 0
foreach ($t in $targets) {
    if (-not (Test-Path $t.Path)) { Write-Host "[$($t.Name)] khong thay profile - bo qua."; continue }
    if (Get-Process -Name $t.Proc -ErrorAction SilentlyContinue) {
        Write-Warning "[$($t.Name)] dang chay - dong han $($t.Name) roi chay lai file nay."
        continue
    }
    $json = Get-Content $t.Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $bar = $json.roots.bookmark_bar
    if (-not $bar.children) { $bar | Add-Member children @() -Force }

    $existing = @($bar.children) | Where-Object { $_.name -eq $BookmarkName -and $_.type -eq 'url' }
    if ($existing) {
        $existing[0].url = $jsUrl
        Write-Host "[$($t.Name)] bookmark '$BookmarkName' da co -> update URL moi nhat."
    } else {
        $maxId = 0
        foreach ($c in @($bar.children)) { try { if ([int]$c.id -gt $maxId) { $maxId = [int]$c.id } } catch {} }
        $node = [pscustomobject]@{
            type = 'url'; name = $BookmarkName; url = $jsUrl
            date_added = [string]([DateTimeOffset]::Now.ToUnixTimeMilliseconds() * 10 + 116444736000000000)
            id = [string]($maxId + 1)
            guid = [guid]::NewGuid().ToString()
        }
        $bar.children += $node
        Write-Host "[$($t.Name)] them bookmark '$BookmarkName' vao thanh bookmark."
    }
    Copy-Item $t.Path "$($t.Path).bak-vanan" -Force
    $json | ConvertTo-Json -Depth 32 -Compress | Set-Content $t.Path -Encoding UTF8
    $done++
}

Write-Host ""
if ($done -gt 0) {
    Write-Host "XONG - mo lai trinh duyet, bookmark 'VanAn Portal Fill' tren thanh bookmark."
    Write-Host "Dung: login cong DKKD -> mo wizard ho so -> bam bookmark -> chon file JSON portal-export."
} else {
    Write-Host "KHONG CAI DUOC - kiem tra trinh duyet da dong han chua."
}
