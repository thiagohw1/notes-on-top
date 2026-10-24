# Publica o NotesOnTop.exe (arquivo único, x64) e gera o instalador em installer\Output.
# Uso: powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install --id JRSoftware.InnoSetup -e' }

# o exe em execução trava a pasta publish; pede para ele salvar e fechar
$published = Join-Path $root 'publish\NotesOnTop.exe'
if ((Get-Process NotesOnTop -ErrorAction SilentlyContinue) -and (Test-Path $published)) {
    & $published --quit
    Start-Sleep -Seconds 2
}

dotnet publish (Join-Path $root 'NotesOnTop\NotesOnTop.csproj') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o (Join-Path $root 'publish')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }

& $iscc /Q (Join-Path $PSScriptRoot 'NotesOnTop.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup falhou' }

Get-ChildItem (Join-Path $PSScriptRoot 'Output\*.exe') | Sort-Object LastWriteTime | Select-Object -Last 1 |
    ForEach-Object { "Instalador: $($_.FullName) ($([math]::Round($_.Length / 1MB, 1)) MB)" }
