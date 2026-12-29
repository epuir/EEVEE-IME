param([switch]$NoBuild)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$NoBuild){& "$PSScriptRoot\build.ps1"}
& "$PSScriptRoot\Test-Brand.ps1"
$out=Join-Path $root 'outputs\EEVEE-IME'
$work=Join-Path $root 'tmp\tsf'
$fx=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=(Get-ChildItem 'C:\Program Files\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1).FullName
$zip=Join-Path $work 'Files.zip'
$exe=Join-Path $root 'outputs\EEVEE-Setup-2.99.10.exe'
$license=Join-Path $root 'LICENSE.md'
$digest=(Get-FileHash -Algorithm SHA256 -LiteralPath $license).Hash
[IO.File]::WriteAllText("$work\LicenseHash.cs","[assembly:System.Reflection.AssemblyMetadata(""LicenseSHA256"",""$digest"")]")
$guide=-join ([char[]](0x4f7f,0x7528,0x8bf4,0x660e))
$versions=[IO.File]::ReadAllText("$out\EeveeLive.v1")
if($versions -cnotmatch '^[0-9A-F]{64}$'){throw 'Invalid engine manifest'}
$files=@('LICENSE.md','EEVEE-IME.exe','EEVEE-IME.exe.config','EeveeBridge-x64.dll','EeveeBridge-x86.dll',
 "EeveeCore-x64-$($versions.Substring(0,32)).dll","EeveeCore-x86-$($versions.Substring(32)).dll",'EeveeLive.v1',"$guide.txt",
 'model\LICENSE','model\NOTICE','model\keys.tsv','model\model.json','model\lm_step.ort','model\vocab.json',
 'licenses\Microsoft.ML.OnnxRuntime.Managed-LICENSE.txt','licenses\Microsoft.ML.OnnxRuntime.Managed-ThirdPartyNotices.txt',
 'licenses\ORT-LICENSE','licenses\ORT-ThirdPartyNotices.txt','licenses\pypinyin-license.txt','licenses\jieba-LICENSE.txt',
 'runtime\Microsoft.ML.OnnxRuntime.dll','runtime\onnxruntime_providers_shared.dll','runtime\onnxruntime.dll')
foreach($dep in 'System.Buffers','System.Memory','System.Numerics.Vectors','System.Runtime.CompilerServices.Unsafe','System.Collections.Immutable','System.Reflection.Metadata','System.Text.Encoding.CodePages','System.Threading.Tasks.Extensions'){
 $files+="runtime\$dep.dll"
 $files+="licenses\$dep-LICENSE.TXT"
}
$files+=@('runtime\Microsoft.Web.WebView2.Core.dll','runtime\Microsoft.Web.WebView2.Wpf.dll','runtime\WebView2Loader.dll',
 'licenses\WebView2-LICENSE.txt','licenses\WebView2-NOTICE.txt')
$files+=@('runtime\Microsoft.CodeAnalysis.dll','runtime\Microsoft.CodeAnalysis.CSharp.dll',
 'licenses\Microsoft.CodeAnalysis.Common-ThirdPartyNotices.rtf','licenses\Microsoft.CodeAnalysis.CSharp-ThirdPartyNotices.rtf',
 'licenses\Roslyn-LICENSE.txt','runtime\Esprima.dll','licenses\Esprima-LICENSE.txt')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stream=[IO.File]::Create($zip)
try{
 $bundle=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$false,[Text.Encoding]::UTF8)
 try{
  foreach($file in $files){
   $source=if($file -eq 'LICENSE.md'){$license}else{Join-Path $out $file}
   [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($bundle,$source,$file.Replace('\','/'),[IO.Compression.CompressionLevel]::Optimal) | Out-Null
  }
 }finally{$bundle.Dispose()}
}finally{$stream.Dispose()}
$opts=@('/target:winexe','/nologo','/codepage:65001','/platform:x64','/optimize+','/langversion:latest','/deterministic+',
 "/win32manifest:$root\src\app.manifest","/win32icon:$root\tmp\theme\Face.ico","/resource:$zip,Files.zip","/out:$exe")
foreach($ref in 'System','System.Core','System.Drawing','System.Windows.Forms','System.IO.Compression','System.IO.Compression.FileSystem','Microsoft.CSharp'){
 $opts+="/r:$fx\$ref.dll"
}
& $csc @opts "$PSScriptRoot\Setup.cs" "$PSScriptRoot\LicenseDialog.cs" "$work\LicenseHash.cs" "$root\src\TerminalLoginLink.cs"
if($LASTEXITCODE){throw "Setup compilation failed"}
$check=Start-Process -FilePath $exe -ArgumentList '--verify' -PassThru -Wait -WindowStyle Hidden
if($check.ExitCode){throw "Setup validation failed: $($check.ExitCode)"}
Write-Output "Verified $($files.Count) bundled files: $exe"
