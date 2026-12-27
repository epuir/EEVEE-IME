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
if(!$Bench){
 $opts+="/r:$fx\Microsoft.CSharp.dll"
 $metadata=Join-Path (Split-Path $PSScriptRoot -Parent) 'tmp\sdk\c\UnionMetadata\10.0.26100.0\Windows.winmd'
 if(!(Test-Path -LiteralPath $metadata)){
  & python "$PSScriptRoot\..\native\prepare_sdk.py" --metadata
  if($LASTEXITCODE){throw 'Windows metadata preparation failed'}
 }
 $opts+="/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.WindowsRuntime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$metadata"
 $opts+="/r:$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Management.Automation\v4.0_3.0.0.0__31bf3856ad364e35\System.Management.Automation.dll"
}
foreach($ref in @('System.dll','System.Core.dll','System.Security.dll','System.Net.Http.dll','WPF\UIAutomationClient.dll','WPF\UIAutomationTypes.dll','netstandard.dll','System.Xml.dll','System.IO.Compression.dll','System.Xaml.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll')) {
 $opts+="/r:$fx\$ref"
}
foreach($ref in (Get-ChildItem -LiteralPath "$dir\runtime" -Filter '*.dll' | Where-Object {$_.Name -match '^(Microsoft|System|Esprima\.)'})) {
 $opts+="/r:$($ref.FullName)"
}
$opts+="/resource:$PSScriptRoot\phrases.tsv,phrases.tsv"
$opts+="/resource:$PSScriptRoot\everyday.txt,everyday.txt"
$opts+="/resource:$PSScriptRoot\grammar.txt,grammar.txt"
$opts+="/resource:$PSScriptRoot\..\native\Shortcuts.inc,Shortcuts.inc"
$opts+="/resource:$PSScriptRoot\writing.txt,writing.txt"
$opts+="/resource:$PSScriptRoot\words.tsv.gz,words.tsv.gz"
$opts+="/resource:$PSScriptRoot\jieba-LICENSE.txt,jieba-LICENSE.txt"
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
 & "$PSScriptRoot\theme\Pack.ps1"
 $opts+="/win32icon:$(Split-Path $PSScriptRoot -Parent)\tmp\theme\Face.ico"
 $opts+="/resource:$PSScriptRoot\Main.xaml,Main.xaml"
 $opts+="/resource:$PSScriptRoot\Discussion.xaml,Discussion.xaml"
  $opts+="/resource:$PSScriptRoot\TerminalCenter.xaml,TerminalCenter.xaml"
  $opts+="/resource:$PSScriptRoot\TerminalDiscussion.xaml,TerminalDiscussion.xaml"
 foreach($sample in 'Rain','Light','Dust','Pixel','Dance','Snow'){
  $opts+="/resource:$PSScriptRoot\Samples\$sample.txt,Samples.$sample.txt"
 }
 $opts+="/win32manifest:$PSScriptRoot\app.manifest"
}
$opts+="/out:$exe"
$opts+=(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | Where-Object { $_.Name -ne 'Bench.cs' -and (!$Bench -or $_.Name -in @('Language.cs','Lexicon.cs','Grammar.cs','ReverseLexicon.cs','MixedPinyin.cs','PinyinSuggestions.cs')) } | ForEach-Object { $_.FullName })
& $csc @opts
if($LASTEXITCODE -ne 0){throw 'Compile error'}
Copy-Item -LiteralPath "$PSScriptRoot\App.config" -Destination "$exe.config" -Force
if(!$Bench -and !$Check -and (Test-Path -LiteralPath "$PSScriptRoot\guide.txt")){
 New-Item -ItemType Directory -Path "$dir\licenses" -Force | Out-Null
 Copy-Item -LiteralPath "$PSScriptRoot\jieba-LICENSE.txt" -Destination "$dir\licenses\jieba-LICENSE.txt" -Force
 Copy-Item -LiteralPath "$PSScriptRoot\guide.txt" -Destination "$dir\使用说明.txt" -Force
}
Write-Output $exe
