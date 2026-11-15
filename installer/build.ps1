[CmdletBinding()]
param([string]$IsccPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'Teleprompter\Teleprompter.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project
$version = [string]($projectXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)

if (-not $IsccPath) {
    $candidates = @(
        (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe')
    )
    $IsccPath = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $IsccPath) { throw 'Install Inno Setup 7 or supply -IsccPath.' }

# A new staging directory prevents saved documents, browser profiles or stale
# binaries from previous builds from being included in the installer.
$publish = Join-Path $root ('artifacts\publish-' + [guid]::NewGuid().ToString('N'))
$prerequisites = Join-Path $root 'artifacts\prerequisites'
New-Item -ItemType Directory -Force -Path $publish, $prerequisites | Out-Null
& dotnet publish $project -c Release -r win-x64 --self-contained true -o $publish -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }

Copy-Item -LiteralPath (Join-Path $root 'LICENSE'), (Join-Path $root 'README.md'), (Join-Path $root 'THIRD-PARTY-NOTICES.txt') -Destination $publish
Copy-Item -LiteralPath (Join-Path $root 'third-party-licenses'), (Join-Path $root 'docs') -Destination $publish -Recurse

# Include the notices from the exact .NET runtime packs used by this build.
$assets = Get-Content -LiteralPath (Join-Path $root 'Teleprompter\obj\project.assets.json') -Raw | ConvertFrom-Json
$config = Get-Content -LiteralPath (Join-Path $publish 'Teleprompter.runtimeconfig.json') -Raw | ConvertFrom-Json
foreach ($framework in $config.runtimeOptions.includedFrameworks) {
    $package = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
    $pack = $null
    foreach ($cache in $assets.packageFolders.PSObject.Properties.Name) {
        $candidate = Join-Path $cache ($package + '\' + $framework.version)
        if (Test-Path -LiteralPath $candidate) { $pack = $candidate; break }
    }
    if (-not $pack) { throw "Runtime license folder not found for $package." }
    $dest = Join-Path $publish ('third-party-licenses\' + $package + '-' + $framework.version)
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    Get-ChildItem -LiteralPath $pack -File | Where-Object { $_.Name -match 'LICENSE|NOTICE' } | Copy-Item -Destination $dest
}

$bootstrapper = Join-Path $prerequisites 'MicrosoftEdgeWebview2Setup.exe'
Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrapper
$signature = Get-AuthenticodeSignature -LiteralPath $bootstrapper
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
    throw 'The WebView2 bootstrapper does not have a valid Microsoft signature.'
}
& $IsccPath "/DAppVersion=$version" "/DPublishDir=$publish" (Join-Path $PSScriptRoot 'Tele-Prompter.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$setup = Join-Path $root "artifacts\installer\Tele-Prompter-Setup-$version-win-x64.exe"
$hash = Get-FileHash -LiteralPath $setup -Algorithm SHA256
($hash.Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($setup)) | Set-Content -LiteralPath ($setup + '.sha256') -Encoding ascii
Write-Output "Installer: $setup"
