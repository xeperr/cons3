param([Parameter(Mandatory)][string]$Sdk,[Parameter(Mandatory)][string]$Build)
$ErrorActionPreference='Stop'
$Sdk=(Resolve-Path $Sdk).Path
$Build=(Resolve-Path $Build).Path
$temporary=Join-Path $Build ("smoke-"+[guid]::NewGuid().ToString("N"))
New-Item $temporary -ItemType Directory|Out-Null
Copy-Item "$Build\Plugins\Conquerors\*.dll","$Build\Plugins\Conquerors\*.json" $temporary
Push-Location "$Build\native"
try {
  $objects=Get-ChildItem imgui*.obj | ForEach-Object FullName
  & cl.exe /nologo /std:c++20 /utf-8 /EHsc /O2 /MD /DNDEBUG /DUNICODE /D_UNICODE /DNOMINMAX /D_CRT_SECURE_NO_WARNINGS "/I$Sdk" "$PSScriptRoot\Smoke.cpp" @objects /Fe:smoke.exe /link user32.lib shell32.lib advapi32.lib ole32.lib
  if($LASTEXITCODE){throw 'Smoke test build failed'}
  & .\smoke.exe $temporary
  if($LASTEXITCODE){throw 'Smoke test failed'}
} finally {Pop-Location}
