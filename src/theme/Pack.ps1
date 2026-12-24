$ErrorActionPreference='Stop'
$src=Split-Path $PSScriptRoot -Parent
$dir=New-Item -ItemType Directory -Force -Path (Join-Path (Split-Path $src -Parent) 'tmp\theme')
$csc=(Get-ChildItem -Path 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1).FullName
$wpf=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
Push-Location -LiteralPath $dir.FullName
try {
 & $csc /nologo /codepage:65001 /langversion:latest /target:exe /platform:x64 /optimize+ /out:ThemeCompiler.exe "/r:$wpf\WindowsBase.dll" "/r:$wpf\PresentationCore.dll" "$src\EeveeArt.cs" "$src\Evolutions.cs" "$src\SkinCatalog.cs" "$PSScriptRoot\Pack.cs"
 if($LASTEXITCODE){throw "Theme compilation failed"}
 & .\ThemeCompiler.exe
 if($LASTEXITCODE){throw "Theme rendering failed"}
}finally{Pop-Location}
