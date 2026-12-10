#!/usr/bin/env bash
set -euo pipefail
vanbaz_root="$(cd -- "$(dirname -- "$0")" && pwd -P)"
vanbaz_dotnet="${VANBAZ_DOTNET:-dotnet}"
vanbaz_project="$vanbaz_root/src/VanBaz.Linux/VanBaz.Linux.csproj"
vanbaz_version="$(sed -n 's/.*<Version>\([^<]*\)<\/Version>.*/\1/p' "$vanbaz_project")"
vanbaz_output="${1:-$vanbaz_root/packages}"
mkdir -p -- "$vanbaz_output"
vanbaz_output="$(cd -- "$vanbaz_output" && pwd -P)"
vanbaz_stage="$(mktemp -d "$vanbaz_output/linux-stage-XXXXXXXX")"
vanbaz_archive="$vanbaz_output/VanBaz-$vanbaz_version-linux-x64.tar.gz"
if [[ -e "$vanbaz_archive" ]]; then printf '%s\n' 'Package exists; choose another output folder.' >&2; exit 1; fi
"$vanbaz_dotnet" publish "$vanbaz_project" -c Release -r linux-x64 --self-contained false --configfile "$vanbaz_root/NuGet.Desktop.Config" -p:UseSharedCompilation=false -p:DebugType=None -p:DebugSymbols=false "-p:PathMap=$vanbaz_root=/_/VanBaz" -o "$vanbaz_stage" --nologo -nr:false
cp -- "$vanbaz_root/README-LINUX.md" "$vanbaz_stage/README-LINUX.md"
cp -R -- "$vanbaz_root/third-party/linux" "$vanbaz_stage/ThirdPartyNotices"
"$vanbaz_dotnet" "$vanbaz_stage/VanBaz.dll" --pack-linux "$vanbaz_stage" "$vanbaz_archive"
printf '%s\n' "$vanbaz_archive" "$vanbaz_archive.sha256"
