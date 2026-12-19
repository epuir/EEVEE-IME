param([switch]$NoBuild)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$NoBuild){& "$PSScriptRoot\build.ps1"}
$out=Join-Path $root 'outputs\EEVEE-IME'
$work=Join-Path $root 'tmp\tsf'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=(Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1).FullName
$zip=Join-Path $work 'Files.zip'
$exe=Join-Path $root 'outputs\EEVEE-Setup-2.2.1.exe'
$guide=-join ([char[]](0x4f7f,0x7528,0x8bf4,0x660e))
$files=@('EEVEE-IME.exe','EEVEE-IME.exe.config','EeveeTip-x64.dll','EeveeTip-x86.dll',"$guide.txt",
 'model\LICENSE','model\NOTICE','model\keys.tsv','model\model.json','model\lm_step.ort','model\vocab.json',
 'licenses\Microsoft.ML.OnnxRuntime.Managed-LICENSE.txt','licenses\Microsoft.ML.OnnxRuntime.Managed-ThirdPartyNotices.txt',
 'licenses\ORT-LICENSE','licenses\ORT-ThirdPartyNotices.txt','licenses\pypinyin-license.txt',
 'runtime\Microsoft.ML.OnnxRuntime.dll','runtime\onnxruntime_providers_shared.dll','runtime\onnxruntime.dll')
foreach($dep in 'System.Buffers','System.Memory','System.Numerics.Vectors','System.Runtime.CompilerServices.Unsafe'){
 $files+="runtime\$dep.dll"
 $files+="licenses\$dep-LICENSE.TXT"
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream=[IO.File]::Create($zip)
try{
 $bundle=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$false,[Text.Encoding]::UTF8)
 try{
  foreach($file in $files){
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($bundle,(Join-Path $out $file),$file.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal) | Out-Null
  }
 }finally{$bundle.Dispose()}
}finally{$stream.Dispose()}
$opts=@('/target:winexe','/nologo','/codepage:65001','/platform:x64','/optimize+','/langversion:latest','/deterministic+',
 "/win32manifest:$root\src\app.manifest","/win32icon:$root\src\app.ico","/resource:$zip,Files.zip","/out:$exe")
foreach($ref in 'System','System.Core','System.Windows.Forms','System.IO.Compression','System.IO.Compression.FileSystem','Microsoft.CSharp'){
 $opts+="/r:$fx\$ref.dll"
}
& $csc @opts "$PSScriptRoot\Setup.cs"
if($LASTEXITCODE){throw "Setup compilation failed"}
$check=Start-Process -FilePath $exe -ArgumentList '--verify' -PassThru -Wait -WindowStyle Hidden
if($check.ExitCode){throw "Setup validation failed: $($check.ExitCode)"}
Write-Output "Verified $($files.Count) bundled files: $exe"
