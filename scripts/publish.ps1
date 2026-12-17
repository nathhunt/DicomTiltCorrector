<#
.SYNOPSIS
    Publishes DicomTiltCorrector.exe (the app) and DicomTiltCorrectorCli.exe (the command-line tool) into
    one folder, self-contained for 64-bit Windows (no .NET install needed).

.DESCRIPTION
    Same as Visual Studio's Publish > Deploy on DicomTiltCorrector.App. Copy the WHOLE folder to where
    it will be run from (a local folder or a network share). DicomTiltCorrector.settings.json, the
    shared settings, is kept beside the exes: it is not published, so redeploying keeps it.

.EXAMPLE
    .\scripts\publish.ps1
    .\scripts\publish.ps1 -DeployDir \\server\Tools\DicomTiltCorrector
#>
param(
    # Default: Deploy\DicomTiltCorrector at the repository root.
    [string] $DeployDir
)

$project = Join-Path $PSScriptRoot '..\src\DicomTiltCorrector.App\DicomTiltCorrector.App.csproj'
$arguments = @('publish', $project, '-p:PublishProfile=Deploy')
# No trailing backslash: Windows PowerShell would let it escape the closing quote of a path with spaces.
if ($DeployDir) { $arguments += "-p:PublishDir=$($DeployDir.TrimEnd('\'))" }
& dotnet @arguments
exit $LASTEXITCODE
