[CmdletBinding()]
param(
    [string]$Go = 'go',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\..\outputs\EEVEE-Link')
)
$ErrorActionPreference = 'Stop'
$binary = (Get-Command $Go -CommandType Application -ErrorAction Stop).Source
$dest = New-Item -ItemType Directory -Path $OutputDirectory -Force
$exe = Join-Path $dest.FullName 'EEVEE-Link.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    & $binary mod verify
    if ($LASTEXITCODE -ne 0) { throw 'Dependency verification failed' }
    & $binary vet ./...
    if ($LASTEXITCODE -ne 0) { throw 'go vet failed' }
    & $binary test -count=1 -timeout=45s ./...
    if ($LASTEXITCODE -ne 0) { throw 'Room tests failed' }
    & $binary build -buildvcs=false -trimpath '-ldflags=-s -w' -o $exe ./cmd/eevee-link
    if ($LASTEXITCODE -ne 0) { throw 'Windows build failed' }
    Get-Item -LiteralPath $exe
} finally {
    Pop-Location
}
