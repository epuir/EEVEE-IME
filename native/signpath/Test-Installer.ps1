# Verify the outer installer only. Return exactly one record to the workflow.
[CmdletBinding(DefaultParameterSetName='Signed')]
param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory,ParameterSetName='Signed')]
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$ExpectedVersion,
    [Parameter(Mandatory,ParameterSetName='Build')][switch]$UnsignedBuild
)
$ErrorActionPreference='Stop'
$file=Get-Item -LiteralPath $Path
if($file.PSIsContainer -or $file.Name -cnotmatch '^EEVEE-Setup-([0-9]+\.[0-9]+\.[0-9]+)\.exe$'){
    throw 'Expected an EEVEE-Setup-x.y.z.exe installer.'
}
$version=$Matches[1]
if(!$UnsignedBuild -and $ExpectedVersion -cne $version){throw 'Unexpected installer version.'}
$meta=$file.VersionInfo
if($meta.ProductName -cne 'EEVEE-IME' -or $meta.CompanyName -cne 'EEVEE-IME' -or
   $meta.FileVersion -cne "$version.0" -or $meta.ProductVersion -cne "$version.0"){
    throw 'Installer metadata does not match the SignPath policy.'
}
$sig=Get-AuthenticodeSignature -LiteralPath $file.FullName
if($UnsignedBuild){
    if($sig.Status -ne 'NotSigned'){throw 'The input to SignPath must be an unsigned build.'}
}else{
    if($sig.Status -ne 'Valid' -or $sig.SignatureType -ne 'Authenticode' -or !$sig.SignerCertificate){
        throw "A valid embedded Authenticode signature is required. Status=$($sig.Status)"
    }
    $cert=$sig.SignerCertificate
    if($cert.GetNameInfo('SimpleName',$false) -cne 'SignPath Foundation' -or $cert.Subject -eq $cert.Issuer){
        throw 'Unexpected publisher. Review the issued certificate before releasing.'
    }
    if(!$sig.TimeStamperCertificate){throw 'Missing Authenticode timestamp.'}
    # Never run a returned executable until Windows has verified the publisher.
    $check=Start-Process -FilePath $file.FullName -ArgumentList '--verify' -WindowStyle Hidden -Wait -PassThru
    if($check.ExitCode -ne 0){throw "Installer self-check failed: $($check.ExitCode)"}
}
[pscustomobject]@{
    Version=$version
    FileName=$file.Name
    Signature=$sig.Status
    SHA256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
}
