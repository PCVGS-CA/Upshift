<#
.SYNOPSIS
    Package a published Windows x64 Upshift folder as one executable.
.DESCRIPTION
    From the repository root:
      dotnet publish src/Upshift.App -c Release -p:Platform=x64 -o publish
      powershell -File build\single-exe.ps1 -PublishDir publish

    The launcher uses Windows' .NET Framework and caches the unpacked WinUI
    files under %LOCALAPPDATA%\Upshift.Portable\<archive SHA-256>. Old caches
    can be removed after closing Upshift. No installation or shortcuts.
#>
param(
    [Parameter(Mandatory)][string]$PublishDir,
    [string]$OutFile = "Upshift-Single-x64.exe"
)
$ErrorActionPreference = "Stop"
$source = (Resolve-Path -LiteralPath $PublishDir).Path
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)
if ($target.StartsWith($source.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Choose an output file outside the publish directory."
}
foreach ($file in 'Upshift.exe','Upshift.dll','Upshift.pri','Assets\Upshift.ico') {
    if (!(Test-Path -LiteralPath (Join-Path $source $file) -PathType Leaf)) { throw "Missing $file in $source" }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$temp = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temp)
try {
    $zip = Join-Path $temp 'Upshift.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($source, $zip)
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    $code = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Portable.cs') -Raw
    $launcher = Join-Path $temp 'Portable.cs'
    Set-Content -LiteralPath $launcher -Value $code.Replace('__SHA256__', $hash) -Encoding UTF8
    $icon = Join-Path $source 'Assets\Upshift.ico'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ "/win32icon:$icon" "/resource:$zip,Upshift.zip" `
        /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll `
        /reference:System.Windows.Forms.dll "/out:$target" $launcher
    if ($LASTEXITCODE -ne 0) { throw "Compiling the launcher failed." }
    Get-Item -LiteralPath $target
}
finally {
    Remove-Item -LiteralPath $temp -Recurse -Force
}
