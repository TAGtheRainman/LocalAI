param(
    [string]$Configuration = "Release",
    [switch]$SkipKit,
    [switch]$SkipPortable,
    [switch]$ReleaseZip,
    [switch]$IncludeToolsInRelease,
    [string]$ArchiveVersion = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcRoot = Join-Path $repoRoot "src"
$uiDir = Join-Path $srcRoot "LocalAI.App\ui"
$appProject = Join-Path $srcRoot "LocalAI.App\LocalAI.App.csproj"
$kitDir = Join-Path $repoRoot "kit"
$portableDir = Join-Path $repoRoot "portable"
$archiveDir = Join-Path $repoRoot "archive"
$buildLogsDir = Join-Path $archiveDir "build_logs"
$stageDir = Join-Path $srcRoot ".publish-stage"
$manifestPath = Join-Path $repoRoot "tools.manifest.json"
$version = (Get-Content (Join-Path $repoRoot "VERSION") -Raw).Trim()

New-Item -ItemType Directory -Force -Path $buildLogsDir | Out-Null
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$logFile = Join-Path $buildLogsDir "build-v$version-$timestamp.log"

function Copy-FilteredTree {
    param(
        [string]$Source,
        [string]$Destination,
        [string[]]$ExcludeDirs = @("bin", "obj", "node_modules", ".publish-stage")
    )
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Get-ChildItem -Path $Source -Force | ForEach-Object {
        if ($_.PSIsContainer) {
            if ($ExcludeDirs -notcontains $_.Name) {
                Copy-FilteredTree -Source $_.FullName -Destination (Join-Path $Destination $_.Name) -ExcludeDirs $ExcludeDirs
            }
        }
        else {
            Copy-Item -Path $_.FullName -Destination (Join-Path $Destination $_.Name) -Force
        }
    }
}

Start-Transcript -Path $logFile -Force | Out-Null
try {
    Write-Host "=== LocalAI Build Pipeline (v$version, $Configuration) ==="

    if (-not [string]::IsNullOrWhiteSpace($ArchiveVersion)) {
        $capsuleDir = Join-Path $archiveDir ("v{0}_{1}" -f $ArchiveVersion, $timestamp)
        Write-Host "0. Creating lean time-capsule archive at $capsuleDir (excluding compiled binaries)..."
        New-Item -ItemType Directory -Force -Path $capsuleDir | Out-Null

        Copy-FilteredTree -Source $srcRoot -Destination (Join-Path $capsuleDir "src")

        $docsSrc = Join-Path $repoRoot "docs"
        $docsDst = Join-Path $capsuleDir "docs"
        New-Item -ItemType Directory -Force -Path $docsDst | Out-Null
        foreach ($docName in @("ARCHITECTURE.md", "CODEMAP.md", "DESIGN.md", "FEEDBACK.md")) {
            $docPath = Join-Path $docsSrc $docName
            if (Test-Path $docPath) {
                Copy-Item -Path $docPath -Destination (Join-Path $docsDst $docName) -Force
            }
        }

        Copy-FilteredTree -Source $buildLogsDir -Destination (Join-Path $capsuleDir "build_logs") -ExcludeDirs @()

        $researchDir = Join-Path $archiveDir ("v{0}_research" -f $ArchiveVersion)
        if (Test-Path $researchDir) {
            Copy-FilteredTree -Source $researchDir -Destination (Join-Path $capsuleDir "research") -ExcludeDirs @()
        }
    }

    Write-Host "1. Building Tailwind CSS..."
    Push-Location $uiDir
    try {
        npm run build
        if ($LASTEXITCODE -ne 0) { throw "Tailwind CSS build failed." }
    }
    finally {
        Pop-Location
    }

    Write-Host "2. Publishing LocalAI.App ($Configuration)..."
    if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
    dotnet publish $appProject -c $Configuration -r win-x64 --self-contained false -o $stageDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

    if (-not $SkipKit) {
        Write-Host "3. Syncing kit/ (preserving tools/, models/, data/)..."
        New-Item -ItemType Directory -Force -Path $kitDir | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "tools") | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "models") | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "data") | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "data\logs") | Out-Null
        Copy-Item -Path (Join-Path $stageDir "*") -Destination $kitDir -Recurse -Force
    }

    if (-not $SkipPortable) {
        Write-Host "4. Building clean portable/ package..."
        New-Item -ItemType Directory -Force -Path $portableDir | Out-Null
        Get-ChildItem -Path $portableDir -Force | ForEach-Object {
            Remove-Item -Path $_.FullName -Recurse -Force
        }
        Copy-Item -Path (Join-Path $stageDir "*") -Destination $portableDir -Recurse -Force
        New-Item -ItemType Directory -Force -Path (Join-Path $portableDir "tools") | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $portableDir "models") | Out-Null
        New-Item -ItemType Directory -Force -Path (Join-Path $portableDir "data\logs") | Out-Null

        if (Test-Path $manifestPath) {
            $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
            $sharedRoot = Join-Path $repoRoot $manifest.sharedToolsRoot
            foreach ($tool in $manifest.tools) {
                $sharedSource = Join-Path $sharedRoot $tool.sourceSubpath
                $kitFallback = Join-Path $kitDir ("tools\" + $tool.name)
                $toolSource = if (Test-Path $sharedSource) { $sharedSource } elseif (Test-Path $kitFallback) { $kitFallback } else { $null }
                if ($toolSource) {
                    $portableToolDest = Join-Path $portableDir ("tools\" + $tool.name)
                    Copy-FilteredTree -Source $toolSource -Destination $portableToolDest -ExcludeDirs @()
                }
                elseif ($tool.required) {
                    Write-Warning "Declared required tool '$($tool.name)' was not found in '$sharedSource' or '$kitFallback'."
                }
            }
        }
    }

    if ($ReleaseZip) {
        Write-Host "5. Building self-contained win-x64 release zip..."
        $releasesDir = Join-Path $repoRoot "releases"
        $releaseStage = Join-Path $srcRoot ".release-stage"
        $zipName = "LocalAI-v$version-win-x64-portable.zip"
        $zipPath = Join-Path $releasesDir $zipName
        $shaPath = "$zipPath.sha256"

        New-Item -ItemType Directory -Force -Path $releasesDir | Out-Null
        if (Test-Path $releaseStage) { Remove-Item -Recurse -Force $releaseStage }

        try {
            dotnet publish $appProject -c $Configuration -r win-x64 --self-contained true -o $releaseStage
            if ($LASTEXITCODE -ne 0) { throw "Self-contained dotnet publish failed." }

            New-Item -ItemType Directory -Force -Path (Join-Path $releaseStage "tools") | Out-Null
            New-Item -ItemType Directory -Force -Path (Join-Path $releaseStage "models") | Out-Null
            New-Item -ItemType Directory -Force -Path (Join-Path $releaseStage "data\logs") | Out-Null

            @"
LocalAI v$version (Windows x64 Self-Contained Portable)
=====================================================

Quick Start:
1. Extract this entire zip into a folder (e.g. D:\Apps\LocalAI).
2. Double-click LocalAI.App.exe (no .NET 10 install required).
3. Open Setup inside the app, toggle Online once if you want to download:
   - Your GPU-matched llama.cpp runtime (CUDA / Vulkan / CPU)
   - A starter GGUF model (or drop your own .gguf files into models\)
4. Switch back to Offline anytime — all settings, models, tools, and logs stay inside this folder.

Requirements: Windows 10/11 (x64) and Microsoft Edge WebView2 Runtime.
"@ | Set-Content -Path (Join-Path $releaseStage "README-FIRST.txt") -Encoding UTF8

            if ($IncludeToolsInRelease -and (Test-Path $manifestPath)) {
                $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
                $sharedRoot = Join-Path $repoRoot $manifest.sharedToolsRoot
                foreach ($tool in $manifest.tools) {
                    $sharedSource = Join-Path $sharedRoot $tool.sourceSubpath
                    $kitFallback = Join-Path $kitDir ("tools\" + $tool.name)
                    $toolSource = if (Test-Path $sharedSource) { $sharedSource } elseif (Test-Path $kitFallback) { $kitFallback } else { $null }
                    if ($toolSource) {
                        Copy-FilteredTree -Source $toolSource -Destination (Join-Path $releaseStage ("tools\" + $tool.name)) -ExcludeDirs @()
                    }
                }
            }

            if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
            Compress-Archive -Path (Join-Path $releaseStage "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force

            $hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
            "$hash  $zipName" | Set-Content -Path $shaPath -Encoding ASCII
            $sizeMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
            Write-Host "Release zip ready: $zipPath ($sizeMb MB)"
            Write-Host "SHA-256: $hash"
        }
        finally {
            if (Test-Path $releaseStage) { Remove-Item -Recurse -Force $releaseStage }
        }
    }

    if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
    Write-Host "Build complete! LocalAI v$version ready in kit/ and portable/."
    Write-Host "Build log: $logFile"
}
finally {
    try { Stop-Transcript | Out-Null } catch {}
}
