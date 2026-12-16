<#
.SYNOPSIS
    Writes the results of the automated tests to a Testiny test run, for the cases the tests are linked to.

.DESCRIPTION
    A test is linked to a manual case with [TestinyCase(252)] (TestinyCaseAttribute.cs), which is in the NUnit result XML
    as the property TestinyCase. A partly covered case also has the property TestinyCoverage ("191:50": TC-191, 50 %).

    Every attempt of the test job publishes its NUnit XML (artifact test-results-<test run>-<attempt>). A test that ran in
    several attempts counts once, with the result of the latest one.

    What a case gets:
    - any of its tests failed             -> FAILED
    - all of its tests passed             -> PASSED
    - some were skipped, none failed      -> SKIPPED, but only when the case has no result yet
    - a [OneTimeSetUp] failed, so a test did not run, and no other test failed
                                          -> its status is not changed: that says nothing about the case
    - the case is covered 85 % or less    -> its status is not changed
    - none of its tests ran               -> nothing
    A case that is not in the test run is added to it. Every case gets a comment with its tests and a link to the build.

    In-process tests run an Atlas build in containers, not on the environment of the test run. Their artifact has the
    number of that build in the file in-process-atlas-build.txt, and the comment names it. A case that has only such
    tests is not added to the test run: the run may leave it out because the environment does not support it.

    Nothing is written when the test run is closed or is not of the environment under test (its title does not start with
    RunTitlePrefix). A problem with Testiny is a warning: it never fails the build.
#>
param(
    # The folder with the downloaded test-results-<test run>-<attempt> artifacts.
    [Parameter(Mandatory)] [string] $ResultsFolder,
    # The number of the Testiny test run, e.g. 29 or TR-29.
    [Parameter(Mandatory)] [string] $TestRunId,
    # How the titles of the Testiny runs of the environment under test start, e.g. DEV-Atlas-.
    [Parameter(Mandatory)] [string] $RunTitlePrefix,
    [Parameter(Mandatory)] [string] $BuildNumber,
    [Parameter(Mandatory)] [string] $BuildUrl,
    [string] $ApiUri = 'https://app.testiny.io/api/v1'
)

$ErrorActionPreference = 'Stop'

$fullCoverage = 100
# The tests set the status of a case only when they cover more of it than this, in percent: what is left out is then minor.
$commentOnlyCoverage = 85
$inProcessBuildFile = 'in-process-atlas-build.txt'
$maxTries = 3
$retryDelaySeconds = 10
$requestTimeoutSeconds = 30

# A warning on the build. Write-Warning writes only to the log of the step.
function Write-BuildWarning([string] $Message) {
    # One line: a logging command ends at the line break
    Write-Host "##vso[task.logissue type=warning]Testiny: $($Message -replace '\s+', ' ')"
}

# Calls the Testiny API. Tries again only when Testiny did not answer or answered with a server error. NoRetry is for a
# request that adds something: Testiny can have done it although its answer was lost, and a second one would add it twice.
function Invoke-Testiny([string] $Method, [string] $Path, $Body, [switch] $NoRetry) {
    $request = @{
        TimeoutSec  = $requestTimeoutSeconds
        Method      = $Method
        Uri         = "$ApiUri$Path"
        Headers     = @{ 'X-Api-Key' = $env:TESTINY_API_KEY }
        ContentType = 'application/json; charset=utf-8'
    }
    if ($null -ne $Body) {
        # -InputObject keeps a list with one item a list
        $request.Body = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Body -Depth 10))
    }

    for ($try = 1; ; $try++) {
        try {
            return Invoke-RestMethod @request
        }
        catch {
            $status = if ($_.Exception.Response) { [int] $_.Exception.Response.StatusCode } else { 0 }
            $canRetry = -not $NoRetry -and ($status -eq 0 -or $status -ge 500)
            if (-not $canRetry -or $try -eq $maxTries) {
                throw "$Method $Path failed ($status): $($_.ErrorDetails.Message) $($_.Exception.Message)"
            }
            Write-Host "$Method $Path failed ($status), trying again in $retryDelaySeconds s"
            Start-Sleep -Seconds $retryDelaySeconds
        }
    }
}

