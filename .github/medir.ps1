param($Exe, $Label)
if (-not ('W.Tap' -as [type])) { Add-Type -Namespace W -Name Tap -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte k, byte s, uint f, UIntPtr e); [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y); [DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint a, uint b, IntPtr c, uint d);' }
[W.Tap]::SystemParametersInfoW(0x1043, 0, [IntPtr]1, 0) | Out-Null
function Tap { [W.Tap]::keybd_event(0x5B, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [W.Tap]::keybd_event(0x5B, 0, 2, [UIntPtr]::Zero) }
$data = "$env:LOCALAPPDATA/Axentra"; Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory -Force $data | Out-Null
Set-Content "$data/dock.json" '{ "Enabled": true }'; Set-Content "$data/lanzador.json" '{ "Enabled": true }'
[W.Tap]::SetCursorPos(300, 300) | Out-Null
$p = Start-Process $Exe -ArgumentList $(if ($Label -like 'G*') { '--dock --software' } else { '--dock' }) -PassThru
$mb = { param($when, $cpu)
  $p.Refresh(); $id = $p.Id
  $private = (Get-CimInstance Win32_PerfRawData_PerfProc_Process -Filter "IDProcess=$id").WorkingSetPrivate
  Write-Host ("MEDIDA {0,-14} {1,-16} administrador={2,6:N1} MB  reservada={3,6:N1} MB  total={4,6:N1} MB  hilos={5} {6}" -f $Label, $when, ($private / 1MB), ($p.PrivateMemorySize64 / 1MB), ($p.WorkingSet64 / 1MB), $p.Threads.Count, $cpu) }
Start-Sleep 25
$p.Refresh(); $before = $p.TotalProcessorTime.TotalMilliseconds; Start-Sleep 20; $p.Refresh()
& $mb 'en reposo' ("procesador={0:N2} % de un nucleo" -f (($p.TotalProcessorTime.TotalMilliseconds - $before) / 200))
Tap; Start-Sleep 6; & $mb 'lanzador'
Tap; Start-Sleep 20; & $mb 'tras cerrarlo'
foreach ($i in 1..8) { Tap; Start-Sleep 2; Tap; Start-Sleep 2 }; Start-Sleep 12; & $mb 'tras 8 veces'
$x = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $before = ($p.Refresh(), $p.TotalProcessorTime.TotalMilliseconds)[-1]
foreach ($i in 1..200) { [W.Tap]::SetCursorPos([int]($x.Width / 2 - 100 + $i), $x.Height - 45) | Out-Null; Start-Sleep -Milliseconds 25 }
$p.Refresh(); Write-Host ("MEDIDA {0,-14} raton en el dock  procesador={1:N1} % de un nucleo" -f $Label, (($p.TotalProcessorTime.TotalMilliseconds - $before) / 50))
if ($p.HasExited) { throw 'se ha cerrado' }
Start-Process $Exe -ArgumentList '--desinstalar' -Wait; $p.WaitForExit(8000) | Out-Null; Start-Sleep 2
