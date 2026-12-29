# Production-only builds: omit complete generation transports, not runtime flags.
$ErrorActionPreference='Stop'
# Derive the matrix from the shipping registration files, including future providers.
$registrations=@{}
$owned=@{}
foreach($file in Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter 'Provider.*.cs'){
    $source=Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
    if($source -match 'RegisterModel\s*\(\s*typeof\s*\(\s*(?:EeveeIme\.)?(\w+)\s*\)'){
        $key=$file.Name.Substring(9,$file.Name.Length-12)
        $registrations[$key]="EeveeIme.$($Matches[1])"
        if($source -match '(?m)^// Provider-Types:\s*([^\r\n]+)'){
            $owned[$key]=@($Matches[1].Trim() -split '\s+')
        }
    }
}
$names=@($registrations.Keys | Sort-Object)
if(!$names.Count){throw 'No shipping adapter registrations found'}
function Test-IsolatedProviders([string[]]$Omitted) {
    $result=& "$PSScriptRoot\build.ps1" -WithoutProvider $Omitted
    $exe=@($result)[-1]
    $assembly=[Reflection.Assembly]::LoadFile($exe)
    $profile=$assembly.GetType('EeveeIme.ModelProfile',$true)
    $actual=$profile.GetField('Providers').GetValue($null)
    $expected=@(foreach($entry in $registrations.GetEnumerator()){
        $type=$assembly.GetType($entry.Value)
        if($entry.Key -in $Omitted){
            if($type){throw "Omitted provider $($entry.Key) was compiled"}
            continue
        }
        if(!$type){throw "Missing provider $($entry.Key)"}
        $instance=[Activator]::CreateInstance($type,$true)
        $type.BaseType.GetField('Id',[Reflection.BindingFlags]'NonPublic,Instance').GetValue($instance)
    })
    $expected=@($expected | Sort-Object)
    if(($actual -join ',') -ne ($expected -join ',')){throw "Unexpected services in $exe"}
    $none=$profile.GetMethod('Unconfigured',[Reflection.BindingFlags]'Public,NonPublic,Static').Invoke($null,$null)
    if($none.Configured){throw "An unconfigured build selected an account in $exe"}
    foreach($key in $owned.Keys){
        foreach($symbol in $owned[$key]){
            $part=$symbol -split '\.',2
            $type=$assembly.GetType("EeveeIme.$($part[0])")
            $present=if($part.Length -eq 1){$null -ne $type}else{
                $type -and $type.GetMember($part[1],[Reflection.BindingFlags]'NonPublic,Public,Instance,Static').Length -gt 0
            }
            if($present -eq ($key -in $Omitted)){throw "Unexpected isolation of $key member $symbol in $exe"}
        }
    }
    Write-Output "OK excluded $($Omitted -join ',') / registered IDs $($actual -join ',')"
}
foreach($name in $names){Test-IsolatedProviders @($name)}
Test-IsolatedProviders $names
