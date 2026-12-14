<#
.SYNOPSIS
    Chooses the Atlas build whose in-process Data Refresh tests run: the one asked for, or the build of the last successful
    deployment of the environment under test.

.DESCRIPTION
    With AtlasBuildId 'latest' (a manual or scheduled run), takes the build of the last successful deployment of
    ReleaseEnvironmentId by the release definition ReleaseDefinitionId: Atlas is deployed only by that release, so it is
    the build running on the environment under test. Otherwise (the release that deploys a build passes its id), takes
    AtlasBuildId as it is.

    Sets the job variable AtlasBuildId. Uses the job's OAuth token ($env:SYSTEM_ACCESSTOKEN), whose identity needs
    View releases on the release definition.
#>
param(
    # A build id, or 'latest'.
    [Parameter(Mandatory)] [string] $AtlasBuildId,
    # The Atlas build pipeline: the release artifact taken is a build of it.
    [Parameter(Mandatory)] [int] $BuildPipelineId,
    [Parameter(Mandatory)] [int] $ReleaseDefinitionId,
    # The release stage that deploys the environment under test.
    [Parameter(Mandatory)] [int] $ReleaseEnvironmentId
)

$ErrorActionPreference = 'Stop'

if ($AtlasBuildId -ne 'latest') {
    if ($AtlasBuildId -notmatch '^\d+$') {
        throw "atlasBuildId must be a build id or 'latest', not '$AtlasBuildId'"
    }
    Write-Host "Atlas build $AtlasBuildId, as asked"
    Write-Host "##vso[task.setvariable variable=AtlasBuildId]$AtlasBuildId"
    return
}

# The Release API is served by the vsrm host of the organisation.
$collectionUri = $env:SYSTEM_TEAMFOUNDATIONCOLLECTIONURI.TrimEnd('/')
$releaseUri = $collectionUri -replace '://dev\.azure\.com/', '://vsrm.dev.azure.com/' -replace '\.visualstudio\.com', '.vsrm.visualstudio.com'
$uri = "$releaseUri/$([Uri]::EscapeDataString($env:SYSTEM_TEAMPROJECT))/_apis/release/deployments" +
    "?definitionId=$ReleaseDefinitionId&definitionEnvironmentId=$ReleaseEnvironmentId" +
    "&deploymentStatus=succeeded&queryOrder=descending&`$top=1&api-version=7.1"

try {
    $deployments = Invoke-RestMethod -Uri $uri -Headers @{ Authorization = "Bearer $env:SYSTEM_ACCESSTOKEN" }
}
catch {
    $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 'no response' }
    throw "GET $uri failed ($status): $($_.ErrorDetails.Message) $($_.Exception.Message). The pipeline's identity needs View releases on release definition $ReleaseDefinitionId."
}
if ($deployments.count -eq 0) {
    throw "Release definition $ReleaseDefinitionId has no successful deployment to environment ${ReleaseEnvironmentId}: run the pipeline with an Atlas build id."
}

$deployment = $deployments.value[0]
$build = $deployment.release.artifacts |
    Where-Object { $_.type -eq 'Build' -and $_.definitionReference.definition.id -eq "$BuildPipelineId" } |
    Select-Object -First 1
if (-not $build) {
    throw "$($deployment.release.name) has no artifact of build pipeline ${BuildPipelineId}: run the pipeline with an Atlas build id."
}

$reference = $build.definitionReference
Write-Host ("Atlas build $($reference.version.id) ($($reference.version.name), $($reference.branch.name)): the last successful " +
    "deployment to $($deployment.releaseEnvironment.name), $($deployment.release.name), completed $($deployment.completedOn)")
Write-Host "##vso[task.setvariable variable=AtlasBuildId]$($reference.version.id)"
