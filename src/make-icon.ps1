# Compatibility entry point for exporting the desktop and keyboard artwork.
$ErrorActionPreference='Stop'
& "$PSScriptRoot\theme\Pack.ps1"
Copy-Item -LiteralPath "$PSScriptRoot\..\tmp\theme\Face.ico" -Destination "$PSScriptRoot\app.ico" -Force
