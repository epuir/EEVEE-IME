param([Parameter(Mandatory)][string]$Previous,[string]$Current)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
if(!$Current){$Current=Join-Path $root 'outputs\EEVEE-IME'}
$Previous=(Resolve-Path -LiteralPath $Previous).Path
$Current=(Resolve-Path -LiteralPath $Current).Path
$dir=New-Item -ItemType Directory -Path (Join-Path $root ("tmp\refresh-"+[guid]::NewGuid().ToString('N')))
$ascii=[Text.Encoding]::ASCII
$ids=foreach($folder in @($Previous,$Current)){
  $value=[IO.File]::ReadAllText((Join-Path (Resolve-Path -LiteralPath $folder).Path 'EeveeLive.v1'))
  if($value -cnotmatch '^[A-F0-9]{64}$'){throw 'Expected an engine build directory'}
  $value
}
Push-Location $dir.FullName
try{
  [IO.File]::WriteAllText("$dir\test-only.flag","test",$ascii)
  foreach($arch in 'x64','x86'){
    $offset=if($arch -eq 'x64'){0}else{32}
    $files=foreach($index in 0,1){
      $hash=$ids[$index].Substring($offset,32)
      $file="EeveeCore-$arch-$hash.dll"
      $src=Join-Path @($Previous,$Current)[$index] $file
      if(!(Get-FileHash -LiteralPath $src).Hash.StartsWith($hash)){throw 'Incorrect engine hash'}
      Copy-Item -LiteralPath $src -Destination $dir.FullName
      $file
    }
    if($files[0] -eq $files[1]){throw 'Testing requires two different engine builds'}
    [IO.File]::WriteAllText("$dir\EeveeLive.v1",$ids[0],$ascii)
    [IO.File]::WriteAllText("$dir\first.manifest",$ids[0],$ascii)
    [IO.File]::WriteAllText("$dir\second.manifest",$ids[1],$ascii)
    [IO.File]::WriteAllText("$dir\bad.manifest","invalid",$ascii)
    [IO.File]::WriteAllText("$dir\missing.manifest",('0'*64),$ascii)
    $bridge="EeveeBridge-$arch.dll"
    Copy-Item -LiteralPath (Join-Path $Current $bridge) -Destination $dir.FullName
    Write-Output "Checking $arch in a single TSF document"
    # TSF can also have the installed engine loaded. Match the test copies
    # by absolute path so the installed copy cannot satisfy a reload check.
    & "$root\tmp\tsf\$arch\Check.exe" "$dir\$bridge" reload (Join-Path $dir.FullName $files[0]) (Join-Path $dir.FullName $files[1])
    if($LASTEXITCODE){throw "Hot update check failed for $arch"}
  }
}finally{Pop-Location}
