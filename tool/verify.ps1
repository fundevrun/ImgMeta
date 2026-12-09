# 완료 게이트. 성공 시 1줄만 출력(Stop hook 출력이 에이전트 컨텍스트에 쌓이므로). 실패 시 exit 2.
# -Fast: 'Slow' 카테고리 테스트를 건너뛴다(현재 해당 테스트 없음).
param([switch]$Fast)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$out = dotnet build ImgMeta.sln -warnaserror --nologo -v q 2>&1
if ($LASTEXITCODE -ne 0) { $out | Write-Host; exit 2 }

$filter = if ($Fast) { @('--filter', 'TestCategory!=Slow') } else { @() }
$out = dotnet test ImgMeta.sln --no-build --nologo @filter 2>&1
if ($LASTEXITCODE -ne 0) { $out | Write-Host; exit 2 }

Write-Host ("verify OK" + $(if ($Fast) { ' (fast)' } else { '' }))
