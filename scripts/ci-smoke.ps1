#!/usr/bin/env pwsh
<#
.SYNOPSIS
    VanAn Smoke CI - fast pre-push gate. Build only projects touched by the push.
.DESCRIPTION
    GitHub Actions CI is the FULL gate (build + all tests + guard). This local smoke
    check exists to catch the two failures that waste a remote CI cycle:
      1. Compile errors in changed projects (incremental build)
      2. Docs-only pushes (skipped entirely)

    Behavior:
      - Push contains ONLY docs/config (.md, docs/**, .devin/**, .github/**) -> PASS immediately
      - Changes under 1_Shared/** -> build whole solution (Domain ripples everywhere)
      - Other changes -> build only the csproj(s) containing changed files
      - Schema/domain files touched (Domain.cs, DbContext, EF configs, migrations)
        -> AUTO targeted tests incl. SharedSchemaParityTests (no opt-in needed).
        Rationale: shared-SQLite-schema drift only fails cross-context
        ('no column named PaidByComboId' — CI 48812262799).
      - Env SMOKE_TESTS=1 -> additionally `dotnet test` the matching test project
        (use when touching risky code: auth, accounting)

    Full suite stays on GitHub CI. If CI goes red: `gh run view --log-failed`,
    reproduce locally with scripts/ci-full.ps1 -SkipE2E, fix, push.
.EXAMPLE
    .\scripts\ci-smoke.ps1                       # normal smoke
    $env:SMOKE_TESTS=1; .\scripts\ci-smoke.ps1   # smoke + targeted tests
#>

[CmdletBinding()]
param(
    [string]$BaseRef = "origin/main"
)

$ErrorActionPreference = "Stop"
$rootDir = Split-Path -Parent $PSScriptRoot
Set-Location $rootDir
$startTime = Get-Date

# -- 1. Collect changed files vs merge-base ---------------------------------
$changed = git diff --name-only "$BaseRef...HEAD" 2>$null
if ($LASTEXITCODE -ne 0 -or -not $changed) {
    # fallback: unpushed commits
    $changed = git diff --name-only "@{u}..HEAD" 2>$null
}
if (-not $changed) {
    Write-Host "[SMOKE] No changed files detected - PASS" -ForegroundColor Green
    exit 0
}
$files = @($changed | ForEach-Object { $_.Trim() } | Where-Object { $_ })
Write-Host "[SMOKE] $($files.Count) changed file(s) vs $BaseRef"

# -- 2. Docs-only fast path --------------------------------------------------
$codeFiles = @($files | Where-Object {
    $_ -notmatch '\.md$' -and
    $_ -notmatch '^docs/' -and
    $_ -notmatch '^\.devin/' -and
    $_ -notmatch '^\.github/' -and
    $_ -notmatch '^\.gitignore$' -and
    $_ -notmatch '^\.gitattributes$'
})
if ($codeFiles.Count -eq 0) {
    Write-Host "[SMOKE] Docs/config-only push - PASS (no build needed)" -ForegroundColor Green
    exit 0
}
Write-Host "[SMOKE] Code files touched: $($codeFiles.Count)"

# -- 3. Map changed files -> projects ----------------------------------------
$projects = [ordered]@{}
$buildAll = $false
foreach ($f in $codeFiles) {
    switch -Regex ($f) {
        '^1_Shared/'          { $buildAll = $true; break }
        '^2_Gateway/'         { $projects['2_Gateway/VanAn.Gateway.csproj'] = $true; break }
        '^3_CoreHub/'         { $projects['3_CoreHub/VanAn.CoreHub.csproj'] = $true; break }
        '^5_WebApps/ShopERP/'   { $projects['5_WebApps/ShopERP/VanAn.ShopERP.csproj'] = $true; break }
        '^5_WebApps/KhachLink/' { $projects['5_WebApps/KhachLink/VanAn.KhachLink.csproj'] = $true; break }
        '^5_WebApps/GuardApp/'  { $projects['5_WebApps/GuardApp/VanAn.GuardApp.csproj'] = $true; break }
        '^5_WebApps/'         { $projects['VanAn.sln'] = $true; break }
        '^VanAn\.Accounting/' { $projects['VanAn.Accounting/VanAn.Accounting.csproj'] = $true; break }
        '^8_Metering/'        { $projects['8_Metering/VanAn.Metering.csproj'] = $true; break }
        '^6_Tests/'           { $projects['6_Tests'] = $true; break }
        '^4_VanAnPlatform/'   { $projects['VanAn.sln'] = $true; break }
        default               { }  # root scripts, dockerfiles, etc. - no build impact
    }
}

$targets = @()
if ($buildAll -or $projects.Contains('VanAn.sln')) {
    $targets = @('VanAn.sln')
    Write-Host "[SMOKE] Shared/platform code changed -> full solution build" -ForegroundColor Yellow
} else {
    $targets = @($projects.Keys | Where-Object { $_ -ne '6_Tests' })
}

# -- 4. Build changed projects (incremental) ---------------------------------
$failed = $false
foreach ($t in $targets) {
    Write-Host "[SMOKE] dotnet build $t" -ForegroundColor Cyan
    dotnet build $t --no-restore --verbosity minimal 2>&1 | ForEach-Object {
        if ($_ -match 'error|Error|Build succeeded') { Write-Host "   $_" -ForegroundColor Gray }
    }
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

if ($targets.Count -eq 0) {
    Write-Host "[SMOKE] No buildable project affected - skipping build" -ForegroundColor Yellow
}

# -- 5. Targeted tests --------------------------------------------------------
# Auto-escalate (no opt-in) when schema/domain files changed: Domain entities,
# EF configurations, DbContext, migrations, model snapshots.
$schemaTouched = [bool]($codeFiles | Where-Object {
    $_ -match '^1_Shared/Domain' -or
    $_ -match 'DbContext[^/]*\.cs$' -or
    $_ -match '/Migrations/' -or
    $_ -match 'Infrastructure/Configurations/' -or
    $_ -match 'ModelSnapshot'
})
$runTests = ($env:SMOKE_TESTS -eq '1') -or $schemaTouched

if ($runTests -and -not $failed) {
    if ($schemaTouched) {
        Write-Host "[SMOKE] Domain/schema files touched -> auto targeted tests" -ForegroundColor Yellow
    }
    $testTargets = @()
    if ($codeFiles | Where-Object { $_ -match '^(1_Shared|3_CoreHub|2_Gateway)/' }) {
        $testTargets += '6_Tests/VanAn.Core.Tests/VanAn.Core.Tests.csproj'
    }
    if ($codeFiles | Where-Object { $_ -match '^5_WebApps/ShopERP/' }) {
        $testTargets += '6_Tests/VanAn.ShopERP.Tests/VanAn.ShopERP.Tests.csproj'
    }
    # KhachLink: component tests live in ShopERP.Tests (Components/KhachLink/*),
    # service/unit tests in Core.Tests — map to both (T1 coverage, 2026-12-13)
    if ($codeFiles | Where-Object { $_ -match '^5_WebApps/KhachLink/' }) {
        $testTargets += '6_Tests/VanAn.ShopERP.Tests/VanAn.ShopERP.Tests.csproj'
        $testTargets += '6_Tests/VanAn.Core.Tests/VanAn.Core.Tests.csproj'
    }
    if ($codeFiles | Where-Object { $_ -match '^5_WebApps/GuardApp/' }) {
        $testTargets += '6_Tests/VanAn.GuardApp.Tests/VanAn.GuardApp.Tests.csproj'
    }
    foreach ($t in ($testTargets | Select-Object -Unique)) {
        if (Test-Path $t) {
            Write-Host "[SMOKE] dotnet test $t" -ForegroundColor Cyan
            dotnet test $t --verbosity minimal 2>&1 | ForEach-Object {
                if ($_ -match 'Passed!|Failed!|error') { Write-Host "   $_" -ForegroundColor Gray }
            }
            if ($LASTEXITCODE -ne 0) { $failed = $true }
        }
    }
    # Cross-context parity guard: cheap model inspection (<10s after build),
    # catches shared-SQLite-schema drift — run filtered, NOT the whole
    # integration suite (Testcontainers stays on CI).
    if ($schemaTouched) {
        $parity = '6_Tests/VanAn.Integration.Tests/VanAn.Integration.Tests.csproj'
        if (Test-Path $parity) {
            Write-Host "[SMOKE] dotnet test $parity --filter SharedSchemaParityTests" -ForegroundColor Cyan
            dotnet test $parity --filter "FullyQualifiedName~SharedSchemaParityTests" --verbosity minimal 2>&1 | ForEach-Object {
                if ($_ -match 'Passed!|Failed!|error') { Write-Host "   $_" -ForegroundColor Gray }
            }
            if ($LASTEXITCODE -ne 0) { $failed = $true }
        }
    }
}

# -- 6. Verdict --------------------------------------------------------------
$elapsed = [int]((Get-Date) - $startTime).TotalSeconds
if ($failed) {
    Write-Host "`n========================================" -ForegroundColor Red
    Write-Host " SMOKE FAILED (${elapsed}s) - fix before push" -ForegroundColor Red
    Write-Host " Full pipeline: scripts/ci-full.ps1 -SkipE2E" -ForegroundColor Red
    Write-Host "========================================" -ForegroundColor Red
    exit 1
}
Write-Host "`n========================================" -ForegroundColor Green
Write-Host " SMOKE PASSED (${elapsed}s)" -ForegroundColor Green
Write-Host " Full tests run on GitHub CI after push." -ForegroundColor Green
Write-Host "========================================" -ForegroundColor Green
exit 0
