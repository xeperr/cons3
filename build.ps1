param([Parameter(Mandatory)][string]$Sdk,[string]$Destination="$PSScriptRoot\build")
$ErrorActionPreference='Stop'
$Sdk=(Resolve-Path $Sdk).Path
$dest=[IO.Path]::GetFullPath("$Destination\Plugins\Conquerors")
$obj=[IO.Path]::GetFullPath("$Destination\native")
New-Item $dest,$obj -ItemType Directory -Force | Out-Null
if(!(Test-Path "$Sdk\plugin_sdk\PluginSDK.h")){throw 'Sdk must point to the POEFixer directory inside ExamplePlugin'}
$dotnet=Split-Path (Get-Command dotnet.exe).Source
$hostdir=Get-ChildItem "$dotnet\packs\Microsoft.NETCore.App.Host.win-x64" -Directory -Filter '10.0.*' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1
if(!$hostdir){throw 'x64 .NET 10 SDK required'}
$headers="$($hostdir.FullName)\runtimes\win-x64\native"
$imgui="$Sdk\imgui"
Push-Location $obj
try {
  $common=@('/nologo','/std:c++20','/EHsc','/utf-8','/MD','/O2','/DNDEBUG','/DUNICODE','/D_UNICODE','/DNOMINMAX','/D_CRT_SECURE_NO_WARNINGS',"/I$Sdk","/I$headers")
  & cl.exe @common /DPLUGIN_EXPORTS /LD "$PSScriptRoot\Native\Conquerors.cpp" "$imgui\imgui.cpp" "$imgui\imgui_draw.cpp" "$imgui\imgui_tables.cpp" "$imgui\imgui_widgets.cpp" /link /MACHINE:X64 "/OUT:$dest\Conquerors.dll" "/IMPLIB:$obj\Conquerors.lib" user32.lib shell32.lib advapi32.lib ole32.lib
  if($LASTEXITCODE){throw 'Native build failed'}
  Copy-Item "$headers\nethost.dll" $dest -Force
  & dotnet build "$PSScriptRoot\Conquerors.csproj" -c Release -o $dest -p:NuGetAudit=false
  if($LASTEXITCODE){throw 'Managed build failed'}
} finally {Pop-Location}

