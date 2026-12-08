param(
    [string]$ResultsName = ('run-' + (Get-Date -Format 'yyyyMMdd-HHmmss')),
    [string]$Filter = ''
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'ClerielEmar.Tests.csproj'
$results = Join-Path $PSScriptRoot ('TestResults/' + $ResultsName)
New-Item -ItemType Directory -Force $results | Out-Null
$env:CLERIEL_TEST_EVIDENCE = Join-Path $results 'evidence'

dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& (Join-Path $PSScriptRoot 'bin/Release/net10.0/playwright.ps1') install chromium
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$testArgs = @(
    'test', $project, '-c', 'Release', '--no-build',
    '--settings', (Join-Path $PSScriptRoot 'functional.runsettings'),
    '--results-directory', $results,
    '--logger', 'trx;LogFileName=results.trx',
    '--logger', ('nunit;LogFilePath=' + (Join-Path $results 'results.nunit.xml'))
)
if ($Filter) { $testArgs += @('--filter', $Filter) }
& dotnet @testArgs
$testExitCode = $LASTEXITCODE

# Summarize actual results; parameterized instances are not additional case IDs.
$xmlPath = Join-Path $results 'results.nunit.xml'
if (Test-Path $xmlPath) {
    [xml]$report = Get-Content -LiteralPath $xmlPath -Raw
    $instances = foreach ($test in $report.SelectNodes('//test-case')) {
        $properties = @($test.properties.property)
        $caseId = ($properties | Where-Object name -eq 'TestCaseId').value
        $feature = ($properties | Where-Object { $_.name -eq 'Category' -and $_.value -match '^F-\d+$' }).value
        [pscustomobject]@{ Case = $caseId; Feature = $feature; Result = $test.result }
    }
    $summary = foreach ($group in ($instances | Group-Object Feature)) {
        $cases = @($group.Group | Group-Object Case)
        $passedCases = @($cases | Where-Object { @($_.Group | Where-Object Result -ne 'Passed').Count -eq 0 }).Count
        $failedCases = @($cases | Where-Object { @($_.Group | Where-Object Result -eq 'Failed').Count -gt 0 }).Count
        [pscustomobject]@{
            Feature = $group.Name
            DocumentedCases = $cases.Count
            PassedCases = $passedCases
            FailedCases = $failedCases
            ExecutableInstances = $group.Count
            PassedInstances = @($group.Group | Where-Object Result -eq 'Passed').Count
            FailedInstances = @($group.Group | Where-Object Result -eq 'Failed').Count
        }
    }
    $summary | Sort-Object Feature | Export-Csv (Join-Path $results 'feature-summary.csv')
}
exit $testExitCode