# The values of an NUnit property of a test: on the test case itself, its method or its fixture.
function Get-TestProperty($TestCase, [string] $Name) {
    $TestCase.SelectNodes("ancestor-or-self::*/properties/property[@name='$Name']") | ForEach-Object { $_.value }
}

# The result of a test. NotStarted: the [OneTimeSetUp] of its fixture or of the whole run failed, so the test did not run.
# NUnit marks only those (site Parent): a failed [SetUp] looks like a failed test, and counts as one.
function Get-TestResult($TestCase) {
    if ($TestCase.result -eq 'Failed' -and $TestCase.site -eq 'Parent') { return 'NotStarted' }
    return $TestCase.result
}

# The latest result of every linked test: name, result, case ids, coverage by case id, and the Atlas build of an in-process test.
function Get-LinkedTests {
    $attempts = @(Get-ChildItem $ResultsFolder -Directory |
        Where-Object { $_.Name -match '-\d+$' } |
        Sort-Object { [int] ($_.Name -replace '^.*-', '') })

    $tests = @{}
    foreach ($attempt in $attempts) {
        $buildFile = Join-Path $attempt.FullName $inProcessBuildFile
        $inProcessBuild = if (Test-Path $buildFile) { (Get-Content $buildFile -Raw).Trim() }

        foreach ($file in Get-ChildItem $attempt.FullName -Filter *.xml) {
            [xml] $xml = Get-Content $file.FullName -Raw -Encoding UTF8
            foreach ($testCase in $xml.SelectNodes('//test-case')) {
                $caseIds = @(Get-TestProperty $testCase 'TestinyCase' | ForEach-Object { [int] $_ } | Select-Object -Unique)
                if (-not $caseIds) { continue }

                $coverage = @{}
                foreach ($value in Get-TestProperty $testCase 'TestinyCoverage') {
                    $caseId, $percent = $value -split ':'
                    $coverage[[int] $caseId] = [int] $percent
                }
                $tests[$testCase.fullname] = @{
                    Name           = $testCase.name
                    Result         = Get-TestResult $testCase
                    CaseIds        = $caseIds
                    Coverage       = $coverage
                    InProcessBuild = $inProcessBuild
                }
            }
        }
    }
    return $tests.Values
}

# One entry per Testiny case: its tests, the status they give it and its coverage.
function Get-CaseResults($Tests) {
    foreach ($caseId in $Tests | ForEach-Object { $_.CaseIds } | Sort-Object -Unique) {
        $caseTests = @($Tests | Where-Object { $_.CaseIds -contains $caseId } | Sort-Object { $_.Name })

        $percents = @($caseTests | ForEach-Object { if ($_.Coverage.ContainsKey($caseId)) { $_.Coverage[$caseId] } else { $fullCoverage } } |
            Sort-Object -Unique)
        if ($percents.Count -gt 1) {
            Write-BuildWarning "TC-$caseId has different coverage on its tests ($($percents -join ', ')): the lowest is used"
        }

        # Inconclusive counts as failed, as in Select-TestCategories.ps1. Warning is a pass with a message.
        $failed = @($caseTests | Where-Object { $_.Result -in 'Failed', 'Inconclusive' })
        $notStarted = @($caseTests | Where-Object { $_.Result -eq 'NotStarted' })
        $skipped = @($caseTests | Where-Object { $_.Result -eq 'Skipped' })
        @{
            CaseId        = $caseId
            Tests         = $caseTests
            # UNKNOWN is not a status of Testiny: Select-NewStatus never returns it
            Status        = if ($failed) { 'FAILED' } elseif ($notStarted) { 'UNKNOWN' } elseif ($skipped) { 'SKIPPED' } else { 'PASSED' }
            Coverage      = $percents[0]
            OnlyInProcess = -not ($caseTests | Where-Object { -not $_.InProcessBuild })
        }
    }
}

