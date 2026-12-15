<#
.SYNOPSIS
    Chooses the Atlas build whose in-process Data Refresh tests run: the one asked for, or the build of the last deployment
    of the environment under test that did not fail.

.DESCRIPTION
    AtlasBuildId is one of:
    - a build number, e.g. 20261210.1, as the Atlas build pipeline shows it;
    - a build id, e.g. 80442 (queue_e2e_tests.ps1 -AtlasBuildId);
    - 'latest' (a manual or scheduled run, or a run the release queues): the build of the last deployment of
      ReleaseEnvironmentId by the release definition ReleaseDefinitionId that succeeded, partially succeeded or is still
      in progress. Atlas is deployed only by that release, so it is the build running on the environment under test, or
      the one being deployed to it: the release queues its E2E run before its deployment ends, and a deployment whose
      task with 'Continue on error' fails ends partially succeeded. A failed deployment is skipped.

    Sets the job variables AtlasBuildId and AtlasBuildNumber. Uses the job's OAuth token ($env:SYSTEM_ACCESSTOKEN), whose
    identity needs View builds on the build pipeline and View releases on the release definition.
#>
param(
    # A build number, a build id, or 'latest'.
    [Parameter(Mandatory)] [string] $AtlasBuildId,
    # The Atlas build pipeline: the build must be one of its builds.
    [Parameter(Mandatory)] [int] $BuildPipelineId,
    [Parameter(Mandatory)] [int] $ReleaseDefinitionId,
    # The release stage that deploys the environment under test: atlasReleaseEnvironmentId of the pipeline's entry in
    # environments (test-pipeline.yml). Empty when the entry has none.
    [string] $ReleaseEnvironmentId,
    # The E2E pipeline, for the error when its entry has no release stage.
    [string] $PipelineName
)

$ErrorActionPreference = 'Stop'

$value = $AtlasBuildId.Trim()
$source = 'as asked'

# Only 'latest' needs the release stage.
if ($value -eq 'latest' -and $ReleaseEnvironmentId -notmatch '^\d+$') {
    throw ("The environments entry of '$PipelineName' in test-pipeline.yml has no atlasReleaseEnvironmentId " +
        "('$ReleaseEnvironmentId'): the id of the stage of release definition $ReleaseDefinitionId that deploys its " +
        "environment (DEV 5, UAT 11, WMDA UAT 27).")
}

$collectionUri = $env:SYSTEM_TEAMFOUNDATIONCOLLECTIONURI.TrimEnd('/')
$project = [Uri]::EscapeDataString($env:SYSTEM_TEAMPROJECT)
# The Release API is served by the vsrm host of the organisation.
$releaseUri = $collectionUri -replace '://dev\.azure\.com/', '://vsrm.dev.azure.com/' -replace '\.visualstudio\.com', '.vsrm.visualstudio.com'

function Invoke-AdoGet([string] $uri, [string] $permission) {
    try {
        return Invoke-RestMethod -Uri $uri -Headers @{ Authorization = "Bearer $env:SYSTEM_ACCESSTOKEN" }
    }
    catch {
        $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 'no response' }
        throw "GET $uri failed ($status): $($_.ErrorDetails.Message) $($_.Exception.Message). The pipeline's identity needs $permission."
    }
}

if ($value -eq 'latest') {
    $deployments = Invoke-AdoGet ("$releaseUri/$project/_apis/release/deployments" +
        "?definitionId=$ReleaseDefinitionId&definitionEnvironmentId=$ReleaseEnvironmentId" +
        "&deploymentStatus=succeeded,partiallySucceeded,inProgress&queryOrder=descending&`$top=1&api-version=7.1") "View releases on release definition $ReleaseDefinitionId"
    if ($deployments.count -eq 0) {
        throw "Release definition $ReleaseDefinitionId has no deployment to environment ${ReleaseEnvironmentId} that succeeded, partially succeeded or is in progress: run the pipeline with an Atlas build number."
    }
    $deployment = $deployments.value[0]
    $artifact = $deployment.release.artifacts |
        Where-Object { $_.type -eq 'Build' -and $_.definitionReference.definition.id -eq "$BuildPipelineId" } |
        Select-Object -First 1
    if (-not $artifact) {
        throw "$($deployment.release.name) has no artifact of build pipeline ${BuildPipelineId}: run the pipeline with an Atlas build number."
    }
    $buildId = $artifact.definitionReference.version.id
    $state = if ($deployment.deploymentStatus -eq 'inProgress') { "started $($deployment.startedOn), in progress" }
             else { "$($deployment.deploymentStatus) $($deployment.completedOn)" }
    $source = "the last deployment to $($deployment.releaseEnvironment.name), $($deployment.release.name), $state"
}
elseif ($value -match '^\d+$') {
    $buildId = $value
}
else {
    $builds = Invoke-AdoGet ("$collectionUri/$project/_apis/build/builds" +
        "?definitions=$BuildPipelineId&buildNumber=$([Uri]::EscapeDataString($value))&api-version=7.1") "View builds on build pipeline $BuildPipelineId"
    if ($builds.count -ne 1) {
        throw "Build pipeline $BuildPipelineId has $($builds.count) builds numbered '$value': give a build number (e.g. 20261210.1), a build id or 'latest'."
    }
    $buildId = $builds.value[0].id
}

$build = Invoke-AdoGet "$collectionUri/$project/_apis/build/builds/$($buildId)?api-version=7.1" "View builds on build pipeline $BuildPipelineId"
if ($build.definition.id -ne $BuildPipelineId) {
    throw "Build $buildId ($($build.buildNumber)) is a build of '$($build.definition.name)', not of build pipeline $BuildPipelineId."
}

Write-Host "Atlas build $($build.buildNumber) (id $($build.id), $($build.sourceBranch), $($build.result)): $source"
Write-Host "##vso[task.setvariable variable=AtlasBuildId]$($build.id)"
Write-Host "##vso[task.setvariable variable=AtlasBuildNumber]$($build.buildNumber)"
