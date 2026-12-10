param(
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$Version
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Invoke-Process {
    param([string]$File, [string[]]$Arguments)

    $start = [System.Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) {
        $start.ArgumentList.Add($argument)
    }
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        $process.WaitForExit()
        return $process.ExitCode
    } finally {
        $process.Dispose()
    }
}

$projectVersion = Get-Content ProjectSettings/ProjectVersion.txt -Raw
if ($projectVersion -notmatch '(?m)^m_EditorVersionWithRevision: ([0-9.]+[a-z][0-9]+) \(([0-9a-f]{12})\)') {
    throw 'Unity project version or revision is missing.'
}
$unityVersion = $Matches[1]
$revision = $Matches[2]
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.ARM64 -property installationPath
if (-not $visualStudio) {
    throw 'Visual Studio C++ ARM64 tools are required.'
}

$install = Join-Path $env:RUNNER_TEMP 'pal3-unity'
$base = "https://download.unity3d.com/download_unity/$revision"
$installers = @(
    "$base/Windows64EditorInstaller/UnitySetup64-$unityVersion.exe",
    "$base/TargetSupportInstaller/UnitySetup-Windows-IL2CPP-Support-for-Editor-$unityVersion.exe"
)
foreach ($url in $installers) {
    $installer = Join-Path $env:RUNNER_TEMP (Split-Path $url -Leaf)
    Write-Host "Installing $(Split-Path $installer -Leaf)"
    Invoke-WebRequest -Uri $url -OutFile $installer
    $signature = Get-AuthenticodeSignature $installer
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Unity Technologies') {
        throw "Untrusted Unity installer: $installer"
    }
    $exitCode = Invoke-Process $installer @('/S', "/D=$install")
    Remove-Item $installer
    if ($exitCode -ne 0) {
        throw "Unity installer exited with $exitCode."
    }
}

$unity = Join-Path $install 'Editor/Unity.exe'
$licensing = Join-Path $install 'Editor/Data/Resources/Licensing/Client/Unity.Licensing.Client.exe'
$activationPath = Join-Path $env:RUNNER_TEMP 'pal3-unity-activation'
New-Item -ItemType Directory $activationPath | Out-Null
$activated = $false
try {
    $result = & $licensing --activate-all --include-personal --username $env:UNITY_EMAIL --password $env:UNITY_PASSWORD 2>&1
    if ($LASTEXITCODE -ne 0 -or ($result -join "`n") -match 'No seat available|No license activation found') {
        throw 'Unity Personal activation failed. Check the Unity account credentials and available seats.'
    }
    $activated = $true
    Write-Host "Building $Game $Version for Windows ARM64"

    $log = Join-Path $env:RUNNER_TEMP 'pal3-unity-build.log'
    $output = Join-Path $PWD "build/StandaloneWindows64/$Game.exe"
    $exitCode = Invoke-Process $unity @(
        '-batchmode', '-nographics', '-noaudio', '-quit', '-projectPath', $PWD.Path,
        '-buildTarget', 'StandaloneWindows64', '-executeMethod', 'Editor.ContinuousReleaseBuild.Build',
        '-customBuildName', $Game, '-customBuildPath', $output, '-pal3ReleasePlatform', 'Windows_arm64',
        '-pal3ReleaseVersion', $Version, '-logFile', $log
    )
    if (Test-Path $log) {
        Get-Content $log -Tail 200
    }
    if ($exitCode -ne 0) {
        throw "Windows ARM64 build exited with $exitCode."
    }
} finally {
    if ($activated) {
        & $licensing --return-ulf | Out-Null
        $exitCode = $LASTEXITCODE
        if ($exitCode -ne 0) {
            $returnLog = Join-Path $activationPath 'return.log'
            $exitCode = Invoke-Process $unity @('-batchmode', '-nographics', '-quit', '-returnlicense',
                '-username', $env:UNITY_EMAIL, '-password', $env:UNITY_PASSWORD,
                '-projectPath', $activationPath, '-logFile', $returnLog)
        }
        if ($exitCode -ne 0) {
            Write-Warning 'Unity license return failed. Check available Unity seats before rerunning.'
        }
    }
}

# Actions' PowerShell wrapper otherwise uses the last native command's exit code.
exit 0
