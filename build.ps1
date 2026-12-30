param(
    [string]$Configuration = "Release",
    [switch]$SkipPortable,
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

    Write-Host "3. Syncing kit/ (preserving tools/, models/, data/)..."
    New-Item -ItemType Directory -Force -Path $kitDir | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "tools") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "models") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "data") | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $kitDir "data\logs") | Out-Null
    Copy-Item -Path (Join-Path $stageDir "*") -Destination $kitDir -Recurse -Force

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

    if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
    Write-Host "Build complete! LocalAI v$version ready in kit/ and portable/."
    Write-Host "Build log: $logFile"
}
finally {
    try { Stop-Transcript | Out-Null } catch {}
}
