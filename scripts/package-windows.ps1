param(
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$frontendDir = Join-Path $repoRoot 'frontend'
$frontendDist = Join-Path $frontendDir 'dist'
$publishDir = Join-Path $repoRoot 'artifacts\publish\win-x64'
$installerDir = Join-Path $repoRoot 'artifacts\installer'
$issFile = Join-Path $repoRoot 'packaging\Pulsar.iss'

Push-Location $repoRoot
try {
    Write-Host '=== 1. Building approved production frontend bundle ==='
    Push-Location $frontendDir
    try {
        npm.cmd run build
        if ($LASTEXITCODE -ne 0) { throw 'Frontend production build failed.' }
    } finally {
        Pop-Location
    }

    $indexHtml = Join-Path $frontendDist 'index.html'
    $assetsDir = Join-Path $frontendDist 'assets'
    $mainJs = Get-ChildItem -Path $assetsDir -Filter 'index-*.js' -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not (Test-Path $indexHtml) -or -not $mainJs) {
        throw "Frontend bundle validation failed: expected index.html and assets/index-*.js in $frontendDist"
    }

    # Write non-sensitive frontend build metadata for diagnostics & About screen
    $buildId = "$([IO.Path]::GetFileNameWithoutExtension($mainJs.Name))-$(Get-Date -Format 'yyyyMMddHHmm')"
    $buildInfo = @{
        buildId   = $buildId
        builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
        entryBundle = $mainJs.Name
    } | ConvertTo-Json
    Set-Content -LiteralPath (Join-Path $frontendDist 'build-info.json') -Value $buildInfo -Encoding UTF8
    Write-Host "Validated frontend bundle: $buildId"

    Write-Host '=== 2. Publishing self-contained win-x64 Pulsar.Desktop ==='
    if (Test-Path $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    $tempLockFile = Join-Path $env:TEMP ("pulsar-win-x64-" + [guid]::NewGuid().ToString('N') + '.lock.json')
    try {
        dotnet publish backend\Pulsar.Desktop\Pulsar.Desktop.csproj `
            -c Release `
            -r win-x64 `
            --self-contained true `
            -p:PublishSingleFile=false `
            -p:NuGetLockFilePath="$tempLockFile" `
            -p:SkipFrontendBuild=true `
            -p:DebugSymbols=false `
            -p:DebugType=None `
            -o $publishDir `
            --nologo
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
    } finally {
        Remove-Item -LiteralPath $tempLockFile -Force -ErrorAction SilentlyContinue
    }

    Write-Host '=== 3. Bundling latest frontend assets into published output ==='
    $targetFrontendDist = Join-Path $publishDir 'frontend\dist'
    if (Test-Path $targetFrontendDist) {
        Remove-Item -LiteralPath $targetFrontendDist -Recurse -Force
    }
    New-Item -ItemType Directory -Path $targetFrontendDist -Force | Out-Null
    Copy-Item -Path "$frontendDist\*" -Destination $targetFrontendDist -Recurse -Force

    if (-not (Test-Path (Join-Path $targetFrontendDist 'index.html'))) {
        throw 'Published frontend/dist/index.html missing after copy.'
    }
    Write-Host "Published self-contained desktop app to: $publishDir"

    if ($SkipInstaller) {
        Write-Host 'Skipping Inno Setup installer compilation (-SkipInstaller).'
        return
    }

    Write-Host '=== 4. Compiling Windows Installer (Pulsar-Setup.exe) ==='
    $isccCandidates = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe',
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
    ) | Where-Object { $_ -and (Test-Path $_) }

    $iscc = $isccCandidates | Select-Object -First 1
    if (-not $iscc) {
        throw 'Inno Setup 6 (ISCC.exe) not found. Install Inno Setup 6 (e.g. winget install --id JRSoftware.InnoSetup --scope user) and re-run.'
    }

    New-Item -ItemType Directory -Path $installerDir -Force | Out-Null
    & $iscc $issFile
    if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed with exit code $LASTEXITCODE" }

    $setupExe = Join-Path $installerDir 'Pulsar-Setup.exe'
    if (-not (Test-Path $setupExe)) {
        throw "Expected installer artifact not found at $setupExe"
    }

    $sizeMiB = [math]::Round((Get-Item $setupExe).Length / 1MB, 2)
    Write-Host "SUCCESS: Built installer $setupExe ($sizeMiB MiB)"
} finally {
    Pop-Location
}
