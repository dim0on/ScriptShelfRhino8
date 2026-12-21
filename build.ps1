$ErrorActionPreference = 'Stop'
$ProjectDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Push-Location $ProjectDir
try {
    dotnet restore .\ScriptShelfRhino8.csproj
    dotnet build .\ScriptShelfRhino8.csproj -c Release
    Write-Host ""
    Write-Host "Build finished. Plugin outputs:" -ForegroundColor Green
    Write-Host (Join-Path $ProjectDir "bin\Release\net7.0\ScriptShelfRhino8.rhp")
    Write-Host (Join-Path $ProjectDir "bin\Release\net8.0\ScriptShelfRhino8.rhp")
}
finally {
    Pop-Location
}
