<#
.SYNOPSIS
Tests the charger, builds it for the Raspberry Pi and installs it there.

.DESCRIPTION
The previous version is saved on the Raspberry Pi and restored automatically if the new one does not start.
The configuration on the Raspberry Pi is kept and copied to Deploy\local, which is never committed.

.EXAMPLE
.\Deploy\deploy.ps1 -Target pi@raspberrypi
The target is remembered in Deploy\local\target.txt, so it is only needed once.
#>
param(
    [string]$Target,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$local = Join-Path $PSScriptRoot 'local'
$targetFile = Join-Path $local 'target.txt'
$localConfig = Join-Path $local 'ChargerConfig.xml'
$work = Join-Path ([IO.Path]::GetTempPath()) ('charger-' + [Guid]::NewGuid().ToString('N'))

function Invoke-Tool([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

# .NET 10 may be installed or unpacked to the folder .dotnet10 in the user profile.
function Find-DotNet {
    $candidates = @((Join-Path $env:USERPROFILE '.dotnet10\dotnet.exe'))
    $installed = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($installed) { $candidates = @($installed.Source) + $candidates }
    foreach ($candidate in $candidates) {
        if ((Test-Path $candidate) -and ((& $candidate --list-sdks) -match '^10\.')) { return $candidate }
    }
    throw 'The .NET 10 SDK is missing. Install it with: winget install Microsoft.DotNet.SDK.10'
}

New-Item -ItemType Directory -Force $local, $work | Out-Null
try {
    if (-not $Target -and (Test-Path $targetFile)) { $Target = (Get-Content $targetFile -TotalCount 1).Trim() }
    if (-not $Target) { throw 'Please name the Raspberry Pi once: .\Deploy\deploy.ps1 -Target pi@<address>' }
    if ($Target -notmatch '^[\w.-]+@[\w.-]+$') { throw "Invalid target: $Target" }

    $dotnet = Find-DotNet
    $env:DOTNET_ROOT = Split-Path $dotnet
    $env:DOTNET_NOLOGO = '1'

    Write-Host "1/5 Connecting to $Target ..."
    Invoke-Tool 'Connection' { ssh -o ConnectTimeout=10 $Target 'true' }
    Set-Content $targetFile $Target -Encoding ASCII

    Write-Host '2/5 Saving the configuration of the Raspberry Pi ...'
    ssh $Target 'test -f /home/pi/Charger/config/ChargerConfig.xml'
    if ($LASTEXITCODE -eq 0) {
        Invoke-Tool 'Saving the configuration' { scp -q "${Target}:/home/pi/Charger/config/ChargerConfig.xml" "$work\ChargerConfig.xml" }
        Copy-Item "$work\ChargerConfig.xml" $localConfig -Force
        Write-Host "    $localConfig (contains passwords, is not committed)"
    }
    elseif ($LASTEXITCODE -ne 1) { throw 'The configuration could not be checked.' }

    if ($SkipTests) { Write-Host '3/5 Tests skipped.' }
    else {
        Write-Host '3/5 Testing ...'
        Invoke-Tool 'Test' { & $dotnet test "$root\Solution\Charger.Tests\Charger.Tests.csproj" -c Release -v q }
    }

    Write-Host '4/5 Building ...'
    # The Raspberry Pi needs no .NET installation, because everything is included.
    Invoke-Tool 'Build' { & $dotnet publish "$root\Solution\Charger\Charger.csproj" -c Release -r linux-arm64 --self-contained true -o "$work\app" -v q }
    if (Test-Path "$work\app\config") { Remove-Item "$work\app\config" -Recurse -Force }
    New-Item -ItemType Directory "$work\upload" | Out-Null
    Invoke-Tool 'Packing' { & "$env:SystemRoot\System32\tar.exe" -czf "$work\upload\charger.tar.gz" -C "$work\app" . }
    foreach ($file in 'install.sh', 'charger.service') {
        $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)).Replace("`r`n", "`n")
        [IO.File]::WriteAllText("$work\upload\$file", $text)
    }
    if (Test-Path $localConfig) { Copy-Item $localConfig "$work\upload\ChargerConfig.xml" }

    Write-Host '5/5 Installing ...'
    $remote = '/home/pi/charger-upload'
    Invoke-Tool 'Preparing' { ssh $Target "sudo rm -rf $remote && mkdir -m 700 $remote" }
    try {
        $files = (Get-ChildItem "$work\upload").FullName
        Invoke-Tool 'Upload' { scp -q $files "${Target}:$remote/" }
        Invoke-Tool 'Installation' { ssh $Target "bash $remote/install.sh" }
    }
    finally {
        # The upload contains the configuration with passwords.
        ssh $Target "sudo rm -rf $remote"
    }
    $version = [Reflection.AssemblyName]::GetAssemblyName("$work\app\Charger.dll").Version.ToString(3)
    Write-Host "Version $version is installed." -ForegroundColor Green
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