# The statuses the cases have in the test run now: case id -> status. A case that is not in the run is not in the result.
function Get-StatusesInRun([int[]] $CaseIds, $Run) {
    $found = Invoke-Testiny Post '/testcase/find' @{
        filter = @{ project_id = $Run.project_id; id = @{ op = 'in'; value = $CaseIds } }
        map    = @(@{ entities = @('testcase', 'testrun'); filter = @{ testrun_id = $Run.id } })
    }
    $statuses = @{}
    foreach ($case in $found.data) {
        $status = $case.testrun_testcase_values.result_status
        if (-not $status) { throw "Testiny returned TC-$($case.id) without its status in the test run" }
        $statuses[[int] $case.id] = $status
    }
    return $statuses
}

# The status to write for a case, or nothing when its status stays as it is.
function Select-NewStatus($Case, [string] $CurrentStatus) {
    $isInRun = [bool] $CurrentStatus
    if ($Case.Coverage -le $commentOnlyCoverage -or $Case.Status -eq 'UNKNOWN') {
        # Only add the case to the run: people set its status
        if (-not $isInRun) { return 'NOTRUN' }
        return
    }
    if ($Case.Status -eq 'SKIPPED' -and $isInRun -and $CurrentStatus -ne 'NOTRUN') {
        # A skipped test says nothing about the case, so it does not replace a result
        return
    }
    return $Case.Status
}

function Format-Comment($Case) {
    $passed = @($Case.Tests | Where-Object { $_.Result -in 'Passed', 'Warning' }).Count
    # The first line tells Testiny that the text is markdown
    $lines = @('<!--markdown-->', "Automated tests: $passed of $($Case.Tests.Count) passed in [build $BuildNumber]($BuildUrl).", '')
    $lines += $Case.Tests | ForEach-Object { "- $($_.Result): ``$($_.Name)``$(if ($_.InProcessBuild) { ' (in process)' })" }

    $inProcessBuilds = @($Case.Tests | ForEach-Object { $_.InProcessBuild } | Where-Object { $_ } | Sort-Object -Unique)
    if ($inProcessBuilds) {
        $lines += '', "In process: Atlas build $($inProcessBuilds -join ', ') ran in containers, not on the environment of this test run."
    }
    if ($Case.Tests | Where-Object { $_.Result -eq 'NotStarted' }) {
        $lines += '', 'NotStarted: the one-time set-up before the test failed, so the test says nothing about this case.'
    }
    if ($Case.Coverage -le $commentOnlyCoverage) {
        $lines += '', "The tests cover about $($Case.Coverage) % of this case, so they do not change its status: check the rest by hand."
    }
    elseif ($Case.Coverage -lt $fullCoverage) {
        $lines += '', "The tests cover about $($Case.Coverage) % of this case: its status does not include the steps they leave out."
    }
    return $lines -join "`n"
}

