# CI 테스트 한 조각: 한 테스트 프로젝트·한 대상 프레임워크(·선택 필터)를 돌리고 결과를 남긴다. release.yml의 test job이 부른다.
# - 실패한 테스트는 ::error annotation으로 표시한다.
# - 느린 테스트·클래스 상위 목록을 job 요약(GITHUB_STEP_SUMMARY)에 쓴다(조각 나누기·느린 테스트 찾기용).
# - 실패가 몇 개(-RetryMax 이하)뿐이면 그 테스트만 한 번 더 돌린다. 다시 돌려 통과하면 ::warning으로 이름을 남기고 성공 처리한다
#   (벽시계·타임아웃 테스트가 러너 부하로 간헐 실패할 때 전체 재실행 대신). 두 번째도 실패하면 실패.
# PowerShell 7(pwsh)용.
param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$Framework,
    [string]$Filter,
    [string]$Name = "$Framework",
    [int]$RetryMax = 5
)
$ErrorActionPreference = 'Stop'
$results = Join-Path ($env:RUNNER_TEMP ?? [IO.Path]::GetTempPath()) "tr-$Name"
New-Item -ItemType Directory -Force $results | Out-Null

function Invoke-Test([string]$filter, [string]$log, [switch]$NoBuild) {
    $a = @('test', $Project, '-c', 'Release', '-f', $Framework, '-nologo', '--logger', "trx;LogFileName=$log", '--results-directory', $results)
    if ($filter) { $a += @('--filter', $filter) }
    if ($NoBuild) { $a += '--no-build' }
    Write-Host "dotnet $($a -join ' ')"
    & dotnet @a | Out-Host
    return $LASTEXITCODE
}

# trx -> 결과 행 (이름, 클래스, 결과, 초, 메시지)
function Read-Trx([string]$path) {
    if (-not (Test-Path $path)) { return @() }
    [xml]$x = Get-Content $path -Raw
    $defs = @{}
    foreach ($d in $x.TestRun.TestDefinitions.UnitTest) { $defs[$d.id] = $d.TestMethod.className }
    foreach ($r in $x.TestRun.Results.UnitTestResult) {
        $cls = $defs[$r.testId]
        $test = [string]$r.testName
        $method = ($test -replace '\(.*$', '')
        if ($cls -and -not $method.StartsWith("$cls.")) { $method = "$cls.$method" }
        $sec = 0.0
        if ($r.duration) { $sec = [TimeSpan]::Parse($r.duration).TotalSeconds }
        [pscustomobject]@{ Test = $test; Fqn = $method; Class = $cls; Outcome = $r.outcome; Seconds = $sec
            Message = ([string]$r.Output.ErrorInfo.Message) -replace '[\r\n]+', ' ' }
    }
}

function Write-Summary($rows, [string]$wall) {
    # 로그에도 남긴다(요약 화면 없이 API로 로그만 볼 때)
    Write-Host "::group::느린 테스트·클래스 ($Name, 걸린 시간 $wall)"
    foreach ($r in $rows | Sort-Object Seconds -Descending | Select-Object -First 30) { Write-Host ('  {0,7:N1}s  {1}' -f $r.Seconds, $r.Test) }
    foreach ($g in $rows | Group-Object Class | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Count = $_.Count; Sum = ($_.Group | Measure-Object Seconds -Sum).Sum } } | Sort-Object Sum -Descending | Select-Object -First 30) {
        Write-Host ('  {0,7:N1}s  {1,4}개  {2}' -f $g.Sum, $g.Count, $g.Name)
    }
    Write-Host "::endgroup::"
    if (-not $env:GITHUB_STEP_SUMMARY) { return }
    $sb = [Text.StringBuilder]::new()
    $pass = @($rows | Where-Object Outcome -eq 'Passed').Count
    $fail = @($rows | Where-Object Outcome -eq 'Failed').Count
    $skip = @($rows | Where-Object { $_.Outcome -notin 'Passed', 'Failed' }).Count
    [void]$sb.AppendLine("### 테스트 $Name — 통과 $pass, 실패 $fail, 건너뜀 $skip, 걸린 시간 $wall")
    [void]$sb.AppendLine("<details><summary>느린 테스트 상위 20</summary>`n`n| 초 | 테스트 |`n|---:|---|")
    foreach ($r in $rows | Sort-Object Seconds -Descending | Select-Object -First 20) { [void]$sb.AppendLine(('| {0:N1} | {1} |' -f $r.Seconds, ($r.Test -replace '\|', '/'))) }
    [void]$sb.AppendLine("`n</details>`n<details><summary>클래스별 합계 상위 20 (병렬 실행이라 합은 걸린 시간보다 큼)</summary>`n`n| 초 | 개수 | 클래스 |`n|---:|---:|---|")
    foreach ($g in $rows | Group-Object Class | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Count = $_.Count; Sum = ($_.Group | Measure-Object Seconds -Sum).Sum } } | Sort-Object Sum -Descending | Select-Object -First 20) {
        [void]$sb.AppendLine(('| {0:N1} | {1} | {2} |' -f $g.Sum, $g.Count, $g.Name))
    }
    [void]$sb.AppendLine("`n</details>`n")
    Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $sb.ToString() -Encoding utf8
}

$sw = [Diagnostics.Stopwatch]::StartNew()
$code = Invoke-Test $Filter 'run1.trx'
$rows = @(Read-Trx (Join-Path $results 'run1.trx'))
Write-Summary $rows $sw.Elapsed.ToString('m\:ss')
if ($code -eq 0) { exit 0 }

$failed = @($rows | Where-Object Outcome -eq 'Failed')
foreach ($r in $failed | Select-Object -First 20) {
    $m = $r.Message; if ($m.Length -gt 400) { $m = $m.Substring(0, 400) }
    Write-Host "::error title=테스트 실패 ($Name)::$($r.Test) — $m"
}
if ($failed.Count -eq 0) { Write-Host "::error title=테스트 ($Name)::dotnet test 실패(exit $code), 실패한 테스트 결과 없음(빌드 실패?)"; exit 1 }
$names = @($failed.Fqn | Sort-Object -Unique)
if ($names.Count -gt $RetryMax) { Write-Host "실패 $($names.Count)개 > ${RetryMax}: 다시 돌리지 않음"; exit 1 }

Write-Host "실패한 $($names.Count)개만 한 번 더 돌립니다: $($names -join ', ')"
$retryFilter = ($names | ForEach-Object { "FullyQualifiedName=$_" }) -join '|'
$code2 = Invoke-Test $retryFilter 'run2.trx' -NoBuild
if ($code2 -ne 0) { Write-Host "::error title=테스트 ($Name)::다시 돌려도 실패: $($names -join ', ')"; exit 1 }
Write-Host "::warning title=간헐 실패 ($Name)::처음엔 실패했다가 다시 돌려 통과: $($names -join ', ')"
if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value "> ⚠️ $Name 간헐 실패(재시도로 통과): $($names -join ', ')`n" -Encoding utf8 }
exit 0
