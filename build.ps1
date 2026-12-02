$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw '.NET Framework C# compiler was not found.'
}

$output = Join-Path $PSScriptRoot 'dist'
[void] [IO.Directory]::CreateDirectory($output)
$exe = Join-Path $output 'ImagePixelResizer.exe'

& $compiler /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /warnaserror+ `
    "/out:$exe" /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    (Join-Path $PSScriptRoot 'ImageResize.cs') (Join-Path $PSScriptRoot 'AssemblyInfo.cs')
if ($LASTEXITCODE -ne 0) {
    throw "Compiler exited with code $LASTEXITCODE."
}

Write-Output $exe
