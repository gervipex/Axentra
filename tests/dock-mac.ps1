# El dock estilo Mac: una ventana minimizada entra en él con su forma de genio y vuelve, también a un lado, y los programas llaman la atención saltando.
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
  // El mayor salto del borde izquierdo entre una línea y la siguiente: si las tiras son gruesas, sale en escalones.
  public static int Jump(int[] p, int t, int b) { int worst = 0, last = -1; for (int y = t + 4; y < b - 4; y++) { int l = -1; for (int x = 0; x < width - 8; x++) if (IsPink(p[y * width + x]) && IsPink(p[y * width + x + 7])) { l = x; break; } if (l >= 0 && last >= 0) worst = Math.Max(worst, Math.Abs(l - last)); last = l; } return worst; }
  // Lo mismo con una ventana de cualquier color sobre un fondo rosa: una raya negra y estrecha entre el rosa y ella.
  public static int StripeOver(int[] p) { int rows = 0, dark = 0; for (int y = 0; y < height; y++) { int x = 0; while (x < width && !IsPink(p[y * width + x])) x++; while (x < width && IsPink(p[y * width + x])) x++; if (x > width - 60) continue; int run = 0; for (int i = x; i < Math.Min(width, x + 20); i++) if (IsDark(p[y * width + i])) run++; rows++; if (run >= 3 && run <= 14) dark++; } return rows < 40 ? -1 : dark * 100 / rows; }
  // Cuántas de cada cien líneas llevan una raya negra pegada a un lado de la ventana.
  static bool IsDark(int c) { return ((c >> 16) & 255) < 40 && ((c >> 8) & 255) < 40 && (c & 255) < 40; }
  public static int Stripe(int[] p) { int rows = 0, dark = 0; for (int y = 0; y < height; y++) { int l = -1, r = -1; for (int x = 0; x < width; x++) if (IsPink(p[y * width + x])) { if (l < 0) l = x; r = x; } if (r - l < 40) continue; rows++; if (l > 4 && IsDark(p[y * width + l - 4]) || r < width - 5 && IsDark(p[y * width + r + 4])) dark++; } return rows == 0 ? 0 : dark * 100 / rows; }
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int w, int h, bool paint);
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
# Con la animación apagada en una versión anterior: la nueva se enciende una vez.
function Save-Dock($place, $more = @{}) { $all = @{ Enabled = $true; Style = 'mac'; HasTaskbarPins = $true; Pinned = @('C:\Windows\explorer.exe'); DockHides = 'nunca'; DockPlace = $place; HasSeenVivid = $true; Genie = $false }; foreach ($name in $more.Keys) { $all[$name] = $more[$name] }; $all | ConvertTo-Json | Set-Content "$data/dock.json" }
function Dock-Box { $w = [D.Api]::FindWindowW([NullString]::Value, 'Dock de Axentra'); $at = [int[]]::new(4); $zone = [int[]]::new(4); [D.Api]::GetWindowRect($w, $at) | Out-Null; [D.Api]::GetWindowRgnBox($w, $zone) | Out-Null; ($at[0] + $zone[0]), ($at[1] + $zone[1]), ($at[0] + $zone[2]), ($at[1] + $zone[3]) }
Get-Process Axentra -ErrorAction SilentlyContinue | Stop-Process -Force
[D.Api]::SystemParametersInfoW(0x1043, 0, [IntPtr]1, 0) | Out-Null; Set-ItemProperty 'HKCU:/Control Panel/Desktop/WindowMetrics' MinAnimate '1'; [D.Api]::Animate(1)
# Las ventanas del propio equipo de pruebas taparían la de aquí.
(New-Object -ComObject Shell.Application).MinimizeAll(); Start-Sleep 2; $env:AXENTRA_RITMO = '1'
Save-Dock 'abajo'; $dock = Start-Process $exe -ArgumentList '--dock' -PassThru; Start-Sleep 14
$quiet = [D.Api]::Animates(); Write-Host "MEDIDA animación de Windows con el dock: $quiet; dock en $((Dock-Box) -join ',')"
$form = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Add-Type -AssemblyName System.Windows.Forms; `$f = [Windows.Forms.Form]::new(); `$f.Text = 'Prueba del genio'; `$f.BackColor = 'Magenta'; `$f.StartPosition = 'Manual'; `$f.SetBounds(150, 90, 620, 420); `$f.ShowDialog()"
foreach ($wait in 1..40) { Start-Sleep 1; $window = [D.Api]::FindWindowW([NullString]::Value, 'Prueba del genio'); if ($window -ne [IntPtr]::Zero) { break } }; Start-Sleep 3; Write-Host "MEDIDA ventana de prueba: $window a los $wait s"; if ($window -eq [IntPtr]::Zero) { throw 'La ventana de prueba no se ha abierto' }; [D.Api]::ShowWindow($window, 5) | Out-Null; [D.Api]::SetForegroundWindow($window) | Out-Null; [D.Api]::SetCursorPos(20, 60) | Out-Null; Start-Sleep 2
$problems = @()
# Las medidas de tiempo dependen de lo cargado que vaya el equipo de pruebas: lo que falla se mide otra vez, y cuenta la segunda.
function Click-Here { [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
function Test-Genie($place, [switch]$button) {
  $known = @($script:problems); Measure-Genie $place -button:$button; if ($script:problems.Count -eq $known.Count) { return }
  Write-Host "MEDIDA se repite ($place): $($script:problems[$known.Count..99] -join '; ')"; $script:problems = $known
  [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 3; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1; Measure-Genie $place -button:$button
}
function Measure-Genie($place, [switch]$button, [switch]$again) {
  $before = [D.Api]::Pink([D.Api]::Shot())
  if ($button) {
    # Con el ratón de verdad, en el botón de minimizar: la imagen ya tiene que estar detrás cuando la ventana se va.
    $at = [int[]]::new(4); [D.Api]::GetWindowRect($window, $at) | Out-Null; [D.Api]::SetCursorPos($at[2] - 120, $at[1] + 16) | Out-Null; Start-Sleep -Milliseconds 500
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 110; $held = [D.Api]::FindWindowW([NullString]::Value, 'Genio de Axentra') -ne [IntPtr]::Zero; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 1100)
    Write-Host "MEDIDA botón de minimizar ${place}: imagen preparada $held, minimizada $([D.Api]::IsIconic($window))"; if (-not $held) { $script:problems += "La imagen no se prepara al apretar el botón ($place)" }
  } else { [D.Api]::Film($window, 6, 1100) }
  $steps = foreach ($i in 0..([D.Api]::Shots.Count - 1)) { , @([D.Api]::Times[$i], [D.Api]::Pink([D.Api]::Shots[$i])) }
  Write-Host "MEDIDA genio $place, antes $($before -join ','): $(($steps | ForEach-Object { "$($_[0]) ms $($_[1] -join ',')" }) -join ' | ')"
  # Si la cámara se ha quedado parada no se sabe qué ha pasado: se graba otra vez, una sola.
  $gap = (1..($steps.Count - 1) | ForEach-Object { $steps[$_][0] - $steps[$_ - 1][0] } | Measure-Object -Maximum).Maximum
  if ($gap -gt 120 -and -not $again) { Write-Host "MEDIDA cámara parada $gap ms ($place): se repite"; Start-Sleep 2; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2; Measure-Genie $place -button:$button -again; return }
  $stripe = (0..($steps.Count - 1) | Where-Object { $steps[$_][1][0] -gt $before[0] * 0.05 } | ForEach-Object { [D.Api]::Stripe([D.Api]::Shots[$_]) } | Measure-Object -Maximum).Maximum
  Write-Host "MEDIDA raya negra ${place}: $stripe de cada 100 líneas"; if ($stripe -gt 15) { $script:problems += "La ventana se va con una raya negra al lado ($place)" }
  $none = @($steps | Where-Object { $_[1][0] -eq 0 }).Count; Write-Host "MEDIDA hueco ${place}: $none fotos sin la ventana ni su icono"; $blank = 0; foreach ($i in 0..($steps.Count - 1)) { if ($steps[$i][1][0] -eq 0 -and $blank++ -lt 2) { Save-Shot "genio-hueco-$place-$i" ([D.Api]::Shots[$i]) } }
  $half = @($steps | Where-Object { $_[1][0] -gt $before[0] * 0.05 -and $_[1][0] -lt $before[0] * 0.8 }).Count
  foreach ($i in 0, ([int]($steps.Count * 0.18)), ([int]($steps.Count * 0.28))) { Save-Shot "genio-$place-$i" ([D.Api]::Shots[$i]) }
  Start-Sleep 2; $still = [D.Api]::Shot(); $photo = [D.Api]::Pink($still); $box = Dock-Box; Save-Shot "genio-$place-quieto" $still
  Write-Host "MEDIDA genio ${place}: $half fotos a medio camino de $($steps.Count); en el dock hay $($photo -join ','); dock en $($box -join ',')"
  $still = 0; foreach ($s in $steps) { if ($s[1][0] -gt $before[0] * 0.97 -and [Math]::Abs($s[1][1] - $before[1]) + [Math]::Abs($s[1][2] - $before[2]) + [Math]::Abs($s[1][3] - $before[3]) + [Math]::Abs($s[1][4] - $before[4]) -lt 20) { $still = $s[0] } }; Write-Host "MEDIDA quieta ${place}: hasta los $still ms"; # La cámara hace una foto cada 15 a 40 ms, así que 200 medidos pueden ser 240. Con el teclado no hay aviso previo: la imagen se hace al irse, y aquí la tarjeta gráfica es de mentira.
  # El equipo de pruebas no tiene tarjeta gráfica: juntar cada imagen le cuesta mucho más, y antes de moverse hay que esperar a dos.
  if ($still -gt $(if ($button) { 280 } else { 450 })) { $script:problems += "La ventana se queda parada antes de moverse ($place)" }
  # Al llegar está medio transparente sobre su icono y su color ya no es el puro: eso no es un hueco. Lo es si falta estando aún entera o a medias.
  $lost = @(1..($steps.Count - 1) | Where-Object { $steps[$_][1][0] -eq 0 -and $steps[$_ - 1][1][0] -gt $before[0] * 0.05 }).Count + [int]($steps[0][1][0] -eq 0)
  if ($button -and $lost -gt 0) { $script:problems += "La ventana parpadea al pulsar minimizar ($place)" }
  if ($none -gt 2) { $script:problems += "La ventana desaparece un momento al irse ($place)" }
  if ($half -lt 3) { $script:problems += "La ventana no se mueve hacia el dock ($place)" }
  if ($photo[0] -lt 60 -or $photo[1] -lt $box[0] -or $photo[3] -gt $box[2] -or $photo[2] -lt $box[1] -or $photo[4] -gt $box[3]) { $script:problems += "La foto de la ventana no está en el dock ($place)"; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2; return }
  $x = [int](($photo[1] + $photo[3]) / 2); $y = [int](($photo[2] + $photo[4]) / 2); [D.Api]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 900
  $spot = [D.Api]::Pink([D.Api]::Shot()); [D.Api]::SetCursorPos([int](($spot[1] + $spot[3]) / 2), [int](($spot[2] + $spot[4]) / 2)) | Out-Null; Start-Sleep -Milliseconds 500
  [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 1100)
  $back = foreach ($i in 0..([D.Api]::Shots.Count - 1)) { , @([D.Api]::Times[$i], [D.Api]::Pink([D.Api]::Shots[$i])) }
  $pause = (1..($back.Count - 1) | ForEach-Object { $back[$_][0] - $back[$_ - 1][0] } | Measure-Object -Maximum).Maximum
  if ($pause -gt 120 -and -not $again) { Write-Host "MEDIDA cámara parada $pause ms al volver ($place): se repite"; [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; Start-Sleep 2; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2; Measure-Genie $place -button:$button -again; return }
  $half = @($back | Where-Object { $_[1][0] -gt $before[0] * 0.05 -and $_[1][0] -lt $before[0] * 0.8 }).Count; $hole = @($back | Where-Object { $_[1][0] -eq 0 }).Count; $gap = 0; $seen = $false; foreach ($s in $back) { if ($s[1][0] -gt $before[0] * 0.95) { $seen = $true } elseif ($seen) { $gap++ } }
  Write-Host "MEDIDA vuelta ${place}: $(($back | ForEach-Object { "$($_[0]) ms $($_[1][0])" }) -join ' | '); $half a medio camino, huecos $hole, parpadeos $gap, minimizada $([D.Api]::IsIconic($window))"
  [D.Api]::SetCursorPos($size.Width - 200, 60) | Out-Null; Start-Sleep 2; $after = [D.Api]::Pink([D.Api]::Shot()); Save-Shot "genio-$place-vuelta" ([D.Api]::Shot()); Write-Host "MEDIDA al volver ${place}: $($after -join ',')"
  if ([D.Api]::IsIconic($window)) { $script:problems += "La ventana no vuelve ($place)" }
  if ($hole -gt 1) { $script:problems += "El icono desaparece antes de que salga la ventana ($place)" }
  if ($half -lt 2) { $script:problems += "La ventana no sale del dock ($place)" }
  if ($gap -gt 0) { $script:problems += "La ventana parpadea al volver ($place)" }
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
Test-Genie 'abajo'
Test-Genie 'abajo' -button
Test-Genie 'abajo' -button
Test-Genie 'abajo' -button
# Con otra ventana detrás, en el mismo sitio: la imagen que se mueve es la de la que se va, también si tiene algo delante.
$other = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Add-Type -AssemblyName System.Windows.Forms; `$f = [Windows.Forms.Form]::new(); `$f.Text = 'La de detrás'; `$f.BackColor = 'Lime'; `$f.StartPosition = 'Manual'; `$f.SetBounds(150, 90, 620, 420); `$c = [Windows.Forms.Form]::new(); `$c.Text = 'Algo delante'; `$c.BackColor = 'Black'; `$c.FormBorderStyle = 'None'; `$c.ShowInTaskbar = `$false; `$c.TopMost = `$true; `$c.StartPosition = 'Manual'; `$c.SetBounds(140, 480, 40, 40); `$t = [Windows.Forms.Timer]::new(); `$t.Interval = 300; `$t.Add_Tick({ if ((Test-Path '$env:TEMP/delante') -and -not `$c.Visible) { `$c.Show() } }); `$t.Start(); `$f.ShowDialog()"
foreach ($wait in 1..30) { Start-Sleep 1; $back = [D.Api]::FindWindowW([NullString]::Value, 'La de detrás'); if ($back -ne [IntPtr]::Zero) { break } }; Start-Sleep 2; if ($back -eq [IntPtr]::Zero) { throw 'La ventana de detrás no se ha abierto' }
foreach ($case in 'otra detrás', 'algo delante') {
  if ($case -eq 'algo delante') { Set-Content "$env:TEMP/delante" 1; Start-Sleep 2 }
  [D.Api]::ShowWindow($window, 9) | Out-Null; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 2; Write-Host "MEDIDA con ${case}:"; Test-Genie 'abajo' -button
}
# La ventana de Axentra, que se dibuja su propio marco, con algo delante y una rosa grande detrás.
$own = Start-Process $exe -PassThru; $ours = [IntPtr]::Zero; foreach ($wait in 1..30) { Start-Sleep 1; $own.Refresh(); $ours = $own.MainWindowHandle; if ($ours -ne [IntPtr]::Zero) { break } }; Start-Sleep 4
[D.Api]::MoveWindow($window, 0, 30, $size.Width, 650, $true) | Out-Null; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1; [D.Api]::MoveWindow($ours, 90, 80, 760, 520, $true) | Out-Null; [D.Api]::SetForegroundWindow($ours) | Out-Null; Start-Sleep 2
foreach ($way in 'al irse', 'sin avisar') {
  $at = [int[]]::new(4); [D.Api]::GetWindowRect($ours, $at) | Out-Null; $worst = -1; $worstAt = 0
  if ($way -eq 'al irse') { [D.Api]::SetCursorPos($at[2] - 88, $at[1] + 25) | Out-Null; Start-Sleep -Milliseconds 400; Click-Here; [D.Api]::Film($ours, -1, 700) } else { [D.Api]::Film($ours, 6, 700) }
  foreach ($i in 0..([D.Api]::Shots.Count - 1)) { $s = [D.Api]::StripeOver([D.Api]::Shots[$i]); if ($s -gt $worst) { $worst = $s; $worstAt = $i } }; Save-Shot "propia-$($way -replace ' ')" ([D.Api]::Shots[[Math]::Max($worstAt, [int]([D.Api]::Shots.Count * 0.2))])
  Write-Host "MEDIDA ventana de Axentra ${way}: en $($at -join ','), raya en $worst de cada 100 líneas, minimizada $([D.Api]::IsIconic($ours))"; if ($worst -gt 15) { $problems += "La ventana de Axentra se va con una raya negra al lado ($way)" }
  if (-not [D.Api]::IsIconic($ours)) { $problems += "La ventana de Axentra no se minimiza ($way)" }
  [D.Api]::ShowWindow($ours, 9) | Out-Null; Start-Sleep 2; [D.Api]::SetForegroundWindow($ours) | Out-Null; Start-Sleep 1
}
Stop-Process $own -Force; [D.Api]::MoveWindow($window, 150, 90, 620, 420, $true) | Out-Null
Stop-Process $other -Force; Remove-Item "$env:TEMP/delante"; Start-Sleep 2; [D.Api]::ShowWindow($window, 9) | Out-Null; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 2
# Casi toda la pantalla: aquí se notan los escalones de los lados.
[D.Api]::MoveWindow($window, 10, 40, 1000, 620, $true) | Out-Null; Start-Sleep 1; $full = [D.Api]::Pink([D.Api]::Shot())
foreach ($way in 'al irse', 'al volver') {
  if ($way -eq 'al irse') { [D.Api]::Film($window, 6, 1100) } else {
    $spot = [D.Api]::Pink([D.Api]::Shot()); [D.Api]::SetCursorPos([int](($spot[1] + $spot[3]) / 2), [int](($spot[2] + $spot[4]) / 2)) | Out-Null; Start-Sleep 1; $spot = [D.Api]::Pink([D.Api]::Shot()); [D.Api]::SetCursorPos([int](($spot[1] + $spot[3]) / 2), [int](($spot[2] + $spot[4]) / 2)) | Out-Null; Start-Sleep -Milliseconds 500
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 1100)
  }
  $jumps = @(); $shown = $false; foreach ($i in 0..([D.Api]::Shots.Count - 1)) { $p = [D.Api]::Pink([D.Api]::Shots[$i]); if ($p[0] -gt $full[0] * 0.15 -and $p[0] -lt $full[0] * 0.8) { $jumps += [D.Api]::Jump([D.Api]::Shots[$i], $p[2], $p[4]); if (-not $shown) { $shown = $true; Save-Shot "genio-grande-$($way -replace ' ')" ([D.Api]::Shots[$i]) } } }
  $middle = ($jumps | Sort-Object)[[int][Math]::Floor($jumps.Count / 2)]; Write-Host "MEDIDA escalones ${way}: $($jumps -join ',') píxeles por línea, en medio $middle"
  if ($jumps.Count -eq 0) { $problems += "No se ha visto la ventana grande moverse ($way)" } elseif ($middle -gt 5) { $problems += "Los lados de la ventana salen en escalones ($way)" }
  Start-Sleep 2; [D.Api]::SetCursorPos(20, 60) | Out-Null; Start-Sleep 1
}
[D.Api]::ShowWindow($window, 9) | Out-Null; [D.Api]::MoveWindow($window, 150, 90, 620, 420, $true) | Out-Null; Start-Sleep 2; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1
# Apretar el botón y arrepentirse no deja nada puesto.
$at = [int[]]::new(4); [D.Api]::GetWindowRect($window, $at) | Out-Null; [D.Api]::SetCursorPos($at[2] - 120, $at[1] + 16) | Out-Null; Start-Sleep -Milliseconds 300; [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 150; [D.Api]::SetCursorPos(300, 300) | Out-Null; Start-Sleep -Milliseconds 100; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 1
$left = [D.Api]::FindWindowW([NullString]::Value, 'Genio de Axentra') -ne [IntPtr]::Zero; Write-Host "MEDIDA arrepentirse: queda la imagen $left, minimizada $([D.Api]::IsIconic($window))"; if ($left) { $problems += 'La imagen de la ventana se queda puesta' }
# En la barra de cristal entra en el icono de su programa, y al pulsarlo vuelve. Aquí no queda foto: se mira por dónde desaparece.
function Test-Bar {
  $known = @($script:problems); Measure-Bar; if ($script:problems.Count -eq $known.Count) { return }
  Write-Host "MEDIDA se repite (barra): $($script:problems[$known.Count..99] -join '; ')"; $script:problems = $known; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 3; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1; Measure-Bar
}
function Measure-Bar([switch]$again) {
  $before = [D.Api]::Pink([D.Api]::Shot()); [D.Api]::Film($window, 6, 900); $steps = foreach ($i in 0..([D.Api]::Shots.Count - 1)) { , @([D.Api]::Times[$i], [D.Api]::Pink([D.Api]::Shots[$i])) }
  Write-Host "MEDIDA genio barra: $(($steps | ForEach-Object { "$($_[0]) ms $($_[1] -join ',')" }) -join ' | ')"
  $gap = (1..($steps.Count - 1) | ForEach-Object { $steps[$_][0] - $steps[$_ - 1][0] } | Measure-Object -Maximum).Maximum
  if ($gap -gt 120 -and -not $again) { Write-Host "MEDIDA cámara parada $gap ms (barra): se repite"; Start-Sleep 2; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 2; Measure-Bar -again; return }
  $some = @($steps | Where-Object { $_[1][0] -gt 0 }); $last = $some[-1][1]; $half = @($some | Where-Object { $_[1][0] -lt $before[0] * 0.8 }).Count; $box = Dock-Box; $x = [int](($last[1] + $last[3]) / 2)
  foreach ($i in ([int]($steps.Count * 0.15)), ([int]($steps.Count * 0.3))) { Save-Shot "genio-barra-$i" ([D.Api]::Shots[$i]) }
  Write-Host "MEDIDA genio barra: $half fotos a medio camino; acaba en $($last -join ','); iconos en $($box -join ',')"
  if ($half -lt 3) { $script:problems += 'La ventana no se mueve hacia la barra' }
  if ($x -lt $box[0] -or $x -gt $box[2]) { $script:problems += 'La ventana no va a los iconos de la barra' }
  $y = $size.Height - 18; [D.Api]::SetCursorPos($x, $y) | Out-Null; Start-Sleep -Milliseconds 300; [D.Api]::SetCursorPos($x + 1, $y) | Out-Null; Start-Sleep -Milliseconds 300; Save-Shot 'barra-ampliada' ([D.Api]::Shot())
  [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 1000)
  $back = foreach ($shot in [D.Api]::Shots) { [D.Api]::Pink($shot)[0] }; $half = @($back | Where-Object { $_ -gt $before[0] * 0.05 -and $_ -lt $before[0] * 0.8 }).Count
  Write-Host "MEDIDA vuelta barra: $($back -join ' '); $half a medio camino, minimizada $([D.Api]::IsIconic($window))"
  if ([D.Api]::IsIconic($window)) { $script:problems += 'La ventana no vuelve de la barra'; [D.Api]::ShowWindow($window, 9) | Out-Null }
  elseif ($half -lt 2) { $script:problems += 'La ventana no sale de la barra con su forma' }
  # Pulsar el mismo icono una y otra vez, sin apartar el ratón: se esconde y vuelve.
  foreach ($turn in 1..3) {
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds $(@(1500, 800, 450)[$turn - 1]); $gone = [D.Api]::IsIconic($window)
    [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 1500; $there = -not [D.Api]::IsIconic($window)
    Write-Host "MEDIDA clics seguidos en el icono, vuelta ${turn}: se esconde $gone, vuelve $there"; if (-not ($gone -and $there)) { $script:problems += "El segundo clic en el icono no devuelve la ventana ($turn)"; [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 1 }
  }
  # Cambiar de idea a mitad de camino: da la vuelta y acaba en la pantalla.
  foreach ($turn in 1..2) {
    Click-Here; Start-Sleep -Milliseconds 210; Click-Here; [D.Api]::Film($window, -1, 800); $far = foreach ($shot in [D.Api]::Shots) { [D.Api]::Pink($shot)[0] }; Start-Sleep 1
    Write-Host "MEDIDA a mitad de camino, vuelta ${turn}: $($far -join ' '); minimizada $([D.Api]::IsIconic($window))"; if ([D.Api]::IsIconic($window)) { $script:problems += "La ventana no da la vuelta a mitad de camino ($turn)"; [D.Api]::ShowWindow($window, 9) | Out-Null }; Start-Sleep 1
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
  Test-Genie $place
}
Save-Dock 'abajo' @{ Style = 'barra'; WindowsKey = $true }; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 6; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1
Test-Sweep 'la barra'
Test-Bar
# Los casos en los que la ventana desaparecía sin más: con la barra apartada por una maximizada, y con un trozo fuera de la pantalla.
function Measure-Case($case) {
  $before = [D.Api]::Pink([D.Api]::Shot())[0]; if ($case -eq 'con un trozo fuera') {
    # Con el ratón en su botón: Axentra tiene que pedirle la imagen antes de que se vaya, porque en la pantalla no está entera.
    [D.Api]::SetCursorPos(360 - 120, 90 + 16) | Out-Null; Start-Sleep -Milliseconds 400; [D.Api]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 120; [D.Api]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); [D.Api]::Film($window, -1, 800)
  } else { [D.Api]::Film($window, 6, 800) }
  $far = foreach ($shot in [D.Api]::Shots) { [D.Api]::Pink($shot)[0] }
  $script:half = @($far | Where-Object { $_ -gt $before * 0.03 -and $_ -lt $before * 0.8 }).Count; $script:away = [D.Api]::IsIconic($window)
  Write-Host "MEDIDA al minimizar ${case}: antes $before; $($far -join ' '); $half a medio camino, minimizada $away"
  Save-Shot "caso-$($case -replace ' ', '-')" ([D.Api]::Shots[[int]([D.Api]::Shots.Count * 0.25)])
}
Save-Dock 'abajo' @{ Style = 'barra'; WindowsKey = $true; BarStepsAside = $true }; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 4
foreach ($case in 'con la barra apartada', 'con un trozo fuera') {
  foreach ($try in 1..2) {
    [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 1
    if ($case -eq 'con la barra apartada') { [D.Api]::ShowWindow($window, 3) | Out-Null } else { [D.Api]::MoveWindow($window, -260, 90, 620, 420, $true) | Out-Null }
    [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 3; Measure-Case $case
    [D.Api]::ShowWindow($window, 9) | Out-Null; Start-Sleep 1; [D.Api]::ShowWindow($window, 9) | Out-Null; [D.Api]::MoveWindow($window, 150, 90, 620, 420, $true) | Out-Null; Start-Sleep 1
    if ($half -ge 2 -and $away) { break }
  }
  if ($half -lt 2 -or -not $away) { $problems += "La ventana se va sin animación $case" }
}
Save-Dock 'abajo' @{ Style = 'barra'; WindowsKey = $true }; [Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Releer').Set() | Out-Null; Start-Sleep 4; [D.Api]::SetForegroundWindow($window) | Out-Null; Start-Sleep 1
Test-Launcher
# Sin ventanas de por medio no gasta, y al irse Windows recupera su animación.
Stop-Process $form -Force; Start-Sleep 3; $dock.Refresh(); $busy = $dock.TotalProcessorTime; Start-Sleep 10; $dock.Refresh(); $rest = [int]($dock.TotalProcessorTime - $busy).TotalMilliseconds; $memory = [int]($dock.PrivateMemorySize64 / 1MB)
[Threading.EventWaitHandle]::OpenExisting('Axentra.Dock.Salir').Set() | Out-Null; Start-Sleep 5
Write-Host "MEDIDA quieto 10 s: $rest ms, $memory MB; animación de Windows al salir: $([D.Api]::Animates())"
Get-Content $log -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "REGISTRO $_" }
if ($quiet -ne 0) { $problems += 'La animación de Windows sigue encendida con el genio' }
if ([D.Api]::Animates() -ne 1) { $problems += 'Windows se queda sin su animación' }
if (Select-String -Path $log -Pattern 'RITMO genio.* tiras' -ErrorAction SilentlyContinue) { $problems += 'La ventana no la dibuja la tarjeta gráfica' }
if ($rest -gt 900) { $problems += 'El dock gasta estando quieto' }
if (Select-String -Path $log -Pattern 'Error' -CaseSensitive -ErrorAction SilentlyContinue) { $problems += 'Hay errores en el registro' }
if ($problems) { throw ($problems -join '; ') }
