# El dock estilo Mac: una ventana minimizada deja en él su foto y vuelve, también a un lado, con la animación de Windows, y los programas llaman la atención saltando.
param([string]$exe)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type -Namespace D -Name Api -UsingNamespace System.Collections.Generic -MemberDefinition @'
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string type, string title);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int how);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr window);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr window, int[] box);
  [DllImport("user32.dll")] public static extern int GetWindowRgnBox(IntPtr window, int[] box);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SystemParametersInfoW(uint action, uint size, IntPtr value, uint how);
  [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool Animation(uint action, uint size, int[] value, uint how);
  public static int Animates() { var v = new int[] { 8, 0 }; Animation(0x48, 8, v, 0); return v[1]; }
  public static void Animate(int on) { Animation(0x49, 8, new int[] { 8, on }, 0); }
  [StructLayout(LayoutKind.Sequential)] struct Flash { public int Size; public IntPtr Window; public uint How, Count, Every; }
  [DllImport("user32.dll")] static extern bool FlashWindowEx(ref Flash flash);
  public static void Ask(IntPtr window) { var f = new Flash(); f.Size = Marshal.SizeOf(f); f.Window = window; f.How = 3; f.Count = 4; FlashWindowEx(ref f); }
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
  [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, int[] header, uint usage, out IntPtr bits, IntPtr section, uint offset);
  [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int w, int h, IntPtr from, int fx, int fy, uint how);
  static IntPtr screen, memory, bits; static int width, height;
  public static void Prepare(int w, int h) { width = w; height = h; screen = GetDC(IntPtr.Zero); memory = CreateCompatibleDC(screen); SelectObject(memory, CreateDIBSection(memory, new int[] { 40, w, -h, 1 | (32 << 16), 0, 0, 0, 0, 0, 0 }, 0, out bits, IntPtr.Zero, 0)); }
  public static int[] Shot() { BitBlt(memory, 0, 0, width, height, screen, 0, 0, 0x40CC0020); var p = new int[width * height]; Marshal.Copy(bits, p, 0, p.Length); return p; }
  static bool IsPink(int c) { int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255; return r > 200 && b > 200 && g < 90; }
  // Cuánto rosa hay y dónde; las primeras tiras y las últimas dicen si se estrecha.
  public static int[] Pink(int[] p) { int n = 0, l = width, t = height, r = 0, b = 0; for (int i = 0; i < p.Length; i++) if (IsPink(p[i])) { int x = i % width, y = i / width; n++; if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > b) b = y; } return new int[] { n, l, t, r, b }; }
  public static int Differs(int[] a, int[] b, int l, int t, int r, int d) { int n = 0; for (int y = t; y < d; y++) for (int x = l; x < r; x++) { int i = y * width + x; if (Math.Abs((a[i] & 255) - (b[i] & 255)) + Math.Abs(((a[i] >> 8) & 255) - ((b[i] >> 8) & 255)) > 40) n++; } return n; }
  public static List<long> Times = new List<long>(); public static List<int[]> Shots = new List<int[]>();
  // Primero se hace algo y luego se fotografía sin parar.
  public static void Film(IntPtr window, int how, int ms) { Times.Clear(); Shots.Clear(); if (how >= 0) ShowWindow(window, how); var c = System.Diagnostics.Stopwatch.StartNew(); while (c.ElapsedMilliseconds < ms) { Shots.Add(Shot()); Times.Add(c.ElapsedMilliseconds); System.Threading.Thread.Sleep(12); } }
