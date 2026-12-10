<#
.SYNOPSIS
    Cài bookmarklet "VanAn Portal Fill" thẳng vào thanh bookmark Chrome/Edge
    (ghi vào file Bookmarks JSON của trình duyệt — trình duyệt PHẢI đóng hẳn).

.DESCRIPTION
    BR-9 portal-fill autofill. Idempotent: nếu bookmark đã có → chỉ update URL.
    Backup Bookmarks → Bookmarks.bak-vanan trước khi ghi.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts/install-portal-fill-bookmark.ps1
#>
[CmdletBinding()]
param(
    [string]$ScriptUrl = 'https://app2.khachvip.online/js/portal-fill.js?v=4',
    [string]$BookmarkName = 'VanAn Portal Fill'
)

$jsUrl = "javascript:(function(){var s=document.createElement('script');s.src='$ScriptUrl';document.body.appendChild(s);})();"

$targets = @(
    @{ Name = 'Chrome'; Proc = 'chrome';
       Path = "$env:LOCALAPPDATA\Google\Chrome\User Data\Default\Bookmarks" },
    @{ Name = 'Edge';   Proc = 'msedge';
       Path = "$env:LOCALAPPDATA\Microsoft\Edge\User Data\Default\Bookmarks" }
)

$done = 0
foreach ($t in $targets) {
    if (-not (Test-Path $t.Path)) { Write-Host "[$($t.Name)] không thấy profile — bỏ qua."; continue }

    if (Get-Process -Name $t.Proc -ErrorAction SilentlyContinue) {
        Write-Warning "[$($t.Name)] đang chạy — đóng hẳn $($t.Name) rồi chạy lại script."
        continue
    }

    $json = Get-Content $t.Path -Raw -Encoding UTF8 | ConvertFrom-Json
    $bar = $json.roots.bookmark_bar
    if (-not $bar.children) { $bar | Add-Member children @() -Force }

    $existing = @($bar.children) | Where-Object { $_.name -eq $BookmarkName -and $_.type -eq 'url' }
    if ($existing) {
        $existing[0].url = $jsUrl
        Write-Host "[$($t.Name)] bookmark '$BookmarkName' đã có → update URL mới nhất."
    } else {
        $node = [pscustomobject]@{
            type = 'url'; name = $BookmarkName; url = $jsUrl
            date_added = [string]([DateTimeOffset]::Now.ToUnixTimeMilliseconds() * 10 + 116444736000000000)
            id = [string](([int]($bar.children | Measure-Object id -Maximum).Maximum) + 1)
            guid = [guid]::NewGuid().ToString()
        }
        $bar.children += $node
        Write-Host "[$($t.Name)] thêm bookmark '$BookmarkName' vào thanh bookmark."
    }

    Copy-Item $t.Path "$($t.Path).bak-vanan" -Force
    $json | ConvertTo-Json -Depth 32 -Compress | Set-Content $t.Path -Encoding UTF8
    $done++
}

if ($done -gt 0) {
    Write-Host "`nXong — mở lại trình duyệt, bookmark 'VanAn Portal Fill' trên thanh bookmark."
    Write-Host "Dùng: login cổng ĐKKD → mở wizard hồ sơ → bấm bookmark → chọn file JSON portal-export."
} else {
    Write-Host "`nKhông cài được — kiểm tra trình duyệt đã đóng hẳn chưa."
}
