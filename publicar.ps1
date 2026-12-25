# Crea dist/Axentra/Axentra.exe: un solo archivo que no necesita instalar .NET.
# Sin comprimir: pesa el doble, pero abierto gasta unos 25 MB menos de memoria.
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot/src/Axentra" -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -o "$PSScriptRoot/dist/Axentra"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item "$PSScriptRoot/dist/Axentra/*.pdb" -ErrorAction SilentlyContinue
