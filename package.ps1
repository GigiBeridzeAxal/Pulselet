param([Parameter(Mandatory=$true)][string]$Tag)
$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '^v(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$') {
    throw 'Choose a release tag like v1.3.0.'
}
$version = $Tag.Substring(1)
$base = "Pulselet-$version-windows-x64"
# Stage only the build inputs. The installed executable may be running in the project folder.
$dist = Join-Path $PSScriptRoot 'dist'
$stage = Join-Path $dist ('build-' + [guid]::NewGuid().ToString('N'))
$output = Join-Path $stage $base
New-Item -Path $stage -ItemType Directory -Force | Out-Null
New-Item -Path $output -ItemType Directory | Out-Null
New-Item -Path (Join-Path $stage 'tests') -ItemType Directory | Out-Null
Copy-Item -LiteralPath "$PSScriptRoot\src","$PSScriptRoot\assets","$PSScriptRoot\build.ps1" -Destination $stage -Recurse
Copy-Item -LiteralPath "$PSScriptRoot\tests\Checks.cs" -Destination "$stage\tests"
$file = Join-Path $stage 'src\Program.cs'
$source = [IO.File]::ReadAllText($file) -replace 'AssemblyVersion\("[0-9.]+"\)', "AssemblyVersion(`"$version.0`")"
[IO.File]::WriteAllText($file,$source,[Text.UTF8Encoding]::new($false))
Push-Location $stage
try {
    & .\build.ps1 -Test
    & .\build.ps1
    $actual = [Reflection.AssemblyName]::GetAssemblyName("$stage\Pulselet.exe").Version
    if ($actual.ToString(3) -ne $version) {throw 'The executable version differs from the tag.'}
    Copy-Item -LiteralPath '.\Pulselet.exe','.\assets\LICENSE-lobe-icons.txt' -Destination $output
    @"
Pulselet for Windows x64 / $version

Extract the folder and run Pulselet.exe. This build is unsigned.
Hold Ctrl near the top center of your screen to see usage. Release to collapse.
If the strip is hidden, sign in to a supported CLI and select Recheck subscriptions
from the tray menu. Use Check for updates in the options or tray menu.

To start with Windows, press Win+R, enter shell:startup and put a shortcut to
Pulselet.exe in that folder. Remove the shortcut to disable startup.

Setup, privacy, source and release notes
https://github.com/GigiBeridzeAxal/Pulselet

Provider icons by LobeHub. See LICENSE-lobe-icons.txt.
"@ | Set-Content -LiteralPath "$output\Readme.txt" -Encoding ASCII
    $archive = Join-Path $dist "$base.zip"
    Compress-Archive -LiteralPath $output -DestinationPath $archive -Force
    $checksum = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$checksum  $base.zip" | Set-Content -LiteralPath "$dist\SHA256SUMS.txt" -Encoding ASCII
    Write-Output "Ready $archive"
} finally {
    Pop-Location
}