function Publish-Results {
    # An undefined pipeline variable arrives as its own name: $(Testiny.ApiKey)
    if (-not $env:TESTINY_API_KEY -or $env:TESTINY_API_KEY.StartsWith('$(')) {
        throw 'No Testiny API key: set the secret variable Testiny.ApiKey in the variable group "Testiny"'
    }
    if ($TestRunId.Trim() -notmatch '^(TR-)?(\d+)$') {
        throw "'$TestRunId' is not a Testiny test run: give its number, e.g. 29 or TR-29"
    }
    $runId = [int] $Matches[2]

    # 1. What the tests say
    $cases = @(Get-CaseResults @(Get-LinkedTests))
    if (-not $cases) {
        Write-BuildWarning 'no test with a [TestinyCase] ran: nothing to write'
        return
    }

    # 2. The test run: open, and of the environment under test
    $run = Invoke-Testiny Get "/testrun/$runId"
    if (-not $run.title.StartsWith($RunTitlePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "TR-$runId is '$($run.title)', not a run of this environment ('$RunTitlePrefix...'): nothing written"
    }
    if ($run.is_closed) {
        throw "TR-$runId '$($run.title)' is closed: nothing written"
    }
    Write-Host "Test run TR-$runId '$($run.title)'"

    # 3. Leave out cases Testiny does not have: one wrong number must not stop the others
    $existing = Invoke-Testiny Post '/testcase/find' @{
        filter = @{ project_id = $run.project_id; is_deleted = $false; id = @{ op = 'in'; value = @($cases.CaseId) } }
    }
    $existingIds = @($existing.data | ForEach-Object { [int] $_.id })
    foreach ($case in $cases | Where-Object { $existingIds -notcontains $_.CaseId }) {
        Write-BuildWarning "TC-$($case.CaseId) does not exist: correct the [TestinyCase] of $($case.Tests[0].Name)"
    }
    $cases = @($cases | Where-Object { $existingIds -contains $_.CaseId })
    if (-not $cases) { return }

    # 4. The statuses: add the missing cases to the run and change the status of the fully covered ones
    $current = Get-StatusesInRun @($cases.CaseId) $run
    $added = @()
    $updated = @()
    $commented = @()
    foreach ($case in $cases) {
        $before = $current[$case.CaseId]
        if (-not $before -and $case.OnlyInProcess) {
            Write-Host "TC-$($case.CaseId): tests $($case.Status), in process only, not in the run: left out"
            continue
        }
        $commented += $case
        $new = Select-NewStatus $case $before
        $ids = @{ testcase_id = $case.CaseId; testrun_id = $runId }
        if ($new -and -not $before) {
            # Testiny does not add a case without assigned_to. ANY: nobody in particular
            $added += @{ ids = $ids; mapped = @{ result_status = $new; assigned_to = 'ANY' } }
        }
        elseif ($new) {
            # Only the status: the case keeps its assignee
            $updated += @{ ids = $ids; mapped = @{ result_status = $new } }
        }
        $beforeText = if ($before) { $before } else { 'not in the run' }
        $newText = if ($new) { $new } else { 'not changed' }
        Write-Host "TC-$($case.CaseId): tests $($case.Status), coverage $($case.Coverage) %, status $beforeText -> $newText"
    }
    if ($added) {
        [void] (Invoke-Testiny Post '/testrun/mapping/bulk/testcase:testrun?op=add' $added -NoRetry)
    }
    if ($updated) {
        [void] (Invoke-Testiny Post '/testrun/mapping/bulk/testcase:testrun?op=update' $updated)
    }

    # 5. A comment on every case: create the comment, then attach it to the case in this run. A comment that fails does not
    # stop the others
    $commentCount = 0
    foreach ($case in $commented) {
        try {
            $comment = Invoke-Testiny Post '/comment' @{ project_id = $run.project_id; type = 'TEXT'; text = (Format-Comment $case) } -NoRetry
            [void] (Invoke-Testiny Post '/comment/mapping/bulk/comment:testcase:testrun?op=add' @(
                @{ ids = @{ comment_id = $comment.id; testcase_id = $case.CaseId; testrun_id = $runId } }
            ) -NoRetry)
            $commentCount++
        }
        catch {
            Write-BuildWarning "no comment on TC-$($case.CaseId): $_"
        }
    }
    Write-Host "Written to Testiny: $($added.Count) case(s) added, $($updated.Count) status(es) changed, $commentCount comment(s)"
}

try {
    Publish-Results
}
catch {
    Write-BuildWarning "$_"
    Write-Host '##vso[task.complete result=SucceededWithIssues;]'
}
