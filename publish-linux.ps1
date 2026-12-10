param([string]$Dotnet = 'dotnet', [string]$OutputFolder = (Join-Path $PSScriptRoot 'packages'))
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src/VanBaz.Linux/VanBaz.Linux.csproj'
$version = [string]([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
$output = [IO.Path]::GetFullPath($OutputFolder)
$stage = Join-Path $output ('linux-stage-' + [guid]::NewGuid().ToString('N'))
$archive = Join-Path $output ('VanBaz-' + $version + '-linux-x64.tar.gz')
if (Test-Path -LiteralPath $archive) { throw 'Package exists; choose another output folder.' }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
& $Dotnet publish $project -c Release -r linux-x64 --self-contained false --configfile (Join-Path $PSScriptRoot 'NuGet.Desktop.Config') '-p:UseSharedCompilation=false' '-p:DebugType=None' '-p:DebugSymbols=false' "-p:PathMap=$PSScriptRoot=/_/VanBaz" -o $stage --nologo -nr:false
if ($LASTEXITCODE -ne 0) { throw 'Linux build failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README-LINUX.md') -Destination $stage
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'third-party/linux') -Destination (Join-Path $stage 'ThirdPartyNotices') -Recurse
& $Dotnet (Join-Path $stage 'VanBaz.dll') --pack-linux $stage $archive
if ($LASTEXITCODE -ne 0) { throw 'Linux package failed.' }
[pscustomobject]@{ Archive=$archive; Megabytes=[Math]::Round((Get-Item -LiteralPath $archive).Length/1MB,1); Sha256=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant(); Folder=$stage }
