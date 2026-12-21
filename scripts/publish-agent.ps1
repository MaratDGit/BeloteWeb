# Builds the desktop agent (self-contained single exe, no .NET needed on the person's computer) and puts it where the
# site hands it out: src/Belote.Server/data/agent (BeloteAgent.exe + version.txt). Raise <Version> in
# tools/Belote.Agent/Belote.Agent.csproj first: running agents update themselves when the published version is higher.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'tools/Belote.Agent/Belote.Agent.csproj'
$out = Join-Path $root 'src/Belote.Server/data/agent'
$tmp = Join-Path $env:TEMP 'belote-agent-publish'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }

# the desktop bot (src/Belote.Web/src/desktop) goes into the exe: build it first
Push-Location (Join-Path $root 'src/Belote.Web')
try {
    npm run build:desktop
    if ($LASTEXITCODE -ne 0) { throw 'desktop bot build failed' }
} finally { Pop-Location }

dotnet publish $project -c Release -r win-x64 --self-contained true -o $tmp `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

[xml]$xml = Get-Content $project
$version = ($xml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $tmp 'BeloteAgent.exe') (Join-Path $out 'BeloteAgent.exe') -Force
Set-Content -Path (Join-Path $out 'version.txt') -Value $version -NoNewline
$size = [math]::Round((Get-Item (Join-Path $out 'BeloteAgent.exe')).Length / 1MB, 1)
Write-Host "Published agent $version ($size MB) to $out"
