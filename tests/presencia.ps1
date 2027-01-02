# El icono de Axentra junto al reloj: sale siempre que está funcionando, la abre y la cierra, y no se pierde al reiniciarse el Explorador.
param([string]$exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace P -Name Api -MemberDefinition @'
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string kind, string title);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
'@
[P.Api]::SetProcessDPIAware() | Out-Null
$exe = (Resolve-Path $exe).Path; $size = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize; $data = "$env:LOCALAPPDATA/Axentra"; $log = "$data/registro.txt"; $problems = @(); $tip = 'Axentra está activo'
New-Item -ItemType Directory -Force $data | Out-Null; Remove-Item $log -ErrorAction SilentlyContinue
function Save-Shot($name) {
  $image = [System.Drawing.Bitmap]::new($size.Width, $size.Height); [System.Drawing.Graphics]::FromImage($image).CopyFromScreen(0, 0, 0, 0, $image.Size)
  $stream = [IO.MemoryStream]::new(); $image.Save($stream, [System.Drawing.Imaging.ImageFormat]::Jpeg); Write-Host "IMAGEN $name $([Convert]::ToBase64String($stream.ToArray()))"; $image.Dispose()
}
$auto = [System.Windows.Automation.AutomationElement]; $every = [System.Windows.Automation.Condition]::TrueCondition
function Click-Part($part, [switch]$right) {
  $r = $part.Current.BoundingRectangle; [P.Api]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 900 # que salga su nombre, que no tiene que estorbar
  $press = if ($right) { 8, 16 } else { 2, 4 }; [P.Api]::mouse_event($press[0], 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [P.Api]::mouse_event($press[1], 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 1500
}
function Get-Parts($kind, $title) { $window = [P.Api]::FindWindowW($kind, $title); if ($window -eq [IntPtr]::Zero) { return @() }; @($auto::FromHandle($window).FindAll('Descendants', $every)) }
# El icono de Windows, a la vista o dentro de los ocultos: entonces los abre.
function Find-Icon {
  $shown = @(Get-Parts 'Shell_TrayWnd' ([NullString]::Value) | Where-Object { $_.Current.Name -like "*$tip*" })[0]; if ($shown) { return $shown }
  $flyout = [P.Api]::FindWindowW('TopLevelWindowForOverflowXamlIsland', [NullString]::Value)
  if ($flyout -eq [IntPtr]::Zero -or -not [P.Api]::IsWindowVisible($flyout)) {
    $arrow = @(Get-Parts 'Shell_TrayWnd' ([NullString]::Value) | Where-Object { $_.Current.AutomationId -eq 'SystemTrayIcon' } | Sort-Object { $_.Current.BoundingRectangle.X })[0]; if (-not $arrow) { return }; Click-Part $arrow
  }
  @(Get-Parts 'TopLevelWindowForOverflowXamlIsland' ([NullString]::Value) | Where-Object { $_.Current.Name -like "*$tip*" })[0]
}
function Close-Hidden { [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); [P.Api]::SetCursorPos(300, 300) | Out-Null; Start-Sleep 1 }
function Find-Row($text) { foreach ($window in $auto::RootElement.FindAll('Children', $every)) { $row = $window.FindFirst('Descendants', [System.Windows.Automation.PropertyCondition]::new($auto::NameProperty, $text)); if ($row -and $window.Current.ProcessId -in @(Get-Process Axentra -ErrorAction SilentlyContinue).Id) { return $row } } }
function Get-Open { @(Get-Process Axentra -ErrorAction SilentlyContinue) }
function Get-Windows { @(Get-Open | Where-Object MainWindowTitle -eq 'Axentra') }
function Wait-For($what, $seconds = 12) { $clock = [Diagnostics.Stopwatch]::StartNew(); while ($clock.Elapsed.TotalSeconds -lt $seconds) { if (& $what) { return $true }; Start-Sleep -Milliseconds 300 }; $false }
function Save-Options($dock) { $dock | ConvertTo-Json | Set-Content "$data/dock.json"; @{ Enabled = $true } | ConvertTo-Json | Set-Content "$data/lanzador.json" }

Get-Open | Stop-Process -Force; (New-Object -ComObject Shell.Application).MinimizeAll()
# Solo la ventana, sin nada en segundo plano: lleva el icono mientras está abierta.
$p = Start-Process $exe -ArgumentList '--page', 'ajustes' -PassThru; Start-Sleep 10; $icon = Find-Icon; Save-Shot 'ventana'; Write-Host "MEDIDA solo la ventana: icono '$($icon.Current.Name)'"; if (-not $icon) { $problems += 'Con la ventana abierta no sale el icono' }
Close-Hidden; $p.CloseMainWindow() | Out-Null; if (-not $p.WaitForExit(8000)) { $problems += 'La ventana no se cierra'; $p.Kill() }

# Solo el lanzador, sin nada de Apariencia: no hay nada a la vista, pero el icono dice que está funcionando.
Save-Options @{ Enabled = $false }; Start-Process $exe -ArgumentList '--dock'; Start-Sleep 10
$icon = Find-Icon; Save-Shot 'fondo'; Write-Host "MEDIDA en segundo plano: icono '$($icon.Current.Name)'"
if (-not $icon) { $problems += 'En segundo plano no sale el icono' } else {
  Click-Part $icon; $came = Wait-For { (Get-Windows).Count -eq 1 }; Start-Sleep 4; Write-Host "MEDIDA clic: abre la ventana $came"; if (-not $came) { $problems += 'El icono no abre Axentra' }
  # Otro clic trae la misma, y no sale otro icono por tener además la ventana.
  $icon = Find-Icon; Click-Part $icon; Start-Sleep 5; $many = (Get-Windows).Count; $twice = @((Get-Parts 'TopLevelWindowForOverflowXamlIsland' ([NullString]::Value)) + (Get-Parts 'Shell_TrayWnd' ([NullString]::Value)) | Where-Object { $_.Current.Name -like "*$tip*" -and $_.Current.AutomationId -eq 'NotifyItemIcon' }).Count
  Write-Host "MEDIDA otro clic: $many ventanas, $twice iconos"; if ($many -ne 1) { $problems += "Otro clic deja $many ventanas" }; if ($twice -gt 1) { $problems += 'Salen dos iconos' }
}
Close-Hidden; Get-Process explorer | Stop-Process -Force; Start-Sleep 12; if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer; Start-Sleep 10 }
$icon = Find-Icon; Save-Shot 'explorador'; Write-Host "MEDIDA tras reiniciar el Explorador: icono '$($icon.Current.Name)'"
if (-not $icon) { $problems += 'El icono se pierde al reiniciarse el Explorador' } else {
  Click-Part $icon -right; Save-Shot 'menu'; $row = Find-Row 'Cerrar Axentra'; Write-Host "MEDIDA menú: cerrar $([bool]$row), abrir $([bool](Find-Row 'Abrir Axentra'))"
  if (-not $row) { $problems += 'El icono no tiene menú' } else { Click-Part $row; $gone = Wait-For { (Get-Open).Count -eq 0 } 20; Write-Host "MEDIDA cerrar del todo: $gone"; if (-not $gone) { $problems += 'Cerrar Axentra deja algo abierto' } }
}
Close-Hidden; Get-Open | Stop-Process -Force

# Con la barra de cristal: sale el primero en «Programas activos» y hace lo mismo.
function Open-Active {
  $button = @(Get-Parts ([NullString]::Value) 'Barra de Axentra' | Where-Object { $_.Current.Name -eq 'Programas activos' -and $_.Current.BoundingRectangle.Width -gt 4 })[0]; if (-not $button) { return }; Click-Part $button
  @(Get-Parts ([NullString]::Value) 'Programas activos' | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.Name -notin 'Elegir', 'Listo' })
}
Save-Options @{ Enabled = $true; Style = 'barra'; HasTaskbarPins = $true; Pinned = @('C:\Windows\explorer.exe') }; Start-Process $exe -ArgumentList '--dock'; Start-Sleep 24
$rows = @(Open-Active); Save-Shot 'programas-activos'; Write-Host "MEDIDA programas activos: $(@($rows | ForEach-Object { $_.Current.Name }) -join ' / ')"
if (-not $rows -or $rows[0].Current.Name -ne 'Axentra') { $problems += 'Axentra no sale en «Programas activos»' } else {
  Click-Part $rows[0]; $came = Wait-For { (Get-Windows).Count -eq 1 }; Start-Sleep 4; Save-Shot 'abierta'; Write-Host "MEDIDA desde «Programas activos»: abre la ventana $came"; if (-not $came) { $problems += '«Programas activos» no abre Axentra' }
  $rows = @(Open-Active); if ($rows) { Click-Part $rows[0] -right; Start-Sleep 2; Save-Shot 'menu-barra'; $row = Find-Row 'Cerrar Axentra' }
  if (-not $row) { $problems += 'En «Programas activos» no sale su menú' } else {
    Click-Part $row; $gone = Wait-For { (Get-Open).Count -eq 0 } 20; Start-Sleep 2; $bar = [P.Api]::IsWindowVisible([P.Api]::FindWindowW('Shell_TrayWnd', [NullString]::Value)); Save-Shot 'cerrada'
    Write-Host "MEDIDA cerrar desde la barra: $gone, vuelve la de Windows $bar"; if (-not $gone -or -not $bar) { $problems += 'Al cerrar desde la barra no queda todo como estaba' }
  }
}
Get-Open | Stop-Process -Force; Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "REGISTRO $_" }
if (Select-String -Path $log -Pattern 'Error' -CaseSensitive -ErrorAction SilentlyContinue) { $problems += 'Hay errores en el registro' }
if ($problems) { throw ($problems -join '; ') }
