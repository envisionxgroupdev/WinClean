param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [string]$OutputDir = "Releases",

    [string]$DotnetExe = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

try {
    if ([string]::IsNullOrWhiteSpace($DotnetExe)) {
        $localDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
        if (Test-Path $localDotnet) {
            $DotnetExe = $localDotnet
            $env:DOTNET_ROOT = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
        } else {
            $DotnetExe = "dotnet"
        }
    }

    Write-Host "==> Publicando WinClean v$Version (win-x64)..." -ForegroundColor Cyan
    $publishDir = Join-Path $repoRoot "publish\win-x64"
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

    & $DotnetExe publish "src\WinClean\WinClean.csproj" `
        -c Release `
        -r win-x64 `
        --self-contained false `
        -p:Version=$Version `
        -p:AssemblyVersion="$Version.0" `
        -p:FileVersion="$Version.0" `
        -o $publishDir

    if ($LASTEXITCODE -ne 0) { throw "Falha no dotnet publish." }

    Write-Host "==> Garantindo ferramenta local Velopack (vpk)..." -ForegroundColor Cyan
    $vpkPath = Join-Path $env:USERPROFILE ".dotnet\tools\vpk.exe"
    if (-not (Test-Path $vpkPath)) {
        & $DotnetExe tool install -g vpk
        if ($LASTEXITCODE -ne 0) { throw "Falha ao instalar ferramenta global vpk." }
    }

    $fullOutputDir = Join-Path $repoRoot $OutputDir
    New-Item -ItemType Directory -Force -Path $fullOutputDir | Out-Null

    Write-Host "==> Empacotando instalador e delta Velopack em $fullOutputDir..." -ForegroundColor Cyan
    & $vpkPath pack `
        --packId WinClean `
        --packVersion $Version `
        --packDir $publishDir `
        --mainExe WinClean.exe `
        --icon "src\WinClean\Assets\winclean.ico" `
        --runtime win-x64 `
        --framework net8.0-x64-desktop `
        --packTitle "WinClean" `
        --packAuthors "WinClean" `
        --outputDir $fullOutputDir

    if ($LASTEXITCODE -ne 0) { throw "Falha ao empacotar com vpk." }

    Write-Host ""
    Write-Host "Sucesso! Pacotes prontos em: $fullOutputDir" -ForegroundColor Green
    Write-Host "Arquivos gerados:" -ForegroundColor Yellow
    Get-ChildItem $fullOutputDir | Format-Table Name, Length -AutoSize
}
finally {
    Pop-Location
}
