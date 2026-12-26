param(
    [string]$Version = "",
    [string]$OutputDir = "release-desktop"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
Push-Location $RepoRoot
try {
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = (Get-Content -Raw "VERSION").Trim()
    }
    $BaseVer = ($Version -split '-')[0]
    $AsmVer = "$BaseVer.0"

    Write-Host "Publishing WaveBridge Desktop v$Version (win-x64 self-contained)..." -ForegroundColor Cyan
    dotnet publish desktop/WaveBridge.Desktop.csproj `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -p:Version=$Version `
        -p:AssemblyVersion=$AsmVer `
        -p:FileVersion=$AsmVer `
        -p:InformationalVersion=$Version `
        -o desktop/publish/standalone

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }

    $isccCandidates = @(
        (Get-Command iscc -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) }

    $iscc = $isccCandidates | Select-Object -First 1
    if (-not $iscc) {
        throw "Inno Setup 6 (ISCC.exe) not found. Install Inno Setup 6 or run the GitHub Actions workflow."
    }

    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    $absOut = (Resolve-Path $OutputDir).Path
    $absPub = (Resolve-Path "desktop/publish/standalone").Path

    Write-Host "Building installer with $iscc ..." -ForegroundColor Cyan
    & $iscc `
        "/DMyAppVersion=$Version" `
        "/DPublishDir=$absPub" `
        "/DOutputDir=$absOut" `
        "installer\WaveBridge.iss"

    if ($LASTEXITCODE -ne 0) {
        throw "ISCC failed with exit code $LASTEXITCODE"
    }

    Write-Host "Installer built: $absOut\WaveBridge-v$Version-win-x64-setup.exe" -ForegroundColor Green
}
finally {
    Pop-Location
}
