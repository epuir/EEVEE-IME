param([switch]$Bench,[switch]$Check)
$ErrorActionPreference='Stop'
if($Bench -and $Check){throw 'Use one test mode at a time.'}
$dir = Join-Path (Split-Path $PSScriptRoot -Parent) 'outputs\EEVEE-IME'
if($Check -or $Bench){
 $testDir = Join-Path (Split-Path $PSScriptRoot -Parent) 'tmp\eevee-build\test'
 New-Item -Path $testDir -ItemType Directory -Force | Out-Null
 foreach($sub in @('runtime','model')){
  $targetDir=Join-Path $testDir $sub
  New-Item -Path $targetDir -ItemType Directory -Force | Out-Null
  foreach($f in Get-ChildItem -File -LiteralPath (Join-Path $dir $sub)){
   $dest=Join-Path $targetDir $f.Name
   if(!(Test-Path -LiteralPath $dest) -or (Get-FileHash -LiteralPath $dest).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash){
    Copy-Item -LiteralPath $f.FullName -Destination $dest -Force
   }
  }
 }
 $dir=$testDir
}
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = (Get-ChildItem -Path 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1).FullName
$opts = @('/nologo','/langversion:latest','/codepage:65001','/optimize+','/platform:x64','/deterministic+')
foreach($ref in @('System.dll','System.Core.dll','System.Security.dll','System.Net.Http.dll','WPF\UIAutomationClient.dll','WPF\UIAutomationTypes.dll','netstandard.dll','System.Xml.dll','System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll')) {
 $opts+="/r:$fx\$ref"
}
foreach($ref in (Get-ChildItem -LiteralPath "$dir\runtime" -Filter '*.dll' | Where-Object {$_.Name -match '^(Microsoft|System)'})) {
 $opts+="/r:$($ref.FullName)"
}
if($Bench){
 $exe="$dir\Bench.exe"
 $opts+='/target:exe'
 $opts+="$PSScriptRoot\Bench.cs"
}else{
 if($Check){
  $exe="$dir\EeveeImeCheck.exe"
  $opts+='/define:CHECK'
  $opts+='/target:exe'
 }else{
  $exe="$dir\EEVEE-IME.exe"
  $opts+='/target:winexe'
 }
 $opts+="/win32icon:$PSScriptRoot\app.ico"
 $opts+="/resource:$PSScriptRoot\Main.xaml,Main.xaml"
 $opts+="/resource:$PSScriptRoot\phrases.tsv,phrases.tsv"
 $opts+="/win32manifest:$PSScriptRoot\app.manifest"
}
$opts+="/out:$exe"
$opts+=(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Where-Object { $_.Name -ne 'Bench.cs' -and (!$Bench -or $_.Name -in @('Language.cs','Lexicon.cs')) } | ForEach-Object { $_.FullName })
& $csc @opts
if($LASTEXITCODE -ne 0){throw 'Compile error'}
Copy-Item -LiteralPath "$PSScriptRoot\App.config" -Destination "$exe.config" -Force
if(!$Bench -and !$Check -and (Test-Path -LiteralPath "$PSScriptRoot\guide.txt")){
 Copy-Item -LiteralPath "$PSScriptRoot\guide.txt" -Destination "$dir\使用说明.txt" -Force
}
Write-Output $exe
