param([Parameter(Mandatory)][string]$Original,[Parameter(Mandatory)][string]$Scratch)
$ErrorActionPreference="Stop"
$root=Split-Path $PSScriptRoot
$Scratch=[IO.Path]::GetFullPath($Scratch)
New-Item $Scratch -ItemType Directory -Force | Out-Null
function Get-ConquerorsSection([string]$Code,[string]$First,[string]$Last){
    $start=$Code.IndexOf($First,[StringComparison]::Ordinal)
    $end=$Code.IndexOf($Last,$start,[StringComparison]::Ordinal)
    if($start -lt 0 -or $end -lt 0){throw "section not found $First"}
    return $Code.Substring($start,$end-$start)
}
$core=Get-Content "$Original\ConquerorsCore.cs" -Raw
$plan=Get-Content "$Original\ConquerorsPreplan.cs" -Raw
$constants=Get-ConquerorsSection $core 'private const int ArmySlots' 'private readonly HashSet<string> _logged'
$scoring=Get-ConquerorsSection $core 'private static Unit ToUnit' '#endregion'
$search=Get-ConquerorsSection $core 'private static float Margin' '#endregion'
$slots=Get-ConquerorsSection $plan 'private static bool SameSquad' '#endregion'
$choice=Get-ConquerorsSection $plan 'private static Squad[] Choose' '#endregion'
$limits=Get-ConquerorsSection $plan 'private static readonly Zone SiegeZone' 'private const float SlotNumberHeight'
foreach($file in 'ConquerorsCore','ConquerorsPreplan','ConquerorsAutomate','ConquerorsData','ConquerorsSettings'){
    Copy-Item "$root\$file.cs" $Scratch -Force
}
Copy-Item "$root\Platform\*.cs" $Scratch -Force
Copy-Item "$PSScriptRoot\*.cs" $Scratch -Force
@"
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace Conquerors;
internal static class Reference
{
$constants
$limits
$scoring
$search
$slots
$choice
}
"@ | Set-Content "$Scratch\Reference.cs" -Encoding UTF8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <PlatformTarget>x64</PlatformTarget>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
</Project>
'@ | Set-Content "$Scratch\Compare.csproj"
dotnet run --project "$Scratch\Compare.csproj" -c Release -p:NuGetAudit=false
if($LASTEXITCODE){throw 'Comparison failed'}