'@
[D.Api]::SetProcessDPIAware() | Out-Null
$size = [System.Windows.Forms.SystemInformation]::PrimaryMonitorSize; [D.Api]::Prepare($size.Width, $size.Height)
# Una foto pequeña en el registro, para poder verla sin descargar nada.
function Save-Shot($name, $pixels) {
  $image = [System.Drawing.Bitmap]::new($size.Width, $size.Height, [System.Drawing.Imaging.PixelFormat]::Format32bppRgb); $lock = $image.LockBits([System.Drawing.Rectangle]::new(0, 0, $size.Width, $size.Height), 'WriteOnly', $image.PixelFormat)
  [Runtime.InteropServices.Marshal]::Copy($pixels, 0, $lock.Scan0, $pixels.Length); $image.UnlockBits($lock)
  $small = [System.Drawing.Bitmap]::new($image, 640, [int](640 * $size.Height / $size.Width)); $stream = [IO.MemoryStream]::new(); $small.Save($stream, [System.Drawing.Imaging.ImageFormat]::Jpeg)
  Write-Host "IMAGEN $name $([Convert]::ToBase64String($stream.ToArray()))"; $image.Dispose(); $small.Dispose()
}
$data = "$env:LOCALAPPDATA/Axentra"; $log = "$data/registro.txt"; New-Item -ItemType Directory -Force $data | Out-Null; Remove-Item $log -ErrorAction SilentlyContinue
function Save-Dock($place, $more = @{}) { $all = @{ Enabled = $true; Style = 'mac'; HasTaskbarPins = $true; Pinned = @('C:\Windows\explorer.exe'); DockHides = 'nunca'; DockPlace = $place; HasSeenVivid = $true }; foreach ($name in $more.Keys) { $all[$name] = $more[$name] }; $all | ConvertTo-Json | Set-Content "$data/dock.json" }
function Dock-Box { $w = [D.Api]::FindWindowW([NullString]::Value, 'Dock de Axentra'); $at = [int[]]::new(4); $zone = [int[]]::new(4); [D.Api]::GetWindowRect($w, $at) | Out-Null; [D.Api]::GetWindowRgnBox($w, $zone) | Out-Null; ($at[0] + $zone[0]), ($at[1] + $zone[1]), ($at[0] + $zone[2]), ($at[1] + $zone[3]) }
Get-Process Axentra -ErrorAction SilentlyContinue | Stop-Process -Force
[D.Api]::SystemParametersInfoW(0x1043, 0, [IntPtr]1, 0) | Out-Null; Set-ItemProperty 'HKCU:/Control Panel/Desktop/WindowMetrics' MinAnimate '1'
# Como la dejaba una versión anterior que se cerró mal: al abrirse, Axentra la devuelve.
[D.Api]::Animate(0)
# Las ventanas del propio equipo de pruebas taparían la de aquí.
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 2; $env:AXENTRA_RITMO = '1'
Save-Dock 'abajo'; $dock = Start-Process $exe -ArgumentList '--dock' -PassThru; Start-Sleep 14
$quiet = [D.Api]::Animates(); Write-Host "MEDIDA animación de Windows con el dock: $quiet; dock en $((Dock-Box) -join ',')"
$form = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Add-Type -AssemblyName System.Windows.Forms; `$f = [Windows.Forms.Form]::new(); `$f.Text = 'Prueba del dock'; `$f.BackColor = 'Magenta'; `$f.StartPosition = 'Manual'; `$f.SetBounds(150, 90, 620, 420); `$f.ShowDialog()"
foreach ($wait in 1..40) { Start-Sleep 1; $window = [D.Api]::FindWindowW([NullString]::Value, 'Prueba del dock'); if ($window -ne [IntPtr]::Zero) { break } }; Start-Sleep 3; Write-Host "MEDIDA ventana de prueba: $window a los $wait s"; if ($window -eq [IntPtr]::Zero) { throw 'La ventana de prueba no se ha abierto' }; [D.Api]::ShowWindow($window, 5) | Out-Null; [D.Api]::SetForegroundWindow($window) | Out-Null; [D.Api]::SetCursorPos(20, 60) | Out-Null; Start-Sleep 2
$problems = @()
function Click-Here { [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 90; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
# Con el botón de la ventana, como lo hace una persona: su foto queda en el dock, y al pulsarla vuelve entera a su sitio.
function Test-Minimize($place) {
  $before = [D.Api]::Pink([D.Api]::Shot()); $at = [int[]]::new(4); [D.Api]::GetWindowRect($window, $at) | Out-Null; [D.Api]::SetCursorPos($at[2] - 120, $at[1] + 16) | Out-Null; Start-Sleep -Milliseconds 500
  Click-Here; [D.Api]::Film($window, -1, 900); $steps = foreach ($i in 0..([D.Api]::Shots.Count - 1)) { "$([D.Api]::Times[$i]) ms $(([D.Api]::Pink([D.Api]::Shots[$i])) -join ',')" }; Save-Shot "minimizar-$place" ([D.Api]::Shots[[int]([D.Api]::Shots.Count * 0.1)])
  Write-Host "MEDIDA al minimizar ${place}, antes $($before -join ','): $($steps -join ' | ')"; if (-not [D.Api]::IsIconic($window)) { $script:problems += "La ventana no se minimiza ($place)" }
  Start-Sleep 2; $still = [D.Api]::Shot(); $photo = [D.Api]::Pink($still); $box = Dock-Box; Save-Shot "dock-$place-quieto" $still; Write-Host "MEDIDA foto ${place}: $($photo -join ','); dock en $($box -join ',')"
  if ($photo[0] -lt 60 -or $photo[1] -lt $box[0] -or $photo[3] -gt $box[2] -or $photo[2] -lt $box[1] -or $photo[4] -gt $box[3]) { $script:problems += "La foto de la ventana no está en el dock ($place)"; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2; return }
  [D.Api]::SetCursorPos([int](($photo[1] + $photo[3]) / 2), [int](($photo[2] + $photo[4]) / 2)) | Out-Null; Start-Sleep -Milliseconds 900
  $spot = [D.Api]::Pink([D.Api]::Shot()); [D.Api]::SetCursorPos([int](($spot[1] + $spot[3]) / 2), [int](($spot[2] + $spot[4]) / 2)) | Out-Null; Start-Sleep -Milliseconds 500
  Click-Here; Start-Sleep 1; $gone = [D.Api]::IsIconic($window); [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; Start-Sleep 2; $after = [D.Api]::Pink([D.Api]::Shot()); Save-Shot "dock-$place-vuelta" ([D.Api]::Shot()); Write-Host "MEDIDA al volver ${place}: $($after -join ',')"
  if ($gone) { $script:problems += "La ventana no vuelve ($place)"; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2 }
  elseif ([Math]::Abs($after[0] - $before[0]) -gt $before[0] * 0.03) { $script:problems += "La ventana no queda como estaba, o su foto sigue en el dock ($place)" }
}
# El ratón de un lado a otro del dock, como quien busca un icono: lo que tarda cada fotograma queda en el registro.
function Test-Sweep($place) {
  $box = Dock-Box; $y = $size.Height - 24; $dock.Refresh(); $busy = $dock.TotalProcessorTime; $clock = [Diagnostics.Stopwatch]::StartNew()
  while ($clock.ElapsedMilliseconds -lt 5000) { $part = ($clock.ElapsedMilliseconds % 1400) / 700; if ($part -gt 1) { $part = 2 - $part }; [D.Api]::SetCursorPos([int]($box[0] + 30 + ($box[2] - $box[0] - 60) * $part), $y) | Out-Null; Start-Sleep -Milliseconds 6 }
  $dock.Refresh(); Write-Host "MEDIDA paseo por ${place}: $([int]($dock.TotalProcessorTime - $busy).TotalMilliseconds) ms de procesador en 5 s"; [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; Start-Sleep 2
}
Test-Sweep 'el dock'
foreach ($try in @{ DockShadow = 'ninguna' }, @{ Zoom = $false }) { Save-Dock 'abajo' $try; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 5; Test-Sweep "el dock con $($try.Keys) $($try.Values)" }
Save-Dock 'abajo'; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 5; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1
Test-Minimize 'abajo'
Test-Minimize 'abajo'
# En la barra de cristal el icono de su programa la esconde y la devuelve. Es el primero tras el botón del lanzador.
function Test-Bar {
  $y = $size.Height - 18; $box = Dock-Box; $own = 0
  foreach ($step in 44, 52, 60, 68) {
    [D.Api]::SetCursorPos($box[0] + $step, $y) | Out-Null; Start-Sleep -Milliseconds 600; Click-Here; Start-Sleep 1
    if ([D.Api]::IsIconic($window)) { $own = $box[0] + $step; break }
  }
  Save-Shot 'barra-escondida' ([D.Api]::Shot()); Write-Host "MEDIDA icono de la ventana en la barra: $own; iconos en $($box -join ',')"
  if ($own -eq 0) { $script:problems += 'Un clic en su icono de la barra no esconde la ventana'; return }
  Click-Here; Start-Sleep -Milliseconds 1500; if ([D.Api]::IsIconic($window)) { $script:problems += 'La ventana no vuelve de la barra'; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 1 }
  # Pulsar el mismo icono una y otra vez, sin apartar el ratón: se esconde y vuelve.
  foreach ($turn in 1..3) {
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds $(@(1500, 800, 450)[$turn - 1]); $gone = [D.Api]::IsIconic($window)
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 1500; $there = -not [D.Api]::IsIconic($window)
    Write-Host "MEDIDA clics seguidos en el icono, vuelta ${turn}: se esconde $gone, vuelve $there"; if (-not ($gone -and $there)) { $script:problems += "El segundo clic en el icono no devuelve la ventana ($turn)"; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 1 }
  }
  [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; Start-Sleep 2
}
# Los iconos del lanzador entran una vez: si la pantalla se acerca a como queda y luego se aleja, han parpadeado.
function Test-Launcher {
  $box = Dock-Box; [D.Api]::SetCursorPos($box[0] + 18, $size.Height - 18) | Out-Null; Start-Sleep -Milliseconds 600; [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 1800); $end = [D.Api]::Shots[[D.Api]::Shots.Count - 1]
  $far = foreach ($shot in [D.Api]::Shots) { [D.Api]::Differs($end, $shot, 60, 120, $size.Width - 60, $size.Height - 100) }; Save-Shot 'lanzador' $end
  $least = [int]::MaxValue; $blink = 0; foreach ($f in $far) { if ($f -lt $least) { $least = $f }; if ($f - $least -gt $blink) { $blink = $f - $least } }
  Write-Host "MEDIDA lanzador, puntos que faltan: $($far -join ' '); parpadeo de $blink"; if ($blink -gt 4000) { $script:problems += 'Los iconos del lanzador parpadean al abrirlo' }
  [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 2
}
# Un programa que pide atención salta en el dock, con otro delante.
Start-Process charmap; Start-Sleep 4; $box = Dock-Box; $calm = [D.Api]::Shot(); [D.Api]::Ask($window); [D.Api]::Film($window, -1, 1500)
$top = $box[1] - 30; $moves = @([D.Api]::Shots | Where-Object { [D.Api]::Differs($calm, $_, $box[0], $top, $box[2], $box[3]) -gt 250 }).Count; Save-Shot 'atencion' ([D.Api]::Shots[[int]([D.Api]::Shots.Count * 0.13)])
Write-Host "MEDIDA atención: $moves de $([D.Api]::Shots.Count) fotos con el icono en el aire"; if ($moves -lt 5) { $problems += 'El programa que pide atención no salta' }
Get-Process charmap | Stop-Process -Force; Start-Sleep 4; $recent = if (Test-Path "$data/recientes.json") { (Get-Content "$data/recientes.json" -Raw | ConvertFrom-Json).Items.Path }; Write-Host "MEDIDA recientes: $($recent -join ', '); dock en $((Dock-Box) -join ',')"
if (-not ($recent -like '*charmap.exe')) { $problems += 'Lo que se cierra no queda en recientes' }
foreach ($place in 'izquierda', 'derecha') {
  Save-Dock $place @{ DockSpeed = 80 }; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 6; [D.Api]::SetForegroundWindow($window) | Out-Null; $box = Dock-Box
  Write-Host "MEDIDA dock a la ${place}: $($box -join ',') en $($size.Width)x$($size.Height)"
  if ($box[3] - $box[1] -lt ($box[2] - $box[0]) * 2 -or ($place -eq 'izquierda' -and $box[0] -gt 4) -or ($place -eq 'derecha' -and $box[2] -lt $size.Width - 4)) { $problems += "El dock no está a la $place" }
  Test-Minimize $place
}
Save-Dock 'abajo' @{ Style = 'barra'; WindowsKey = $true; ShowsFinder = $false; ShowsMission = $false; Pinned = @("$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe") }; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 6; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1
Test-Sweep 'la barra'
Test-Bar
Test-Launcher
# Sin ventanas de por medio no gasta, y al irse Windows recupera su animación.
Stop-Process $form -Force; Start-Sleep 3; $dock.Refresh(); $busy = $dock.TotalProcessorTime; Start-Sleep 10; $dock.Refresh(); $rest = [int]($dock.TotalProcessorTime - $busy).TotalMilliseconds; $memory = [int]($dock.PrivateMemorySize64 / 1MB)
[Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Salir').Set() | Out-Null; Start-Sleep 5
Write-Host "MEDIDA quieto 10 s: $rest ms, $memory MB; animación de Windows al salir: $([D.Api]::Animates())"
Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "REGISTRO $_" }
if ($quiet -ne 1) { $problems += 'Windows no anima sus ventanas con el dock abierto' }
if ([D.Api]::Animates() -ne 1) { $problems += 'Windows se queda sin su animación' }
if ($rest -gt 900) { $problems += 'El dock gasta estando quieto' }
if (Select-String -Path $log -Pattern 'Error' -CaseSensitive -ErrorAction SilentlyContinue) { $problems += 'Hay errores en el registro' }
if ($problems) { throw ($problems -join '; ') }
