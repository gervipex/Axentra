# Repite muchas veces seguidas lo que se hace en un día de uso y mira que la barra no engorde, no se cierre y vuelva si la tumban.
param([string]$exe, [int]$rounds = 60)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type -Namespace A -Name Api -UsingNamespace System.Text -MemberDefinition @'
  [DllImport("user32.dll")] public static extern int GetGuiResources(IntPtr process, int which);
  [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string type, string title);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out int id);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, int[] box);
  [DllImport("kernel32.dll")] public static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr safety, IntPtr stack, IntPtr start, IntPtr value, uint flags, IntPtr id);
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public short Spec, Driver, Size, Extra; public int Fields, X, Y, Turn, Fixed; public short Color, Duplex, YRes, Option, Collate;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short Pixels; public int Bits, Width, Height, Flags, Rate, I1, I2, I3, I4, I5, I6, I7, I8; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int ChangeDisplaySettingsW(ref Mode mode, int flags);
  public static int Resize(int width, int height) { var m = new Mode(); m.Size = (short)Marshal.SizeOf(m); m.Width = width; m.Height = height; m.Fields = 0x80000 | 0x100000; return ChangeDisplaySettingsW(ref m, 0); }
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint action, uint size, IntPtr value, uint how);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
  public static void Click() { mouse_event(2, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(70); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
  public static void Press(byte key) { keybd_event(key, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(60); keybd_event(key, 0, 2, UIntPtr.Zero); }
'@
$data = "$env:LOCALAPPDATA/Axentra"; $log = "$data/registro.txt"; New-Item -ItemType Directory -Force $data | Out-Null; Remove-Item $log -ErrorAction SilentlyContinue
function Save-Bar($glass) { @{ Enabled = $true; Style = 'barra'; HasTaskbarPins = $true; Pinned = @('C:\Windows\explorer.exe'); BarGlass = $glass; HasSeenAurora = $true; WindowsKey = $true } | ConvertTo-Json | Set-Content "$data/dock.json" }
function Invoke-Bar($name) {
  $of = [System.Windows.Automation.AutomationElement]::NameProperty
  try {
    $root = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($of, 'Barra de Axentra'))
    $button = $root.FindFirst('Descendants', [System.Windows.Automation.PropertyCondition]::new($of, $name))
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); $script:opened++
  } catch { $script:missed++ }
}
function Get-Bar { Get-Process Axentra -ErrorAction SilentlyContinue | Where-Object { -not $_.HasExited } | Select-Object -First 1 }
function Test-Bar($when) {
  $window = [A.Api]::FindWindowW([NullString]::Value, 'Barra de Axentra'); $box = [int[]]::new(4); [A.Api]::GetWindowRect($window, $box) | Out-Null; $screen = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize
  Write-Host "MEDIDA barra ${when}: a la vista $([A.Api]::IsWindowVisible($window)), $($box -join ','), pantalla $($screen.Width)x$($screen.Height)"
  if (-not [A.Api]::IsWindowVisible($window) -or $box[2] - $box[0] -lt $screen.Width -or [Math]::Abs($box[3] - $screen.Height) -gt 60) { throw "La barra no está en su sitio $when" }
}
function Read-Use($round) {
  $bar.Refresh(); if ($bar.HasExited) { throw "La barra se ha cerrado en la vuelta $round" }
  $use = [pscustomobject]@{ MB = [Math]::Round($bar.PrivateMemorySize64 / 1MB); Abiertos = $bar.HandleCount; Dibujos = [A.Api]::GetGuiResources($bar.Handle, 0); Ventanas = [A.Api]::GetGuiResources($bar.Handle, 1); Hilos = $bar.Threads.Count }
  Write-Host "MEDIDA aguante vuelta ${round}: $($use.MB) MB, $($use.Abiertos) abiertos, $($use.Dibujos) dibujos, $($use.Ventanas) ventanas, $($use.Hilos) hilos"; $use
}
Get-Process Axentra -ErrorAction SilentlyContinue | Stop-Process -Force
[A.Api]::SystemParametersInfoW(0x1043, 0, [IntPtr]1, 0) | Out-Null # con las animaciones encendidas, que en estos equipos vienen apagadas
Save-Bar 'esmerilado'; $bar = Start-Process $exe -ArgumentList '--dock' -PassThru; Start-Sleep 15; Test-Bar 'al abrir'
$opened = 0; $missed = 0; $glasses = 'liquido', 'transparente', 'ahumado', 'escarchado', 'aurora', 'esmerilado'; $size = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize; $first = $null
$reload = [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer')
foreach ($round in 1..$rounds) {
  $app = Start-Process charmap -PassThru -WindowStyle $(if ($round % 3) { 'Normal' } else { 'Maximized' }); Start-Sleep -Milliseconds 900
  Invoke-Bar $(if ($round % 2) { 'Centro de control' } else { 'Volumen' }); Start-Sleep -Milliseconds 700; [A.Api]::Press(0x1B); Start-Sleep -Milliseconds 400
  Stop-Process $app -Force -ErrorAction SilentlyContinue
  if ($round % 4 -eq 0) { Save-Bar $glasses[($round / 4) % 6]; $reload.Set() | Out-Null; Start-Sleep -Milliseconds 700 }
  if ($round % 5 -eq 0) { [A.Api]::Press(0x5B); Start-Sleep 1; [A.Api]::Press(0x1B); Start-Sleep -Milliseconds 700 }
  if ($round % 15 -eq 0) { $how = [A.Api]::Resize(1280, 720); Start-Sleep 4; if ($how -eq 0) { Test-Bar 'en otra resolución' }; [A.Api]::Resize($size.Width, $size.Height) | Out-Null; Start-Sleep 4; Test-Bar "de vuelta ($how)" }
  if ($round -eq 25) { Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 10; if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer; Start-Sleep 6 }; Test-Bar 'al reiniciarse el Explorador' }
  if ($round % 10 -eq 0) { $use = Read-Use $round; if ($round -eq 20) { $first = $use } }
}
Start-Sleep 25; $last = Read-Use 'en calma'; Test-Bar 'al final'; Write-Host "MEDIDA paneles abiertos $opened, sin encontrar $missed"
if ($opened -lt $rounds / 2) { throw 'La prueba no ha llegado a abrir los paneles' }
$errors = @(Get-Content $log -ErrorAction SilentlyContinue | Where-Object { $_ -match 'Error|cerrado por' }); $errors | Select-Object -First 10 | ForEach-Object { Write-Host "REGISTRO $_" }
if ($errors) { throw 'La barra ha apuntado errores' }
if ($last.MB - $first.MB -gt 25 -or $last.Abiertos - $first.Abiertos -gt 200 -or $last.Dibujos - $first.Dibujos -gt 60 -or $last.Ventanas - $first.Ventanas -gt 40 -or $last.Hilos - $first.Hilos -gt 15) { throw 'La barra engorda con el uso' }
# El color de Axentra sigue al fondo de escritorio, y al cambiarlo cambia solo.
Add-Type -AssemblyName System.Drawing
Add-Type -Namespace A -Name Desk -MemberDefinition '[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfoW(uint action, uint size, string path, uint flags);'
$own = (Get-ItemProperty 'HKCU:/Control Panel/Desktop').Wallpaper; $settings = "$data/ajustes.json"
$look = if (Test-Path $settings) { Get-Content $settings -Raw | ConvertFrom-Json -AsHashtable } else { @{} }; $look.Accent = 'fondo'; $look | ConvertTo-Json | Set-Content $settings
foreach ($ink in @('violeta', 123, 79, 224, 5.1), @('naranja', 240, 128, 48, 0.95)) {
  $picture = [System.Drawing.Bitmap]::new(640, 360); $brush = [System.Drawing.Graphics]::FromImage($picture); $brush.Clear([System.Drawing.Color]::FromArgb(24, 24, 30))
  $brush.FillRectangle([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb($ink[1], $ink[2], $ink[3])), 0, 200, 640, 160); $brush.Dispose()
  $file = "$env:TEMP/fondo-$($ink[0]).bmp"; $picture.Save($file, [System.Drawing.Imaging.ImageFormat]::Bmp); $picture.Dispose()
  [A.Desk]::SystemParametersInfoW(0x14, 0, $file.Replace('/', '\'), 3) | Out-Null; if ($ink[0] -eq 'violeta') { $reload.Set() | Out-Null }
  $clock = [Diagnostics.Stopwatch]::StartNew(); $color = $null
  while ($clock.ElapsedMilliseconds -lt 20000) { if (Test-Path "$data/color.json") { $color = Get-Content "$data/color.json" -Raw | ConvertFrom-Json; if ($null -ne $color.Hue -and [Math]::Abs($color.Hue - $ink[4]) -lt 0.35) { break } }; Start-Sleep -Milliseconds 300 }
  Write-Host "MEDIDA color del fondo $($ink[0]): tono $($color.Hue), viveza $($color.Chroma), a los $($clock.ElapsedMilliseconds) ms"
  if ($null -eq $color.Hue -or [Math]::Abs($color.Hue - $ink[4]) -ge 0.35) { throw "El color no sigue al fondo $($ink[0])" }
}
# La barra Aurora: el filo de arriba lleva varios colores vivos, la luz sigue al ratón y al abrir algo sale un destello que se va solo.
Save-Bar 'aurora'; $reload.Set() | Out-Null; [A.Api]::SetCursorPos(300, 200) | Out-Null; Start-Sleep 4
function Read-Row($y, $xs) { $shot = [System.Drawing.Bitmap]::new($size.Width, 60); $pen = [System.Drawing.Graphics]::FromImage($shot); $pen.CopyFromScreen(0, $size.Height - 60, 0, 0, $shot.Size); $pen.Dispose(); $xs | ForEach-Object { $shot.GetPixel($_, $y) }; $shot.Dispose() }
$top = 60 - 36; $edge = @(Read-Row ($top + 1) (0..4 | ForEach-Object { [int](4 + ($size.Width - 9) * $_ / 4) }))
$vivid = @($edge | Where-Object { [Math]::Max($_.R, [Math]::Max($_.G, $_.B)) - [Math]::Min($_.R, [Math]::Min($_.G, $_.B)) -gt 50 }).Count; $kinds = @($edge | ForEach-Object { "$([int]($_.R / 24)) $([int]($_.G / 24)) $([int]($_.B / 24))" } | Select-Object -Unique).Count
$x = [int]($size.Width * 0.3); $dim = (Read-Row ($top + 8) $x); $bar.Refresh(); $before = $bar.TotalProcessorTime
foreach ($i in 0..99) { [A.Api]::SetCursorPos([int]($size.Width * 0.2) + $i * 4, $size.Height - 16) | Out-Null; Start-Sleep -Milliseconds 30 }
$bar.Refresh(); $moving = [int]($bar.TotalProcessorTime - $before).TotalMilliseconds; [A.Api]::SetCursorPos($x, $size.Height - 16) | Out-Null; Start-Sleep 1; $bright = (Read-Row ($top + 8) $x)
$change = [Math]::Abs($bright.R - $dim.R) + [Math]::Abs($bright.G - $dim.G) + [Math]::Abs($bright.B - $dim.B)
$names = [System.Windows.Automation.AutomationElement]::NameProperty; $spot = $null
$dock = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', [System.Windows.Automation.PropertyCondition]::new($names, 'Dock de Axentra'))
foreach ($name in 'File Explorer', 'Explorador de archivos') { if (-not $spot -and $dock) { $spot = $dock.FindFirst('Descendants', [System.Windows.Automation.PropertyCondition]::new($names, $name)) } }
if (-not $spot) { Write-Host "AVISO iconos: $(@($dock.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join ' / ')"; throw 'No se encuentra el Explorador en la barra Aurora' }
# Con una ventana ya delante, pulsar la escondería.
Get-Process charmap -ErrorAction SilentlyContinue | Stop-Process -Force; (New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.Quit() }; Start-Sleep 2
$box = $spot.Current.BoundingRectangle; Write-Host "MEDIDA icono del Explorador: $box"; [A.Api]::SetCursorPos([int]($box.X + $box.Width / 2), $size.Height - 16) | Out-Null; Start-Sleep 1; [A.Api]::Click(); $clock = [Diagnostics.Stopwatch]::StartNew(); $flash = $false
while (-not $flash -and $clock.ElapsedMilliseconds -lt 4000) { $flash = [A.Api]::FindWindowW([NullString]::Value, 'Destello de Axentra') -ne [IntPtr]::Zero; Start-Sleep -Milliseconds 15 }
$seen = $clock.ElapsedMilliseconds; Start-Sleep 3; $left = [A.Api]::FindWindowW([NullString]::Value, 'Destello de Axentra') -ne [IntPtr]::Zero
$bar.Refresh(); $before = $bar.TotalProcessorTime; [A.Api]::SetCursorPos(300, 200) | Out-Null; Start-Sleep 10; $bar.Refresh(); $rest = [int]($bar.TotalProcessorTime - $before).TotalMilliseconds
Write-Host "MEDIDA aurora: filo $($edge | ForEach-Object { "$($_.R),$($_.G),$($_.B)" }), vivos $vivid, distintos $kinds; la luz cambia $change; ratón moviéndose 3 s: $moving ms; destello $flash a los $seen ms, se queda $left; quieta 10 s: $rest ms"
if ($vivid -lt 4 -or $kinds -lt 4) { throw 'El filo de la barra Aurora no lleva sus colores' }
if ($change -lt 15) { throw 'La luz de la barra Aurora no sigue al ratón' }
if (-not $flash -or $left) { throw 'El destello no sale o no se va' }
if ($rest -gt 800) { throw 'La barra Aurora gasta estando quieta' }
[A.Desk]::SystemParametersInfoW(0x14, 0, $own, 3) | Out-Null
# Algo que gasta de más queda apuntado con su nombre, y lo de Windows a la vez no le echa la culpa a otro.
$busy = 1..([Environment]::ProcessorCount) | ForEach-Object { Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', 'while ($true) { }' }
$bar.Refresh(); $before = $bar.TotalProcessorTime; Start-Sleep 50; $bar.Refresh(); $cost = [int]($bar.TotalProcessorTime - $before).TotalMilliseconds
$busy | Stop-Process -Force; Start-Sleep 15
$slow = if (Test-Path "$data/lento.json") { Get-Content "$data/lento.json" -Raw | ConvertFrom-Json }; $found = @($slow.Events | Where-Object { $_.File -eq 'powershell' -and $_.Kind -eq 0 })
Write-Host "MEDIDA qué puso lento el PC: $(@($slow.Events | ForEach-Object { "$($_.Name) ($($_.File)) tipo $($_.Kind), $($_.Percent) %, $($_.Seconds) s" }) -join ' / '); mirarlo y seguir con la barra gastó $cost ms en 50 s"
if ($found.Count -ne 1 -or $found[0].Percent -lt 50 -or $found[0].Seconds -lt 35 -or $found[0].Seconds -gt 75 -or $found[0].Name -notlike 'Windows PowerShell*') { throw 'No se ha apuntado bien lo que puso lento el PC' }
# Un fallo como los del controlador gráfico: se cierra de golpe y tiene que volver sola. Windows hace una copia del que falla, así que se mira de quién es la barra.
$task = Get-ScheduledTask 'Axentra vuelve' -ErrorAction SilentlyContinue; Write-Host "MEDIDA tarea para volver: $($task.State)"; if (-not $task) { throw 'No se ha creado la tarea que la vuelve a abrir' }
$old = $bar.Id; $clock = [Diagnostics.Stopwatch]::StartNew(); [A.Api]::CreateRemoteThread($bar.Handle, 0, 0, 1, 0, 0, 0) | Out-Null; $owner = 0
while ($clock.ElapsedMilliseconds -lt 90000) { $window = [A.Api]::FindWindowW([NullString]::Value, 'Barra de Axentra'); $owner = 0; if ($window -ne [IntPtr]::Zero) { [A.Api]::GetWindowThreadProcessId($window, [ref]$owner) | Out-Null }; if ($owner -and $owner -ne $old) { break }; Start-Sleep -Milliseconds 250 }
Write-Host "MEDIDA tras tumbarla: se cierra $($bar.HasExited), vuelve $($owner -and $owner -ne $old) a los $($clock.ElapsedMilliseconds) ms; $((Get-CimInstance Win32_Process -Filter "Name like 'Axentra%' or Name like 'Wer%'" | ForEach-Object { $_.CommandLine }) -join ' | ')"
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 2 } -MaxEvents 3 -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "AVISO $($_.ProviderName) $($_.Id): $(($_.Properties | Select-Object -First 2 | ForEach-Object Value) -join ', ')" }
if (-not $owner -or $owner -eq $old) { throw 'La barra no vuelve después de un fallo' }
Start-Sleep 5; Test-Bar 'al volver'
[Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Salir').Set() | Out-Null; Start-Sleep 4; Get-Process Axentra -ErrorAction SilentlyContinue | Stop-Process -Force
