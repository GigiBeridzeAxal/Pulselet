param([switch]$Test, [switch]$Live)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^(\S+) \[(.*)\]$') { throw 'Install the .NET SDK to build Pulselet.' }
$csc = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"

# A small multi-size icon, with the same three levels as the widget mark.
Add-Type -AssemblyName System.Drawing
$icon = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($icon)
$sizes = @(16,24,32,48,64,128)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$images = @()
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $img = [System.Drawing.Bitmap]::new($s,$s)
    $g = [System.Drawing.Graphics]::FromImage($img)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($s/64,$s/64)
    $brush = [System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#171920'))
    $g.FillEllipse($brush,0,0,64,64)
    foreach ($line in @(@(15,23,'#FF9977'),@(32,12,'#79B8FF'),@(49,20,'#65E1C2'))) {
        $pen = [System.Drawing.Pen]::new([System.Drawing.ColorTranslator]::FromHtml($line[2]),8)
        $pen.StartCap = 'Round'
        $pen.EndCap = 'Round'
        $g.DrawLine($pen,[int]$line[0],[int]$line[1],[int]$line[0],[int](64 - $line[1]))
        $pen.Dispose()
    }
    $brush.Dispose()
    $g.Dispose()
    $buffer = [System.IO.MemoryStream]::new()
    $img.Save($buffer,[System.Drawing.Imaging.ImageFormat]::Png)
    $img.Dispose()
    $data = $buffer.ToArray()
    $buffer.Dispose()
    $writer.Write([byte]$s)
    $writer.Write([byte]$s)
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([int]$data.Length)
    $writer.Write([int]$offset)
    $offset += $data.Length
    $images += ,$data
}
foreach ($data in $images) { $writer.Write([byte[]]$data) }
[System.IO.File]::WriteAllBytes("$PSScriptRoot\assets\Pulselet.ico",$icon.ToArray())
$writer.Dispose()
$icon.Dispose()

$compiler = @('/nologo','/noconfig','/nostdlib+','/langversion:latest','/optimize+','/deterministic+','/platform:x64','/utf8output','/codepage:65001','/win32manifest:src\app.manifest','/win32icon:assets\Pulselet.ico')
foreach ($lib in @('mscorlib','System','System.Core','System.Net.Http','System.IO.Compression','System.Web.Extensions','System.Xml','System.Xaml','System.Windows.Forms','System.Drawing','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework')) {
    $compiler += "/r:$framework\$lib.dll"
}
foreach ($svg in Get-ChildItem -Path 'assets\*.svg') { $compiler += "/resource:$($svg.FullName),$($svg.Name)" }
$compiler += '/resource:assets\Theme.wav,Theme.wav'
foreach ($xaml in Get-ChildItem -Path 'src\*.xaml') { $compiler += "/resource:$($xaml.FullName),$($xaml.Name)" }
if ($Test -or $Live) {
    $compiler += @('/target:exe','/main:Pulselet.Checks','/out:tests\Checks.exe','tests\Checks.cs')
} else {
    $compiler += @('/target:winexe','/main:Pulselet.Program','/out:Pulselet.exe')
}
$compiler += (Get-ChildItem -Path 'src\*.cs').FullName
& dotnet $csc @compiler
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
if ($Test -or $Live) {
    & .\tests\Checks.exe $(if ($Live) {'live'} else {'offline'})
    if ($LASTEXITCODE -ne 0) { throw 'Verification failed.' }
} else {
    Get-Item -LiteralPath .\Pulselet.exe | Select-Object FullName, Length
}
