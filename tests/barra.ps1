# La barra de los dos estilos: el orden de sus iconos, la fecha, el aviso del micrófono y «Forzar salida».
param([string]$exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace B -Name Api -MemberDefinition @'
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
  public static int Wide() { return GetSystemMetrics(0); }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
  public struct Spot { public int X, Y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Spot at);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr window, System.Text.StringBuilder text, int size);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  public static string Front() { var text = new System.Text.StringBuilder(200); GetWindowTextW(GetForegroundWindow(), text, 200); return text.ToString(); }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string kind, string title);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
  [ComImport, Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")] class Desks { }
  [ComImport, Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDesks { [PreserveSig] int IsHere(IntPtr window, out bool here); [PreserveSig] int DeskOf(IntPtr window, out Guid desk); }
  public static Guid DeskOf(IntPtr window) { Guid id; ((IDesks)new Desks()).DeskOf(window, out id); return id; }
  public static string TitleAt(int x, int y) { var text = new System.Text.StringBuilder(200); GetWindowTextW(WindowFromPoint(new Spot { X = x, Y = y }), text, 200); return text.ToString(); }
'@
[B.Api]::SetProcessDPIAware() | Out-Null
$size = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize; $data = "$env:LOCALAPPDATA/Axentra"; $log = "$data/registro.txt"; $problems = @()
New-Item -ItemType Directory -Force $data | Out-Null; Remove-Item $log -ErrorAction SilentlyContinue
function Save-Shot($name) {
  $image = [System.Drawing.Bitmap]::new($size.Width, $size.Height); [System.Drawing.Graphics]::FromImage($image).CopyFromScreen(0, 0, 0, 0, $image.Size)
  $stream = [IO.MemoryStream]::new(); $image.Save($stream, [System.Drawing.Imaging.ImageFormat]::Jpeg); Write-Host "IMAGEN $name $([Convert]::ToBase64String($stream.ToArray()))"; $image.Dispose()
}
$byName = [System.Windows.Automation.AutomationElement]::NameProperty; $isButton = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
function Get-Buttons($window) {
  $found = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($byName, $window)); if (-not $found) { return @() }
  @($found.FindAll('Descendants', $isButton) | Where-Object { -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Width -gt 0 } | Sort-Object { $_.Current.BoundingRectangle.X })
}
function Click-Button($button) {
  $r = $button.Current.BoundingRectangle; [B.Api]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null; Start-Sleep -Milliseconds 300
  [B.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 80; [B.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 1500
}
function Find-Row($window, $like) { @(Get-Buttons $window | Where-Object { $_.Current.Name -match $like })[0] }

# Mission Control: las ventanas en vivo, los escritorios de Windows, pasar una ventana a otro y elegir.
function Get-Desks { $k = Get-ItemProperty 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Explorer/VirtualDesktops' -ErrorAction SilentlyContinue; $all = @(); $ids = $k.VirtualDesktopIDs; for ($i = 0; $ids -and $i -lt $ids.Length; $i += 16) { $all += [Guid]::new([byte[]]$ids[$i..($i + 15)]) }; [pscustomobject]@{ All = $all; Now = $(if ($k.CurrentVirtualDesktop) { [Guid]::new([byte[]]$k.CurrentVirtualDesktop) } else { [Guid]::Empty }) } }
function Press-Mission { foreach ($k in 0xA2, 0x26) { [B.Api]::keybd_event($k, 0, $(if ($k -eq 0x26) { 1 } else { 0 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }; foreach ($k in 0x26, 0xA2) { [B.Api]::keybd_event($k, 0, $(if ($k -eq 0x26) { 3 } else { 2 }), [UIntPtr]::Zero) }; Start-Sleep 2 }
function Get-Parts { $w = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($byName, 'Ventanas y escritorios')); if ($w) { @($w.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) } else { @() } }
function Get-Magenta { $image = [System.Drawing.Bitmap]::new($size.Width, $size.Height); [System.Drawing.Graphics]::FromImage($image).CopyFromScreen(0, 0, 0, 0, $image.Size); $l = 99999; $t = 99999; $r = 0; $b = 0; $n = 0
  for ($y = 0; $y -lt $size.Height; $y += 6) { for ($x = 0; $x -lt $size.Width; $x += 6) { $c = $image.GetPixel($x, $y); if ($c.R -gt 230 -and $c.G -lt 40 -and $c.B -gt 230) { $n++; $l = [Math]::Min($l, $x); $r = [Math]::Max($r, $x); $t = [Math]::Min($t, $y); $b = [Math]::Max($b, $y) } } }; $image.Dispose(); [pscustomobject]@{ Count = $n; X = [int](($l + $r) / 2); Y = [int](($t + $b) / 2); Box = "$l,$t,$r,$b" } }
function Test-Mission($style) {
  $form = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Add-Type -AssemblyName PresentationFramework; `$f = [Windows.Window]::new(); `$f.Title = 'Ventana magenta'; `$f.Background = 'Magenta'; `$f.Left = 200; `$f.Top = 160; `$f.Width = 620; `$f.Height = 420; [Windows.Application]::new().Run(`$f)"
  foreach ($i in 1..40) { Start-Sleep -Milliseconds 500; $pink = [B.Api]::FindWindowW([NullString]::Value, 'Ventana magenta'); if ($pink -ne [IntPtr]::Zero) { break } }; Start-Sleep 1; [B.Api]::ShowWindow($pink, 5) | Out-Null; [B.Api]::SetForegroundWindow($pink) | Out-Null; Start-Sleep 2; $before = Get-Magenta
  $clock = [Diagnostics.Stopwatch]::StartNew(); Press-Mission; $front = [B.Api]::Front(); Save-Shot "mission-$style"; $live = Get-Magenta; $first = Get-Desks
  Write-Host "MEDIDA Mission Control ($style): delante '$front'; magenta $($before.Count) en $($before.Box) pasa a $($live.Count) en $($live.Box); escritorios $($first.All.Count)"
  if ($front -ne 'Ventanas y escritorios') { $script:problems += "Ctrl + flecha arriba no abre Mission Control ($style)"; Stop-Process $form; return }
  if ($live.Count -lt 40) { $script:problems += "Mission Control no enseña la ventana en vivo ($style)" }
  # Crear un escritorio, sin salirse del que se ve.
  $plus = @(Get-Parts | Where-Object { $_.Current.Name -eq 'Crear escritorio' })[0]; if ($plus) { Click-Button $plus }; Start-Sleep 3; $two = Get-Desks; Save-Shot "mission-dos-$style"
  Write-Host "MEDIDA crear escritorio ($style): $($first.All.Count) pasan a $($two.All.Count); se ve el $([Array]::IndexOf($two.All, $two.Now) + 1); delante '$([B.Api]::Front())'"
  if ($two.All.Count -ne [Math]::Max(1, $first.All.Count) + 1) { $script:problems += "No se crea el escritorio ($style)" }
  else {
    # Arrastrar la ventana hasta él.
    $spot = Get-Magenta; $target = @(Get-Parts | Where-Object { $_.Current.ClassName -eq 'TextBox' -and $_.Current.BoundingRectangle.Width -gt 0 } | Sort-Object { $_.Current.BoundingRectangle.X })[-1]; $r = $target.Current.BoundingRectangle; $to = @([int]($r.X + $r.Width / 2), [int]($r.Y - 25))
    [B.Api]::SetCursorPos($spot.X, $spot.Y) | Out-Null; Start-Sleep -Milliseconds 400; [B.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); foreach ($i in 1..12) { [B.Api]::SetCursorPos([int]($spot.X + ($to[0] - $spot.X) * $i / 12), [int]($spot.Y + ($to[1] - $spot.Y) * $i / 12)) | Out-Null; Start-Sleep -Milliseconds 40 }
    Start-Sleep -Milliseconds 300; Save-Shot "mission-arrastrar-$style"; [B.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 5; $desk = [B.Api]::DeskOf($pink); $now = Get-Desks; Save-Shot "mission-pasada-$style"
    Write-Host "MEDIDA pasar la ventana ($style): del $([Array]::IndexOf($two.All, $two.Now) + 1) al $([Array]::IndexOf($two.All, $desk) + 1); a la vista $([B.Api]::IsWindowVisible($pink)); se ve el $([Array]::IndexOf($now.All, $now.Now) + 1); delante '$([B.Api]::Front())'"
    if ($desk -ne $two.All[-1]) { $script:problems += "La ventana no pasa al otro escritorio ($style)" }; if (-not [B.Api]::IsWindowVisible($pink)) { $script:problems += "La ventana se queda escondida ($style)" }
    # Ir a ese escritorio: Mission Control sigue puesto y enseña lo que hay allí.
    [B.Api]::SetCursorPos($to[0], $to[1]) | Out-Null; Start-Sleep -Milliseconds 300; [B.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [B.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 4; $there = Get-Desks; $seen = Get-Magenta; Save-Shot "mission-otro-$style"
    Write-Host "MEDIDA ir al otro ($style): se ve el $([Array]::IndexOf($there.All, $there.Now) + 1); magenta $($seen.Count); delante '$([B.Api]::Front())'"
    if ($there.Now -ne $there.All[-1]) { $script:problems += "No se pasa al otro escritorio ($style)" }; if ($seen.Count -lt 40) { $script:problems += "En el otro escritorio no sale su ventana ($style)" }
    # Quitarlo: la ventana vuelve al de al lado.
    [B.Api]::SetCursorPos($to[0], $to[1]) | Out-Null; Start-Sleep -Milliseconds 500; $remove = @(Get-Parts | Where-Object { $_.Current.Name -like 'Quitar *' } | Sort-Object { $_.Current.BoundingRectangle.X })[-1]; if ($remove) { Click-Button $remove }; Start-Sleep 4; $end = Get-Desks
    Write-Host "MEDIDA quitar escritorio ($style): quedan $($end.All.Count); la ventana está en el $([Array]::IndexOf($end.All, [B.Api]::DeskOf($pink)) + 1); delante '$([B.Api]::Front())'"; if ($end.All.Count -ne $two.All.Count - 1) { $script:problems += "No se quita el escritorio ($style)" }
  }
  # Un clic en la ventana la trae delante y la deja donde estaba.
  $spot = Get-Magenta; if ($spot.Count -gt 0) { [B.Api]::SetCursorPos($spot.X, $spot.Y) | Out-Null; Start-Sleep -Milliseconds 400; [B.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [B.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2 }; $after = Get-Magenta; Save-Shot "mission-elegida-$style"
  Write-Host "MEDIDA elegir ($style): delante '$([B.Api]::Front())'; magenta $($after.Count) en $($after.Box)"; if ([B.Api]::Front() -ne 'Ventana magenta') { $script:problems += "Elegir una ventana no la trae delante ($style)" }; if ($after.Box -ne $before.Box) { $script:problems += "La ventana no vuelve a su sitio ($style)" }
  Press-Mission; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; $front = [B.Api]::Front(); Write-Host "MEDIDA Escape ($style): delante '$front'"; if ($front -ne 'Ventana magenta') { $script:problems += "Escape no cierra Mission Control ($style)" }
  Stop-Process $form -Force; Start-Sleep 1; if ($map) { [B.Api]::SetForegroundWindow($map.MainWindowHandle) | Out-Null }
}

Get-Process Axentra -ErrorAction SilentlyContinue | Stop-Process -Force; (New-Object -ComObject Shell.Application).MinimizeAll()
# Los materiales de Apariencia cambian la barra, el dock y los paneles, y «Como ahora» los deja como estaban. En «Programas activos» se elige cuáles salen.
function Set-Material($kind) { $s = Get-Content "$data/dock.json" -Raw | ConvertFrom-Json; $s | Add-Member Material @{ Kind = $kind; Everywhere = $true } -Force; $s | ConvertTo-Json -Depth 5 | Set-Content "$data/dock.json"; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 3 }
function Get-Strip($style) { $image = [System.Drawing.Bitmap]::new(40, 12); $y = if ($style -eq 'mac') { 9 } else { $size.Height - 20 }; $x = if ($style -eq 'mac') { [int]($size.Width / 2) } else { 250 }; [System.Drawing.Graphics]::FromImage($image).CopyFromScreen($x, $y, 0, 0, $image.Size); $sum = 0; for ($i = 0; $i -lt 40; $i += 4) { $c = $image.GetPixel($i, 6); $sum += ($c.R + $c.G + $c.B) / 30 }; $image.Dispose(); [int]$sum }
function Test-Material($style) {
  [B.Api]::SetCursorPos(300, 400) | Out-Null; Start-Sleep 1; $first = Get-Strip $style; $light = @{}
  foreach ($kind in 'claro', 'oscuro', 'liso', 'ahora') {
    Set-Material $kind; $light[$kind] = Get-Strip $style; $button = Find-Row 'Barra de Axentra' '^Programas activos'; if ($button) { Click-Button $button }; Save-Shot "material-$kind-$style"
    if ($kind -eq 'ahora' -and $button) {
      $choose = Find-Row 'Programas activos' '^Elegir$'; if (-not $choose) { $script:problems += "El panel no deja elegir ($style)"; continue }
      Click-Button $choose; $row = Find-Row 'Programas activos' ', se ve$'; $name = $row.Current.Name; Click-Button $row; Save-Shot "elegir-$style"; $off = [bool](Find-Row 'Programas activos' ', no se ve$'); $kept = @((Get-Content "$data/dock.json" -Raw | ConvertFrom-Json).HiddenTray).Count
      Click-Button (Find-Row 'Programas activos' '^Listo$'); $left = @(Get-Buttons 'Programas activos' | ForEach-Object { $_.Current.Name }); Save-Shot "elegidos-$style"; $isGone = ($name -replace ', se ve$') -notin $left
      Click-Button (Find-Row 'Programas activos' '^Elegir$'); Click-Button (Find-Row 'Programas activos' ', no se ve$'); Click-Button (Find-Row 'Programas activos' '^Listo$'); $isBack = ($name -replace ', se ve$') -in @(Get-Buttons 'Programas activos' | ForEach-Object { $_.Current.Name })
      Write-Host "MEDIDA elegir programas ($style): $name, apagado $off, guardados $kept, se va $isGone, vuelve $isBack"; if (-not $off -or $kept -ne 1 -or -not $isGone -or -not $isBack) { $script:problems += "Elegir qué programas salen no funciona ($style)" }
    } elseif (-not $button) { Write-Host "MEDIDA material ($style): sin programas activos" }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
  }
  Write-Host "MEDIDA materiales ($style): antes $first; $(($light.Keys | ForEach-Object { "$_ $($light[$_])" }) -join ', ')"
  if ([Math]::Abs($light.ahora - $first) -gt 3) { $script:problems += "«Como ahora» no deja la barra como estaba ($style)" }; if ($light.claro -lt $light.oscuro + 40) { $script:problems += "Los materiales no cambian la barra ($style)" }; if ([Math]::Abs($light.liso - 37) -gt 6) { $script:problems += "El material liso deja ver lo de detrás ($style)" }
}
Set-Service WSearch -StartupType Manual -ErrorAction SilentlyContinue; Start-Service WSearch -ErrorAction SilentlyContinue; Write-Host "MEDIDA índice de Windows: $((Get-Service WSearch -ErrorAction SilentlyContinue).Status)"
$use = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/CapabilityAccessManager/ConsentStore/microphone/NonPackaged/C:#Windows#System32#charmap.exe'
foreach ($style in 'mac', 'barra') {
  @{ Enabled = $true; Style = $style; HasTaskbarPins = $true; Pinned = @('C:\Windows\explorer.exe'); DateStyle = 'larga'; IndicatorOrder = @('Centro de control', 'Volumen', 'Red') } | ConvertTo-Json | Set-Content "$data/dock.json"
  ConvertTo-Json @{ Items = @(@{ Id = 1; Text = 'Prueba de aviso'; At = (Get-Date).AddSeconds(14).ToString('o'); HasTold = $false }) } -Depth 4 | Set-Content "$data/recordatorios.json"
  @{ Enabled = $true; Shows = 'todas'; IsByName = $true; HasMacGrid = $true; KeepsDock = $true } | ConvertTo-Json | Set-Content "$data/lanzador.json"
  $env:AXENTRA_RITMO = '1'; $dock = Start-Process $exe -ArgumentList '--dock' -PassThru; Start-Sleep 12; $told = $false
  foreach ($i in 1..24) { if ([System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($byName, 'Notificación de Axentra'))) { $told = $true; Save-Shot "recordatorio-$style"; break }; Start-Sleep -Milliseconds 300 }
  Write-Host "MEDIDA recordatorio ($style): avisa $told"; if (-not $told) { $problems += "El recordatorio no avisa a su hora ($style)" }
  # El lanzador con el dock a la vista: queda por encima de él, y en la barra de cristal, la barra entera.
  function Press-Windows { [B.Api]::keybd_event(0x5B, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [B.Api]::keybd_event(0x5B, 0, 2, [UIntPtr]::Zero); Start-Sleep 3 }
  Press-Windows; $low = $size.Height - 20; $seen = @([B.Api]::TitleAt([int]($size.Width / 2), $low), [B.Api]::TitleAt($size.Width - 60, $low), [B.Api]::TitleAt([int]($size.Width / 2), [int]($size.Height / 2)))
  Save-Shot "lanzador-con-dock-$style"; Write-Host "MEDIDA lanzador con dock ($style): $($seen -join ' | ')"
  if ($seen[2] -ne 'Todas las apps') { $problems += "El lanzador no se abre ($style)" }
  if ($(if ($style -eq 'mac') { $seen[0] -ne 'Dock de Axentra' } else { $seen[1] -ne 'Barra de Axentra' })) { $problems += "El dock no se queda a la vista con el lanzador ($style)" }
  Press-Windows; if ([B.Api]::TitleAt([int]($size.Width / 2), [int]($size.Height / 2)) -eq 'Todas las apps') { $problems += "El lanzador no se cierra ($style)" }
  $map = Start-Process charmap -PassThru; Start-Sleep 3
  # Spotlight, con otro programa delante: Alt + Espacio lo abre listo para escribir y Escape lo cierra.
  function Press-Spotlight { [B.Api]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [B.Api]::keybd_event(0x20, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [B.Api]::keybd_event(0x20, 0, 2, [UIntPtr]::Zero); [B.Api]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero); Start-Sleep -Milliseconds 1500 }
  Press-Spotlight; $front = [B.Api]::Front(); Write-Host "MEDIDA Spotlight ($style): delante está '$front'"; Save-Shot "spotlight-$style"
  if ($front -ne 'Buscador') { $problems += "Alt + Espacio no abre Spotlight ($style)" } else {
    $file = "$([Environment]::GetFolderPath('MyDocuments'))/presupuesto de axentra.txt"; New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null; Set-Content $file 'prueba'
    foreach ($try in @('15{%} de 250000', '37\.500'), @('sonido', '^Sonido$'), @('charmap', 'Traer|Character Map|Mapa'), @('presupuesto axentra', '^presupuesto de axentra'), @('hoy', ' de 20\d\d')) {
      [System.Windows.Forms.SendKeys]::SendWait('^a'); [System.Windows.Forms.SendKeys]::SendWait($try[0]); $clock = [Diagnostics.Stopwatch]::StartNew(); $hit = $null
      while (-not $hit -and $clock.ElapsedMilliseconds -lt 7000) {
        Start-Sleep -Milliseconds 150; $pad = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($byName, 'Buscador')); if (-not $pad) { break }
        # La lista se rehace mientras se lee: entonces falla, y se vuelve a leer.
        try { $hit = @($pad.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -match $try[1] })[0] } catch { }
      }
      Write-Host "MEDIDA Spotlight busca '$($try[0])' ($style): '$hit' a los $($clock.ElapsedMilliseconds) ms"; Save-Shot "spotlight-$style-$($try[0] -replace '\W', '')"; if (-not $hit) { $problems += "Spotlight no encuentra $($try[0]) ($style)" }
    }
    [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1; if ([B.Api]::Front() -eq 'Buscador') { $problems += "Escape no cierra Spotlight ($style)" }; Remove-Item $file
    Write-Host "MEDIDA Spotlight archivos: $(Select-String -Path $log -Pattern 'El buscador' | Select-Object -Last 1 | ForEach-Object Line)"
  }
  Test-Mission $style
  $names = @(Get-Buttons 'Barra de Axentra' | ForEach-Object { $_.Current.Name }); Write-Host "MEDIDA barra ($style): $($names -join ' | ')"; Save-Shot "barra-$style"
  $control = [Array]::FindIndex($names, [Predicate[object]] { $args[0] -match '^Centro de control' }); $net = [Array]::FindIndex($names, [Predicate[object]] { $args[0] -match '^(Red|Wifi|Wi-Fi|Cable|Sin conexión|Conectad)' })
  if ($control -lt 0 -or $net -ge 0 -and $net -lt $control) { $problems += "Los iconos no siguen el orden elegido ($style): control $control, red $net" }

  # Un programa usa el micrófono: sale su aviso, y se va cuando lo suelta.
  $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($use.Substring(6).Replace('/', '\')); $key.SetValue('LastUsedTimeStart', [DateTime]::UtcNow.ToFileTimeUtc(), 'QWord'); $key.SetValue('LastUsedTimeStop', [long]0, 'QWord'); Start-Sleep 5
  $sign = Find-Row 'Barra de Axentra' 'Micrófono'; Write-Host "MEDIDA micrófono ($style): $($sign.Current.Name)"
  if (-not $sign) { $problems += "No se avisa del micrófono ($style)" } else { Click-Button $sign; Save-Shot "microfono-$style"; [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1 }
  $key.SetValue('LastUsedTimeStop', [DateTime]::UtcNow.ToFileTimeUtc(), 'QWord'); $key.Dispose(); Start-Sleep 5
  if (Find-Row 'Barra de Axentra' 'Micrófono') { $problems += "El aviso del micrófono se queda puesto ($style)" }

  # El menú principal, hasta forzar la salida de un programa abierto.
  $main = Find-Row 'Barra de Axentra' '^Equipo'; if (-not $main) { $main = Find-Row 'Barra de Axentra' 'Menú principal|^Axentra$|Apagar' }
  if (-not $main) { $problems += "No se encuentra el menú principal ($style)" } else {
    Click-Button $main; $rows = @(Get-Buttons 'Menú Equipo'); Write-Host "MEDIDA menú principal ($style): $(@($rows | Sort-Object { $_.Current.BoundingRectangle.Y } | ForEach-Object { $_.Current.Name }) -join ' | ')"; Save-Shot "menu-$style"
    foreach ($step in '^Forzar salida', 'Character Map|charmap|Mapa de caracteres', '^Forzar la salida de') {
      $row = Find-Row 'Menú Equipo' $step; if (-not $row) { $problems += "El menú principal no ofrece «$step» ($style)"; break }; Click-Button $row; Save-Shot "forzar-$style"
    }
    if (-not $map.WaitForExit(4000)) { $problems += "El programa sigue abierto después de forzar su salida ($style)" }
  }
  # El centro de control: No molestar se guarda, y una resolución que nadie confirma se deshace sola.
  $panel = Find-Row 'Barra de Axentra' '^Centro de control'; Click-Button $panel; Start-Sleep 1
  $rows = @(Get-Buttons 'Centro de control'); Write-Host "MEDIDA centro de control ($style): $(@($rows | Sort-Object { $_.Current.BoundingRectangle.Y } | ForEach-Object { $_.Current.Name }) -join ' | ')"; Save-Shot "control-$style"
  $quiet = Find-Row 'Centro de control' '^No molestar$'
  if (-not $quiet) { $problems += "El centro de control no se abre ($style)" } else {
    Click-Button $quiet; Save-Shot "molestar-$style"; $saved = (Get-Content "$data/dock.json" -Raw | ConvertFrom-Json).Silent; Click-Button (Find-Row 'Centro de control' '^No molestar$'); $after = (Get-Content "$data/dock.json" -Raw | ConvertFrom-Json).Silent
    Write-Host "MEDIDA no molestar ($style): $saved y luego $after"; if (-not $saved -or $after) { $problems += "No molestar no se guarda ($style)" }
  }
  if ($style -eq 'mac') {
    $row = Find-Row 'Centro de control' '^Resolución'; Write-Host "MEDIDA resolución: $($row.Current.Name)"
    if ($row) { Click-Button $row; $other = @(Get-Buttons 'Centro de control' | Where-Object { $_.Current.Name -match '^\d+ × \d+$' -and $row.Current.Name -notlike "*$($_.Current.Name)" })[0]
      if (-not $other) { Write-Host 'MEDIDA resolución: esta pantalla solo tiene una' } else {
        $wanted = $other.Current.Name; $before = [B.Api]::Wide(); Click-Button $other; Start-Sleep 2; $during = [B.Api]::Wide(); Save-Shot 'resolucion'; Start-Sleep 18; $back = [B.Api]::Wide()
        Write-Host "MEDIDA resolución: de $before a $wanted ($during) y sin contestar, $back"; if ($during -eq $before) { $problems += 'La resolución no cambia' }; if ($back -ne $before) { $problems += 'La resolución no vuelve sola' }
      }
    }
  }
  [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
  # El centro de notificaciones: se quita un widget y se apunta un recordatorio.
  Click-Button (Find-Row 'Barra de Axentra' '^Notificaciones'); Start-Sleep 1; Save-Shot "avisos-$style"; $edit = Find-Row 'Notificaciones' '^Editar los widgets'
  if (-not $edit) { $problems += "El centro de notificaciones no se abre ($style)" } else {
    Click-Button $edit; Save-Shot "editar-$style"; Write-Host "MEDIDA editar widgets ($style): $(@(Get-Buttons 'Notificaciones' | Sort-Object { $_.Current.BoundingRectangle.Y } | ForEach-Object { $_.Current.Name }) -join ' | ')"
    Click-Button (Find-Row 'Notificaciones' '^Quitar Calendario$'); Click-Button (Find-Row 'Notificaciones' '^Bajar Clima$'); $kept = (Get-Content "$data/dock.json" -Raw | ConvertFrom-Json).CenterWidgets; Write-Host "MEDIDA widgets ($style): $($kept -join ', ')"
    if ('Calendario' -in $kept -or $kept[0] -ne 'Batería' -or $kept[1] -ne 'Clima') { $problems += "Los widgets no se cambian ($style)" }
    Click-Button (Find-Row 'Notificaciones' '^Terminar de editar'); Save-Shot "widgets-$style"
  }
  [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
  Test-Material $style
  if ($dock.HasExited) { $problems += "Axentra se ha cerrado ($style)" }
  Get-Process charmap -ErrorAction SilentlyContinue | Stop-Process -Force
  [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Salir').Set() | Out-Null; Start-Sleep 5
}
Remove-Item -LiteralPath "Registry::HKEY_CURRENT_USER\$($use.Substring(6).Replace('/', '\'))" -ErrorAction SilentlyContinue
# Los avisos los enseña uno solo. Primero se mira si este Windows saca los suyos y si apagarle el cartel a un programa vale al momento; después, con Axentra abierta.
Set-Content aviso.ps1 @'
param($text)
[void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]; [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
$app = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'; $xml = [Windows.Data.Xml.Dom.XmlDocument]::new(); $xml.LoadXml("<toast><visual><binding template=`"ToastGeneric`"><text>$text</text><text>Prueba.</text></binding></visual></toast>")
$maker = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($app); $toast = [Windows.UI.Notifications.ToastNotification]::new($xml); $toast.Tag = $text; $maker.Show($toast); Start-Sleep 1
"$($maker.Setting), guardados $(@([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory($app) | ForEach-Object { $_ }).Count)"
'@
$banner = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
function Get-Corner { $image = [System.Drawing.Bitmap]::new(380, 330); [System.Drawing.Graphics]::FromImage($image).CopyFromScreen($size.Width - 390, $size.Height - 390, 0, 0, $image.Size); $dots = for ($y = 5; $y -lt 330; $y += 10) { for ($x = 5; $x -lt 380; $x += 10) { $c = $image.GetPixel($x, $y); $c.R + $c.G + $c.B } }; $image.Dispose(); , $dots }
function Get-Banner { (Get-ItemProperty -LiteralPath $banner -ErrorAction SilentlyContinue).ShowBanner }
function Test-Toast($text) { $old = Get-Corner; $said = powershell -NoProfile -ExecutionPolicy Bypass -File aviso.ps1 $text; Start-Sleep 1; $new = Get-Corner; $moved = @(0..($old.Count - 1) | Where-Object { [Math]::Abs($old[$_] - $new[$_]) -gt 40 }).Count; $ours = [B.Api]::FindWindowW([NullString]::Value, 'Notificación de Axentra') -ne [IntPtr]::Zero
  Save-Shot "aviso-$text"; Write-Host "MEDIDA aviso ${text}: $said, cartel $(Get-Banner), cambia $moved de $($old.Count), de Axentra $ours"; Start-Sleep 8; [pscustomobject]@{ Moved = $moved; Ours = $ours } }
New-Item $banner -Force | Out-Null; [B.Api]::SetCursorPos(200, 200) | Out-Null
$on = Test-Toast 'encendido'; Set-ItemProperty -LiteralPath $banner ShowBanner 0; $off = Test-Toast 'apagado'; Remove-ItemProperty -LiteralPath $banner ShowBanner
$dock = Start-Process $exe -ArgumentList '--dock' -PassThru; Start-Sleep 12; $muted = Get-Banner; $own = Test-Toast 'con-axentra'
[Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Salir').Set() | Out-Null; Start-Sleep 5; $back = Get-Banner; Write-Host "MEDIDA avisos: Windows los enseña $($on.Moved -gt 60), apagado $($off.Moved -gt 60), cartel con Axentra $muted y al cerrarla '$back'"
if ($muted -ne 0) { $problems += 'Axentra no apaga el cartel de Windows' }; if (-not $own.Ours) { $problems += 'Con el cartel apagado no sale el aviso de Axentra' }; if ($null -ne $back) { $problems += 'Al cerrar Axentra no vuelve el cartel de Windows' }
if ($on.Moved -gt 60 -and $off.Moved -gt 60) { $problems += 'Apagar el cartel no vale al momento' }
# La ventana de Axentra con un material, y sus controles en Apariencia.
Set-Content "$data/dock.json" '{ "Enabled": false, "Material": { "Kind": "claro", "Everywhere": true } }'; $p = Start-Process $exe -ArgumentList '--page', 'apariencia' -PassThru; Start-Sleep 9; $p.Refresh()
$slider = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle).FindFirst('Descendants', [System.Windows.Automation.PropertyCondition]::new($byName, 'Desenfoque del material'))
Write-Host "MEDIDA controles del material: desenfoque $($slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value)"; if (-not $slider) { $problems += 'Apariencia no enseña los controles del material' }
$r = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle).Current.BoundingRectangle; [B.Api]::SetCursorPos([int]($r.X + $r.Width * 0.6), [int]($r.Y + $r.Height * 0.6)) | Out-Null
foreach ($part in 1, 2) { foreach ($i in 1..4) { [B.Api]::mouse_event(0x800, 0, 0, [uint32]::MaxValue - 119, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120 }; Start-Sleep 1; Save-Shot "apariencia-material-$part" }; if ($p.HasExited) { $problems += 'Apariencia se cierra con un material' } else { Stop-Process $p }
Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "REGISTRO $_" }
if (Select-String -Path $log -Pattern 'Error' -CaseSensitive -ErrorAction SilentlyContinue) { $problems += 'Hay errores en el registro' }
if ($problems) { throw ($problems -join '; ') }
