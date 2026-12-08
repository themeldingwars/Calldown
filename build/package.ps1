<#
.SYNOPSIS
Builds the folder players unpack and run: the launcher, every server app on one bundled .NET 10 runtime, PostgreSQL
and RIN's SQL scripts.

.EXAMPLE
./build/package.ps1 -Zip
Also writes artifacts/package/Calldown-<version>-win-x64.zip, and the server on its own for the launcher's server
update: Calldown-stack-<version>-win-x64.zip with its manifest Calldown-stack-<version>-win-x64.json.
#>
param(
    [string] $Output = (Join-Path $PSScriptRoot '..\artifacts\package'),
    [string] $TmwRoot = (Join-Path $PSScriptRoot '..\..'),
    [string] $PostgresVersion = '18.6-1',
    # Changes with the version, take it from a zip you checked
    [string] $PostgresSha256 = 'FBE23DA234EE31547BF8A36D29DFD81E82B849DF2D2B78D2EECB43D360252F8C',
    [string] $DotnetVersion = '10.0.15',
    [switch] $Zip
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$Output = [IO.Path]::GetFullPath($Output)
$TmwRoot = [IO.Path]::GetFullPath($TmwRoot)
$calldown = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$package = Join-Path $Output 'Calldown'
$server = Join-Path $package 'server'
$cache = Join-Path $calldown 'artifacts\cache'
# Not the repositories' obj folders, a running dev build locks those
$buildArtifacts = Join-Path $calldown 'artifacts\build'

$apps = @(
    @{ Name = 'rin-webapi'; Project = 'RIN.WebAPI\RIN.WebAPI\RIN.WebAPI.csproj'; Retarget = $true }
    @{ Name = 'rin-internal'; Project = 'RIN.WebAPI\RIN.InternalAPI\RIN.InternalAPI.csproj'; Retarget = $true }
    @{ Name = 'pin-gameserver'; Project = 'PIN\UdpHosts\GameServer\GameServer.csproj'; Retarget = $true }
    @{ Name = 'pin-matrix'; Project = 'PIN\UdpHosts\MatrixServer\MatrixServer.csproj'; Retarget = $true }
    @{ Name = 'collision'; Project = 'PIN\Tools\CollisionGenerator\CollisionGenerator.csproj'; Retarget = $true }
    @{ Name = 'db-setup'; Project = 'Calldown\src\Calldown.DbSetup\Calldown.DbSetup.csproj'; Retarget = $false }
)

# In the server folder, so a server update brings its own runtime and its apps find it at the same relative path
$runtime = Join-Path $server 'runtime'

# dotnet finds the local tool manifest from the current directory
Push-Location $calldown
try {
    & dotnet tool restore | Out-Null
    $version = & dotnet nbgv get-version -v SemVer2
    $contract = & dotnet msbuild 'src\Calldown.Launcher\Calldown.Launcher.csproj' -getProperty:StackContract
}
finally {
    Pop-Location
}

# A release builds the commits in stack.json, a local package from other commits is only for testing
$stack = Get-Content (Join-Path $calldown 'stack.json') -Raw | ConvertFrom-Json
foreach ($repo in $stack.PSObject.Properties) {
    $head = git -C (Join-Path $TmwRoot $repo.Name) rev-parse HEAD
    if ($head -ne $repo.Value) {
        Write-Warning "$($repo.Name) is at $head, stack.json pins $($repo.Value)"
    }
}

function Publish([string] $project, [string] $target, [bool] $retarget) {
    Write-Host "Publishing $project"
    # Players have no .NET installed, each exe finds runtime\ relative to itself
    $runtimeFromApp = [IO.Path]::GetRelativePath($target, $runtime)
    $publishArgs = @(
        'publish', (Join-Path $TmwRoot $project),
        '-c', 'Release', '-r', 'win-x64', '--no-self-contained',
        '-p:UseAppHost=true', '-p:AppHostDotNetSearch=AppRelative', "-p:AppHostRelativeDotNet=$runtimeFromApp",
        '-p:DebugType=none', '-p:SatelliteResourceLanguages=en',
        '--artifacts-path', $buildArtifacts, '-o', $target, '--nologo', '-v', 'quiet'
    )
    if ($retarget) {
        # RIN targets net8.0 and PIN net9.0, the package only has the .NET 10 runtime
        $publishArgs += "-p:BeforeTargetFrameworkInferenceTargets=$(Join-Path $PSScriptRoot 'net10.targets')"
    }
    & dotnet @publishArgs
}

if (Test-Path $package) {
    Remove-Item $package -Recurse -Force
}
New-Item -ItemType Directory -Force $server, $cache | Out-Null

# The ASP.NET Core zip also has Microsoft.NETCore.App and dotnet.exe, so one download covers every app
$releases = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json'
$release = $releases.releases | Where-Object { $_.'release-version' -eq $DotnetVersion }
if (-not $release) {
    throw ".NET $DotnetVersion isn't in the release metadata"
}
$runtimeFile = $release.'aspnetcore-runtime'.files | Where-Object { $_.name -eq 'aspnetcore-runtime-win-x64.zip' }
$runtimeZip = Join-Path $cache "aspnetcore-runtime-$DotnetVersion-win-x64.zip"
if (-not (Test-Path $runtimeZip)) {
    Write-Host "Downloading the ASP.NET Core runtime $DotnetVersion"
    Invoke-WebRequest $runtimeFile.url -OutFile "$runtimeZip.part"
    Move-Item "$runtimeZip.part" $runtimeZip
}
if ((Get-FileHash $runtimeZip -Algorithm SHA512).Hash -ne $runtimeFile.hash) {
    Remove-Item $runtimeZip
    throw "The ASP.NET Core runtime $DotnetVersion doesn't match the hash in the release metadata"
}
Expand-Archive $runtimeZip $runtime

Publish 'Calldown\src\Calldown.Launcher\Calldown.Launcher.csproj' $package $false
foreach ($app in $apps) {
    Publish $app.Project (Join-Path $server $app.Name) $app.Retarget
}

# They hold a developer's connection strings and URLs
Get-ChildItem $server -Recurse -Include 'appsettings.Local.json', 'appsettings.Development.json' | Remove-Item -Force

# Calldown.DbSetup finds them through Calldown__RinSqlPath
$rinSql = Join-Path $server 'rin-sql'
New-Item -ItemType Directory -Force (Join-Path $rinSql 'Data') | Out-Null
Copy-Item (Join-Path $TmwRoot 'RIN.WebAPI\sql\webapi_schema.sql') $rinSql
Copy-Item (Join-Path $TmwRoot 'RIN.WebAPI\sql\Data\*.sql') (Join-Path $rinSql 'Data')

# Which server this is, the launcher compares it with the newest release's. The runtime is major.minor, the apps roll
# forward to any patch of it
$stackManifest = [ordered]@{
    version = $version
    contract = [int]$contract
    runtime = ($DotnetVersion -split '\.')[0..1] -join '.'
    built = (Get-Date).ToUniversalTime().ToString('o')
    commits = [ordered]@{
        Calldown = (git -C $calldown rev-parse HEAD)
        PIN = (git -C (Join-Path $TmwRoot 'PIN') rev-parse HEAD)
        'RIN.WebAPI' = (git -C (Join-Path $TmwRoot 'RIN.WebAPI') rev-parse HEAD)
        SDBrowser = (git -C (Join-Path $TmwRoot 'SDBrowser') rev-parse HEAD)
    }
}
$stackManifest | ConvertTo-Json | Set-Content (Join-Path $server 'stack.json') -Encoding utf8

$pgZip = Join-Path $cache "postgresql-$PostgresVersion-windows-x64-binaries.zip"
if (-not (Test-Path $pgZip)) {
    Write-Host "Downloading PostgreSQL $PostgresVersion"
    Invoke-WebRequest "https://get.enterprisedb.com/postgresql/postgresql-$PostgresVersion-windows-x64-binaries.zip" -OutFile "$pgZip.part"
    Move-Item "$pgZip.part" $pgZip
}
$pgHash = (Get-FileHash $pgZip -Algorithm SHA256).Hash
if ($pgHash -ne $PostgresSha256) {
    Remove-Item $pgZip
    throw "PostgreSQL $PostgresVersion has the SHA-256 $pgHash, expected $PostgresSha256"
}

$pgUnpacked = Join-Path $cache "postgresql-$PostgresVersion"
if (-not (Test-Path $pgUnpacked)) {
    Expand-Archive $pgZip $pgUnpacked
}
$pgSource = Join-Path $pgUnpacked 'pgsql'
$pgTarget = Join-Path $package 'postgres'
New-Item -ItemType Directory -Force $pgTarget | Out-Null
foreach ($item in 'bin', 'lib', 'share', 'server_license.txt') {
    Copy-Item (Join-Path $pgSource $item) $pgTarget -Recurse
}

# The launcher only runs initdb and pg_ctl, the rest is for backups. The DLLs come from dumpbin /dependents
$pgBin = @(
    'initdb.exe', 'pg_ctl.exe', 'postgres.exe', 'pg_isready.exe', 'psql.exe', 'pg_dump.exe', 'pg_restore.exe',
    'libpq.dll', 'libintl-9.dll', 'libiconv-2.dll', 'libwinpthread-1.dll',
    'icuuc77.dll', 'icuin77.dll', 'icudt77.dll',
    'libssl-3-x64.dll', 'libcrypto-3-x64.dll', 'liblz4.dll', 'libzstd.dll',
    'libxml2.dll', 'libxslt.dll', 'zlib1.dll'
)
Get-ChildItem "$pgTarget\bin" -File | Where-Object { $_.Name -notin $pgBin } | Remove-Item -Force
foreach ($dll in $pgBin | Where-Object { $_ -like '*.dll' }) {
    if (-not (Test-Path "$pgTarget\bin\$dll")) {
        throw "$dll is missing in PostgreSQL $PostgresVersion, check the DLL list against dumpbin /dependents"
    }
}

# plperl, plpython3 and pltcl load a Perl, Python or Tcl that players don't have
Remove-Item "$pgTarget\lib\pgxs", "$pgTarget\lib\pkgconfig" -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem "$pgTarget\lib" -File | Where-Object {
    $_.Extension -ne '.dll' -or $_.Name -match '^(plperl|plpython3|pltcl)\.dll$|_plperl|_plpython3'
} | Remove-Item -Force

# Postgres logs in English without share\locale
Remove-Item "$pgTarget\share\doc", "$pgTarget\share\locale" -Recurse -Force -ErrorAction SilentlyContinue

# From the building PC, EDB's binaries need the VC++ runtime and players may not have it installed
foreach ($dll in 'vcruntime140.dll', 'vcruntime140_1.dll', 'msvcp140.dll') {
    Copy-Item (Join-Path ([Environment]::SystemDirectory) $dll) "$pgTarget\bin"
}

# Which commits a package was built from, nothing in the launcher reads it
function Commit([string] $repo) {
    $path = Join-Path $TmwRoot $repo
    [ordered]@{
        commit = (git -C $path rev-parse HEAD)
        branch = (git -C $path branch --show-current)
        dirty = [bool](git -C $path status --porcelain --untracked-files=no)
    }
}
$versions = [ordered]@{
    built = (Get-Date).ToUniversalTime().ToString('o')
    Calldown = Commit 'Calldown'
    PIN = Commit 'PIN'
    'RIN.WebAPI' = Commit 'RIN.WebAPI'
    SDBrowser = Commit 'SDBrowser'
    PostgreSQL = $PostgresVersion
    '.NET' = $DotnetVersion
}
$versions | ConvertTo-Json | Set-Content (Join-Path $package 'versions.json') -Encoding utf8

$size = (Get-ChildItem $package -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Package in {0}, {1:N0} MB" -f $package, $size)

if ($Zip) {
    $zipPath = Join-Path $Output "Calldown-$version-win-x64.zip"
    if (Test-Path $zipPath) {
        Remove-Item $zipPath
    }
    Compress-Archive $package $zipPath -CompressionLevel Optimal
    Write-Host "Zipped into $zipPath"

    # The server folder's content at the zip's root, the launcher unpacks it into a folder of its own
    $stackZipName = "Calldown-stack-$version-win-x64.zip"
    $stackZip = Join-Path $Output $stackZipName
    if (Test-Path $stackZip) {
        Remove-Item $stackZip
    }
    Compress-Archive (Join-Path $server '*') $stackZip -CompressionLevel Optimal
    $stackManifest.zip = $stackZipName
    $stackManifest.size = (Get-Item $stackZip).Length
    $stackManifest.sha256 = (Get-FileHash $stackZip -Algorithm SHA256).Hash
    $stackManifest | ConvertTo-Json | Set-Content (Join-Path $Output "Calldown-stack-$version-win-x64.json") -Encoding utf8
    Write-Host ("Zipped the server into {0}, {1:N0} MB" -f $stackZip, ($stackManifest.size / 1MB))
}
