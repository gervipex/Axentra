# Crea dist/Axentra/Axentra.exe: un solo archivo que no necesita instalar .NET.
# Sin comprimir: pesa más, pero abierto gasta unos 25 MB menos de memoria.
# Se quita de .NET lo que no se usa y el resto va ya traducido al procesador, para que abra antes.
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot/src/Axentra" -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:PublishTrimmed=true -p:TrimMode=partial -p:PublishReadyToRun=true `
  -p:BuiltInComInteropSupport=true `
  -p:DebugType=none -o "$PSScriptRoot/dist/Axentra"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Remove-Item "$PSScriptRoot/dist/Axentra/*.pdb" -ErrorAction SilentlyContinue
