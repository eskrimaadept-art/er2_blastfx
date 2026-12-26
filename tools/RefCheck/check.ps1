# Confirms every game/Unity/BepInEx member the plugin calls exists and is usable in the installed build.
param([string]$Dll, [string]$Bep)
Add-Type -Path "$Bep\core\Mono.Cecil.dll"
$res = New-Object Mono.Cecil.DefaultAssemblyResolver
foreach ($d in "$Bep\core","$Bep\interop","$Bep\..\dotnet") { $res.AddSearchDirectory($d) }
$rp = New-Object Mono.Cecil.ReaderParameters; $rp.AssemblyResolver = $res
$m = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($Dll, $rp).MainModule
$ok = 0; $bad = 0
foreach ($r in $m.GetMemberReferences()) {
  $d = $null; try { $d = $r.Resolve() } catch {}
  if ($null -eq $d) { $bad++; "MISSING  $($r.FullName)"; continue }
  $u = $false; if ($d -is [Mono.Cecil.MethodDefinition] -and $d.HasBody) { foreach ($i in $d.Body.Instructions) { if ($i.Operand -is [string] -and $i.Operand -match 'unstrip') { $u = $true } } }
  if ($u) { $bad++; "STRIPPED $($r.FullName)" } else { $ok++ }
}
"References OK: $ok, problems: $bad"
