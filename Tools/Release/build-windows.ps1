param(
    [Parameter(Mandatory)][ValidateSet('Windows_x64', 'Windows_arm64')][string]$Platform,
    [Parameter(Mandatory)][string]$Game,
    [Parameter(Mandatory)][string]$Version,
    [ValidateSet('All', 'Prepare', 'Build')][string]$Phase = 'All'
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
$component = if ($Platform -eq 'Windows_arm64') { 'ARM64' } else { 'x86.x64' }
$visualStudio = & $vswhere -latest -products '*' -requires "Microsoft.VisualStudio.Component.VC.Tools.$component" -property installationPath
if (-not $visualStudio) {
    throw "Visual Studio C++ $component tools are required."
}

$install = Join-Path $env:RUNNER_TEMP 'pal3-unity'
$base = "https://download.unity3d.com/download_unity/$revision"
$installers = @(
    "$base/Windows64EditorInstaller/UnitySetup64-$unityVersion.exe",
    "$base/TargetSupportInstaller/UnitySetup-Windows-IL2CPP-Support-for-Editor-$unityVersion.exe"
)
$installerDirectory = Join-Path $env:RUNNER_TEMP 'pal3-unity-installers'

function Test-UnityInstaller {
    param([string]$Path)

    if (-not (Test-Path $Path -PathType Leaf)) {
        return $false
    }
    $signature = Get-AuthenticodeSignature $Path
    return $signature.Status -eq 'Valid' -and $signature.SignerCertificate.Subject -match 'CN=Unity Technologies'
}

function Write-Metric {
    param([string]$Name, [string]$Value)

    if ($env:GITHUB_OUTPUT) {
        "$Name=$Value" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    }
}

if ($Phase -ne 'Build') {
    $preparation = [System.Diagnostics.Stopwatch]::StartNew()
    New-Item -ItemType Directory -Force $installerDirectory | Out-Null
    foreach ($url in $installers) {
        $installer = Join-Path $installerDirectory (Split-Path $url -Leaf)
        if (-not (Test-UnityInstaller $installer)) {
            Remove-Item $installer -Force -ErrorAction SilentlyContinue
            $temporary = "$installer.download"
            try {
                Write-Host "Downloading $(Split-Path $installer -Leaf)"
                Invoke-WebRequest -Uri $url -OutFile $temporary
                if (-not (Test-UnityInstaller $temporary)) {
                    throw "Untrusted Unity installer: $temporary"
                }
                Move-Item $temporary $installer -Force
            } finally {
                Remove-Item $temporary -Force -ErrorAction SilentlyContinue
            }
        }
    }
    $preparation.Stop()
    Write-Metric 'preparation_seconds' ($preparation.Elapsed.TotalSeconds.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture))
    $installerBytes = (Get-ChildItem $installerDirectory -File | Measure-Object -Property Length -Sum).Sum
    Write-Metric 'installer_bytes' ([string]$installerBytes)
    if ($Phase -eq 'Prepare') {
        exit 0
    }
}

$installation = [System.Diagnostics.Stopwatch]::StartNew()
try {
    foreach ($url in $installers) {
        $installer = Join-Path $installerDirectory (Split-Path $url -Leaf)
        if (-not (Test-UnityInstaller $installer)) {
            throw "Missing or untrusted Unity installer: $installer"
        }
        Write-Host "Installing $(Split-Path $installer -Leaf)"
        $exitCode = Invoke-Process $installer @('/S', "/D=$install")
        Remove-Item $installer -Force
        if ($exitCode -ne 0) {
            throw "Unity installer exited with $exitCode."
        }
    }
} finally {
    # The optional remote cache is saved before installation. Release disk space before IL2CPP.
    Remove-Item $installerDirectory -Recurse -Force -ErrorAction SilentlyContinue
    $installation.Stop()
    Write-Metric 'installation_seconds' ($installation.Elapsed.TotalSeconds.ToString('F1', [System.Globalization.CultureInfo]::InvariantCulture))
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
    Write-Host "Building $Game $Version for $Platform"

    $log = Join-Path $env:RUNNER_TEMP 'pal3-unity-build.log'
    $output = Join-Path $PWD "build/StandaloneWindows64/$Game.exe"
    $exitCode = Invoke-Process $unity @(
        '-batchmode', '-nographics', '-noaudio', '-quit', '-projectPath', $PWD.Path,
        '-buildTarget', 'StandaloneWindows64', '-executeMethod', 'Editor.ContinuousReleaseBuild.Build',
        '-customBuildName', $Game, '-customBuildPath', $output, '-pal3ReleasePlatform', $Platform,
        '-pal3ReleaseVersion', $Version, '-logFile', $log
    )
    if (Test-Path $log) {
        Get-Content $log -Tail 200
    }
    if ($exitCode -ne 0) {
        throw "$Platform build exited with $exitCode."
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
