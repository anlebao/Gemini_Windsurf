#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Test-discipline fast checks (T1 + D2 from .devin/rules/test-ci-discipline.md).
.DESCRIPTION
    Cheap (<2s) checks — no build, regex only. Called by:
      - .git/hooks/pre-commit  (blocks bad commits locally)
      - .github/workflows/ci.yml guard-check job  (blocks bad pushes on CI)
      - guard-check.ps1        (full local pipeline)

    T1: every test project under 6_Tests/ listed in VanAn.sln must appear in a
        workflow triggered on push/PR/schedule, OR be deliberately excluded in
        .devin/test-ci-exclusions.txt.
    D2: no drive-letter path literals (@"C:\...) or Debugger.Break in test .cs
        files — they die on Linux CI / other clones.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# --- T1: test-suite CI coverage --------------------------------------------
$slnContent = Get-Content VanAn.sln -Raw
$testProjects = [regex]::Matches($slnContent, '6_Tests\\[^\\]+\\([^\\]+\.csproj)') |
    ForEach-Object { $_.Groups[1].Value -replace '\.csproj$','' } | Sort-Object -Unique

$ciContent = (Get-ChildItem '.github/workflows' -Filter *.yml | Where-Object {
    $c = Get-Content $_.FullName -Raw
    $c -match '(?m)^on:\s*\[[^\]]*(push|pull_request)' -or
    $c -match '(?m)^on:\s*(push|pull_request|merge_group)\b' -or
    $c -match '(?m)^\s{2,}(push|pull_request|merge_group|workflow_run|schedule):'
} | ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"

$exclusions = @()
if (Test-Path '.devin/test-ci-exclusions.txt') {
    $exclusions = Get-Content '.devin/test-ci-exclusions.txt' |
        ForEach-Object { ($_ -split '#')[0].Trim() } | Where-Object { $_ }
}

$uncovered = @($testProjects | Where-Object {
    $ciContent -notmatch [regex]::Escape($_) -and $exclusions -notcontains $_
})

if ($uncovered) {
    Write-Host "[FAIL] TEST SUITES WITHOUT CI COVERAGE (rule T1):" -ForegroundColor Red
    $uncovered | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
    Write-Host "FIX: add 'dotnet test 6_Tests/<proj>/' to a push-triggered workflow," -ForegroundColor Cyan
    Write-Host "     or '<proj> # reason' to .devin/test-ci-exclusions.txt" -ForegroundColor Cyan
    exit 1
}

# --- D2: debug leftovers in test files --------------------------------------
$debugLeftovers = @()
Get-ChildItem '6_Tests' -Recurse -Filter '*.cs' |
    Where-Object { $_.FullName -notmatch '\\obj\\|\\bin\\' } |
    ForEach-Object {
        $c = Get-Content $_.FullName -Raw
        if ($c -match '@?"[A-Za-z]:[\\/]') { $debugLeftovers += "$($_.FullName): hardcoded drive-letter path" }
        if ($c -match 'Debugger\.Break') { $debugLeftovers += "$($_.FullName): Debugger.Break()" }
    }

if ($debugLeftovers) {
    Write-Host "[FAIL] DEBUG LEFTOVERS IN TEST FILES (rule D2):" -ForegroundColor Red
    $debugLeftovers | ForEach-Object { Write-Host "   $_" -ForegroundColor Red }
    Write-Host "FIX: use Path.GetTempPath()/AppContext.BaseDirectory; remove Debugger.Break." -ForegroundColor Cyan
    exit 1
}

Write-Host "[OK] Test-discipline checks PASSED (T1: $($testProjects.Count) suites, D2: clean)" -ForegroundColor Green
exit 0
