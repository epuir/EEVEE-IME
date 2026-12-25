param([switch]$SkipApp,[switch]$CheckOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$out=Join-Path $root 'outputs\EEVEE-IME'
$vc=(Get-ChildItem -Directory 'C:\Program Files\Microsoft Visual Studio\2022\*\VC\Tools\MSVC\*' | Sort-Object Name -Descending | Select-Object -First 1).FullName
$sdk=Join-Path $root 'tmp\sdk\c'
$work=Join-Path $root 'tmp\tsf'
if(!(Test-Path "$sdk\um\x86\Ole32.lib")){
 & python "$PSScriptRoot\prepare_sdk.py"
 if($LASTEXITCODE){throw "SDK preparation failed"}
}
# Both the input module and the isolated checks include the generated palette.
if($CheckOnly -or $SkipApp){& "$root\src\theme\Pack.ps1"}else{& "$root\src\build.ps1"}
$inc="$sdk\Include\10.0.26100.0"
$rc="$sdk\bin\10.0.26100.0\x64\rc.exe"
New-Item $work -ItemType Directory -Force | Out-Null
$lines=foreach($line in Get-Content -Encoding utf8 "$root\src\phrases.tsv"){
 $row=$line.Split([char]9)
 if($row.Length -lt 2){continue}
 if($line -match '["\\]'){throw "Unexpected character in phrases.tsv"}
 $values=($row[1..([Math]::Min(5,$row.Length-1))]|ForEach-Object{'L"'+$_+'"'}) -join ','
 '{L"'+$row[0]+'",{'+$values+'}},'
}
$lines|Set-Content "$work\words.inc" -Encoding utf8
$coreIds=@()
Push-Location $PSScriptRoot
try{
 if(!$CheckOnly){
   & $rc /nologo "/fo$work\icon.res" Tip.rc
   if($LASTEXITCODE){throw 'Resource compile failed'}
   & $rc /nologo "/fo$work\theme.res" Theme.rc
   if($LASTEXITCODE){throw 'Skin resources failed'}
 }
 foreach($arch in 'x64','x86'){
  $temp="$work\$arch"
  New-Item $temp -ItemType Directory -Force | Out-Null
  $cl="$vc\bin\Hostx64\$arch\cl.exe"
  $options=@('/nologo','/std:c++17','/EHsc','/W3','/utf-8','/O2','/MT','/DUNICODE','/D_UNICODE',"/I$vc\include","/I$inc\um","/I$inc\shared","/I$inc\ucrt","/I$inc\winrt","/I$work","/Fo$temp\")
  $libs=@('/link',"/LIBPATH:$vc\lib\$arch","/LIBPATH:$sdk\um\$arch","/LIBPATH:$sdk\ucrt\$arch",'ole32.lib','oleaut32.lib','uuid.lib','gdi32.lib','user32.lib','advapi32.lib','/DYNAMICBASE','/NXCOMPAT','/OPT:REF')
  if(!$CheckOnly){
   & $cl @options /LD Module.cpp Bridge.cpp "$work\icon.res" @libs /Brepro /DEF:Tip.def "/OUT:$out\EeveeBridge-$arch.dll" "/IMPLIB:$temp\EeveeBridge.lib"
   if($LASTEXITCODE){throw "$arch bridge compile failed"}
   $core="$temp\EeveeCore.dll"
   & $cl @options /LD Tip.cpp "$work\theme.res" @libs /Brepro /DEF:Core.def "/OUT:$core" "/IMPLIB:$temp\EeveeCore.lib"
   if($LASTEXITCODE){throw "$arch core compile failed"}
   $id=(Get-FileHash -LiteralPath $core -Algorithm SHA256).Hash.Substring(0,32)
   $coreIds+=$id
   $target="$out\EeveeCore-$arch-$id.dll"
   if(!(Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $core).Hash){
     Copy-Item -LiteralPath $core -Destination $target -Force
   }
  }
  if(Test-Path 'Check.cpp'){
   & $cl @options Check.cpp @libs "/OUT:$temp\Check.exe"
   if($LASTEXITCODE){throw 'Native test build failed'}
   if(!$CheckOnly){
     & "$temp\Check.exe" --long-draft
     if($LASTEXITCODE){throw "$arch long draft verification failed"}
     & "$temp\Check.exe" --skins $core
     if($LASTEXITCODE){throw "$arch skin verification failed"}
   }
  }
 }
}finally{Pop-Location}
if(!$CheckOnly){
  [IO.File]::WriteAllText("$out\EeveeLive.v1",($coreIds -join ''),[Text.Encoding]::ASCII)
}
