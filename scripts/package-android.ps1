[CmdletBinding()]
param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$frontendDir = Join-Path $repoRoot 'frontend'
$androidDir = Join-Path $frontendDir 'android'
$artifactDir = Join-Path $repoRoot 'artifacts\android'
$outputApk = Join-Path $artifactDir 'Pulsar.apk'

# Ensure JDK 17/21+ (Android Studio JBR) is active for Gradle 8.x / AGP 8.7.x
$studioJbr = 'C:\Program Files\Android\Android Studio\jbr'
if (Test-Path (Join-Path $studioJbr 'bin\java.exe')) {
    $env:JAVA_HOME = $studioJbr
    $env:PATH = "$(Join-Path $studioJbr 'bin');$env:PATH"
}
elseif (-not $env:JAVA_HOME) {
    throw "JAVA_HOME is not set and Android Studio JBR was not found at '$studioJbr'."
}

# Ensure ANDROID_HOME is set
if (-not $env:ANDROID_HOME) {
    $defaultSdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
    if (Test-Path $defaultSdk) {
        $env:ANDROID_HOME = $defaultSdk
    }
    else {
        throw "ANDROID_HOME is not set and Android SDK was not found at '$defaultSdk'."
    }
}

Write-Host "Using JAVA_HOME    = $env:JAVA_HOME" -ForegroundColor Cyan
Write-Host "Using ANDROID_HOME = $env:ANDROID_HOME" -ForegroundColor Cyan

Push-Location $frontendDir
try {
    Write-Host "`n[1/4] Building approved Pulsar Canvas frontend..." -ForegroundColor Cyan
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "Frontend build failed with exit code $LASTEXITCODE." }

    Write-Host "`n[2/4] Syncing Capacitor Android project..." -ForegroundColor Cyan
    npx cap sync android
    if ($LASTEXITCODE -ne 0) { throw "Capacitor sync failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}

Push-Location $androidDir
try {
    $gradleTasks = if ($SkipTests) { @('assembleDebug') } else { @('testDebugUnitTest', 'assembleDebug') }
    Write-Host "`n[3/4] Running Gradle ($($gradleTasks -join ' '))..." -ForegroundColor Cyan
    & .\gradlew.bat @gradleTasks --no-daemon
    if ($LASTEXITCODE -ne 0) { throw "Gradle build failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}

$debugApk = Join-Path $androidDir 'app\build\outputs\apk\debug\app-debug.apk'
if (-not (Test-Path $debugApk)) {
    throw "Expected debug APK was not produced at '$debugApk'."
}

New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null
Copy-Item -Path $debugApk -Destination $outputApk -Force

# Re-sign with both APK Signature Scheme v1 (JAR) and v2 for maximum compatibility on older
# Samsung Package Installers (e.g. Galaxy S8 on Android 7/8/9) using the standard debug keystore.
$debugKeystore = Join-Path $env:USERPROFILE '.android\debug.keystore'
$apksigner = Join-Path $env:ANDROID_HOME 'build-tools\35.0.0\apksigner.bat'
if ((Test-Path $debugKeystore) -and (Test-Path $apksigner)) {
    & $apksigner sign --ks $debugKeystore --ks-key-alias androiddebugkey --ks-pass pass:android --key-pass pass:android --v1-signing-enabled true --v2-signing-enabled true $outputApk
    if ($LASTEXITCODE -ne 0) { throw "apksigner v1+v2 signing failed with exit code $LASTEXITCODE." }
}

$sizeMb = [Math]::Round((Get-Item $outputApk).Length / 1MB, 2)
Write-Host "`n[4/4] Packaged debug-signed testing APK:" -ForegroundColor Green
Write-Host "  Path : $outputApk" -ForegroundColor Green
Write-Host "  Size : $sizeMb MiB" -ForegroundColor Green
Write-Host "  Note : Debug-signed for local device testing (not Play Store release-signed)." -ForegroundColor Yellow
