$ErrorActionPreference = 'Stop'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    npm.cmd --prefix frontend ci --no-audit --no-fund
    if ($LASTEXITCODE) { throw 'Locked npm install failed' }
    dotnet restore Pulsar.slnx --locked-mode
    if ($LASTEXITCODE) { throw 'Locked NuGet restore failed' }
    dotnet build Pulsar.slnx -c Release --no-restore -warnaserror
    if ($LASTEXITCODE) { throw 'Release build failed' }
    dotnet test backend/Pulsar.Tests -c Release --no-build
    if ($LASTEXITCODE) { throw 'xUnit failed' }

    Push-Location frontend
    try {
        foreach ($task in @('lint', 'test')) {
            npm.cmd run $task
            if ($LASTEXITCODE) { throw "Frontend $task failed" }
        }
    } finally { Pop-Location }
} finally { Pop-Location }
