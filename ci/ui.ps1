# Drives Lumen in sample mode with real touch input and takes screenshots.
# Fails when Lumen closes by itself, logs an unhandled error, or a control it expects is missing.
# For a throwaway Windows machine such as a GitHub runner: it takes over touch and the screen.
param([string]$Exe, [string]$Theme, [string]$Out, [int]$Hour = 12, [string]$Tag, [string[]]$Only)
$ErrorActionPreference = 'Stop'
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Threading;
public static class Touch {
  [StructLayout(LayoutKind.Sequential)] public struct P { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rg, B; }
  [StructLayout(LayoutKind.Sequential)] public struct Info { public uint type, id, frame, flags; public IntPtr device, target; public P px, hm, pxRaw, hmRaw; public uint time, history; public int data; public uint keys; public ulong perf; public int button; }
  [StructLayout(LayoutKind.Sequential)] public struct T { public Info info; public uint flags, mask; public R contact, raw; public uint orientation, pressure; }
  [DllImport("user32.dll", SetLastError=true)] static extern bool InitializeTouchInjection(uint count, uint mode);
  [DllImport("user32.dll", SetLastError=true)] static extern bool InjectTouchInput(uint count, T[] contacts);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public static string Title() { var s = new System.Text.StringBuilder(256); GetWindowText(GetForegroundWindow(), s, 256); return s.ToString(); }
  public static void Hold(int x, int y) { Send(x, y, 0x10000 | 2 | 4); for (int i = 0; i < 70; i++) { Thread.Sleep(16); Send(x, y, 0x20000 | 2 | 4); } Send(x, y, 0x40000); }
  public static void Start() { if (!InitializeTouchInjection(1, 1)) throw new Exception("touch init " + Marshal.GetLastWin32Error()); }
  static void Send(int x, int y, uint flags) {
    var t = new T(); t.info.type = 2; t.info.flags = flags; t.info.px.X = x; t.info.px.Y = y; t.mask = 7; t.orientation = 90; t.pressure = 32000;
    t.contact.L = x - 2; t.contact.Rg = x + 2; t.contact.T = y - 2; t.contact.B = y + 2;
    if (!InjectTouchInput(1, new[] { t })) throw new Exception("touch " + Marshal.GetLastWin32Error());
  }
  public static void Drag(int x1, int y1, int x2, int y2, int steps) {
    Send(x1, y1, 0x10000 | 2 | 4); Thread.Sleep(30);
    for (int i = 1; i <= steps; i++) { Send(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps, 0x20000 | 2 | 4); Thread.Sleep(16); }
    Send(x2, y2, 0x40000);
  }
  public static void Tap(int x, int y) { Send(x, y, 0x10000 | 2 | 4); Thread.Sleep(60); Send(x, y, 0x40000); }
}
'@
[void][Touch]::SetProcessDPIAware(); [Touch]::Start()
New-Item -ItemType Directory -Force $Out | Out-Null
$script:n = 0
function Shot($name) {
  Start-Sleep -Milliseconds 900
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $script:n++; $bmp.Save((Join-Path $Out ('{0}-{1:000}-{2}.jpg' -f $Tag, $script:n, $name)), [System.Drawing.Imaging.ImageFormat]::Jpeg); $g.Dispose(); $bmp.Dispose()
  "shot $($script:n) $name"
}
$work = Join-Path $env:RUNNER_TEMP "lumen-$Tag"; New-Item -ItemType Directory -Force $work | Out-Null
$script:failed = @()
function Fail($what) {
  $script:failed += "$($script:section): $what"; Write-Host "FAIL $($script:section): $what"
  # What was on screen, to tell a missing control from a wrong step.
  if ($script:root) {
    $seen = foreach ($e in $script:root.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)) { if (-not $e.Current.IsOffscreen -and $e.Current.Name) { $e.Current.Name } }
    Write-Host "     on screen: $(($seen | Select-Object -Unique -First 60) -join ' | ')"
  }
}
function Find($name) {
  $c = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
  foreach ($e in $script:root.FindAll('Descendants', $c)) {
    $r = $e.Current.BoundingRectangle
    if (-not $e.Current.IsOffscreen -and $r.Width -gt 0 -and $r.X -ge $script:win.X -and $r.Right -le $script:win.Right + 2 -and $r.Y -gt $script:win.Y + 30 -and $r.Bottom -le $script:win.Bottom + 2) { return $e }
  }
}
function TapE($e) { $r = $e.Current.BoundingRectangle; [Touch]::Tap([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)); Start-Sleep -Milliseconds 1200 }
# Says what it did to the log and returns true or false.
function Tap($name, [switch]$Optional) {
  $e = Find $name
  if (-not $e) { if ($Optional) { Write-Host "not shown: $name" } else { Fail "not found: $name" }; return $false }
  Write-Host "tap $name"; TapE $e; return $true
}
function Flip($name) {
  $e = Find $name
  if (-not $e) { Fail "switch not found: $name"; return }
  $r = $e.Current.BoundingRectangle; [Touch]::Tap([int]($r.X + 22), [int]($r.Bottom - 18)); Start-Sleep -Milliseconds 1200
}
function At($fx, $fy) { @([int]($script:win.X + $script:win.Width * $fx), [int]($script:win.Y + $script:win.Height * $fy)) }
function TapAt($fx, $fy) { $a = At $fx $fy; [Touch]::Tap($a[0], $a[1]); Start-Sleep -Milliseconds 1200 }
function Swipe($fx1, $fy1, $fx2, $fy2) { $a = At $fx1 $fy1; $b = At $fx2 $fy2; [Touch]::Drag($a[0], $a[1], $b[0], $b[1], 14); Start-Sleep -Milliseconds 1400 }
function Up { Swipe 0.6 0.9 0.6 0.25 }
function Down { Swipe 0.6 0.3 0.6 0.95 }
function SendText($text) { [System.Windows.Forms.SendKeys]::SendWait($text); Start-Sleep -Milliseconds 900 }
function GoTo($marker) {
  for ($i = 0; $i -lt 7 -and -not (Find $marker); $i++) { Swipe 0.85 0.5 0.35 0.5 }
  for ($i = 0; $i -lt 7 -and -not (Find $marker); $i++) { Swipe 0.4 0.5 0.9 0.5 }
  if (-not (Find $marker)) { Fail "page not reached: $marker" }
}
function Launch($extra) {
  Stop-App
  $arguments = @('--sample', '--window', '--hour', $Hour, '--music', 'playing') + $extra
  if ($Theme) { $arguments += @('--theme', "`"$Theme`"") }
  $script:app = Start-Process $Exe -ArgumentList $arguments -PassThru
  Start-Sleep 9
  # Windows staggers each new window, which soon puts part of it off the screen.
  $script:app.Refresh(); [void][Touch]::SetWindowPos($script:app.MainWindowHandle, [IntPtr]::Zero, 200, 60, 0, 0, 5); [void][Touch]::SetForegroundWindow($script:app.MainWindowHandle); Start-Sleep 1
  $script:root = [System.Windows.Automation.AutomationElement]::FromHandle($script:app.MainWindowHandle)
  $script:win = $script:root.Current.BoundingRectangle
  "window $($script:win.Width)x$($script:win.Height)"
}
function Stop-App { if ($script:app -and -not $script:app.HasExited) { Stop-Process -Id $script:app.Id; Start-Sleep 2 } }
function CloseNews { Start-Sleep 2; for ($i = 0; $i -lt 6 -and (Find "What's new") -and (Find 'Close'); $i++) { [void](Tap 'Close'); Start-Sleep 1 } }
# Sample mode starts a new log at each launch, so it is read before the next one.
function CheckLog {
  $logs = Join-Path $env:TEMP 'Lumen sample logs'
  if (-not (Test-Path $logs)) { return }
  foreach ($line in Get-ChildItem $logs -File -Recurse | Select-String -Pattern 'Unhandled|Unnoticed') { Fail "in the log: $($line.Line)" }
  Get-ChildItem $logs -File -Recurse | Get-Content | Add-Content (Join-Path $Out "$Tag-log.txt")
}
function Stop-App {
  if (-not $script:app) { return }
  if ($script:app.HasExited) { Fail "Lumen closed by itself (exit code $($script:app.ExitCode))" }
  else { Stop-Process -Id $script:app.Id; Start-Sleep 2 }
  CheckLog
  $script:app = $null
}
function Section($name, [scriptblock]$body, $extra = @()) {
  if ($Only -and $Only -notcontains $name) { return }
  "== $name"
  $script:section = $name; $script:ran++
  try { Launch $extra; if ($extra -notcontains 'setup') { CloseNews }; & $body }
  catch { Fail "$_"; try { Shot "error-$name" } catch {} }
  Stop-App
}
# Uses the Windows file picker.
function Choose($button, $path) {
  if (-not (Tap $button)) { return }
  Start-Sleep 2
  if ([Touch]::Title() -notmatch '^(Open|Save As)$') { Fail "$button opened no file picker"; Shot 'no-picker'; return }
  SendText "$path{ENTER}"; Start-Sleep 3
  if ([Touch]::Title() -match '^(Open|Save As|Confirm Save As)$') { Fail "$button left the file picker open"; Shot 'picker-stuck'; SendText '{ESC}{ESC}' }
}

# An old 1.1.2 backup: two lights of the sample account.
$old = Join-Path $work 'old-112.lumenbackup'
$themeJson = if ($Theme) { ', "themeId": "' + (Split-Path $Theme -Leaf) + '"' } else { '' }
Set-Content $old -Encoding ascii ('{"app":"Lumen","formatVersion":1,"createdAt":"2026-12-29T10:00:00+00:00","appVersion":"1.1.2","settings":{"lights":[{"id":"l1","name":"Old backup lamp","bulbIds":["sample-floor-lamp-1"]},{"id":"l2","name":"Old backup desk","bulbIds":["sample-desk-lamp-1"]}],"pinnedLightIds":["l1","l2"],"placeName":"Newcastle","latitude":0,"longitude":0' + $themeJson + '}}')
$script:ran = 0
$long = Join-Path $work 'long.lumenbackup'
$many = @('{"id":"l0","name":"Floor lamp","bulbIds":["sample-floor-lamp-1"]}') + (1..60 | ForEach-Object { '{"id":"x' + $_ + '","name":"Upstairs reading corner lamp number ' + $_ + '","bulbIds":["gone-' + $_ + '"]}' })
Set-Content $long -Encoding ascii ('{"app":"Lumen","formatVersion":1,"createdAt":"2026-12-29T10:00:00+00:00","appVersion":"1.1.2","settings":{"lights":[' + ($many -join ',') + ']}}')
$junk = Join-Path $work 'junk.lumenbackup'; Set-Content $junk 'this is not a backup' -Encoding ascii
$zip = Join-Path $work 'new.lumenbackup'

Section 'home' {
  Shot 'home'
  $e = Find 'Floor lamp'; if ($e) { $r = $e.Current.BoundingRectangle; [Touch]::Hold([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)); Shot 'light-panel'; TapAt 0.1 0.97 }
  if (Tap 'Select') { [void](Tap 'Ceiling'); Shot 'selecting' }
  Launch @(); CloseNews
  Up; Shot 'home-scrolled'; Down
  if (Tap 'Edit Home') { Shot 'edit-home'; if (Tap 'Choose lights') { Shot 'choose-lights'; Swipe 0.5 0.7 0.5 0.3; Shot 'choose-lights-end'; [void](Tap 'Cancel') }; [void](Tap 'Done') }
  TapAt 0.19 0.91; Shot 'edit-colours'
}
Section 'pages' {
  GoTo 'Edit routine'; Shot 'routines'
  if (Tap 'Edit routine') { Shot 'routine-lights'; if (Tap 'Schedule') { Shot 'routine-schedule' }; if (Tap 'Delete') { Shot 'routine-delete-question'; TapAt 0.05 0.5 }; [void](Tap 'Cancel'); Shot 'routines-after' }
  GoTo 'Show album art full screen'; Shot 'music'
  if (Tap 'Show album art full screen') { Shot 'album-art'; TapAt 0.5 0.5; Shot 'album-art-after-tap'; Launch @(); CloseNews }
  GoTo 'Forecast'; Shot 'weather'; Up; Shot 'weather-end'
  GoTo 'Restart Lumen'; Shot 'system'
  if (Tap 'Activity log') { Shot 'log'; Swipe 0.5 0.7 0.5 0.3; Shot 'log-end'; if (Tap 'Problems only') { Shot 'log-problems' }; [void](Tap 'Close') }
  foreach ($b in 'Restart Lumen', 'Exit Lumen', 'Restart device', 'Shut down device') { if (Tap $b) { Shot ($b.ToLower().Replace(' ', '-')); if (-not (Tap 'Cancel' -Optional)) { TapAt 0.05 0.5 } } }
  if (Tap 'Suggest a feature') { Shot 'suggest'; [void](Tap 'Close') }
  if (Tap "What's new") { Shot 'whats-new'; [void](Tap 'Close') }
}
Section 'movies' {
  GoTo 'View genres'; Shot 'movies'
  Up; Shot 'movies-scrolled'; Up; Up; Shot 'movies-end'; Down; Down; Down
  Flip 'My services'; Shot 'movies-my-services'; Flip 'My services'
  if (Tap 'Choose') { Shot 'services'; [void](Tap 'Cancel') }
  if (Tap 'TV') {
    $edit = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Edit)
    $box = $script:root.FindAll('Descendants', $edit) | Where-Object { -not $_.Current.IsOffscreen } | Select-Object -First 1
    if ($box) {
      TapE $box; SendText 'the'; Start-Sleep 2; Shot 'search'
      TapAt 0.95 0.97
      GoTo 'Restart Lumen'; GoTo 'View genres'; Shot 'search-after-return'
      $box = $script:root.FindAll('Descendants', $edit) | Where-Object { -not $_.Current.IsOffscreen } | Select-Object -First 1
      TapE $box; Shot 'search-focused'
      $all = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Button)
      $buttons = @($box.FindAll('Descendants', $all) | Where-Object { $_.Current.BoundingRectangle.Width -gt 0 } | Sort-Object { $_.Current.BoundingRectangle.X })
      "search box buttons: $(($buttons | ForEach-Object { $_.Current.Name + '/' + $_.Current.AutomationId }) -join ', ')"
      $x = $buttons | Where-Object { $_.Current.AutomationId -eq 'DeleteButton' } | Select-Object -First 1
      if (-not $x -and $buttons.Count -gt 1) { $x = $buttons[0] }
      if ($x) { TapE $x } else { $r = $box.Current.BoundingRectangle; [Touch]::Tap([int]($r.Right - 55), [int]($r.Y + $r.Height / 2)); Start-Sleep 1 }
      Shot 'search-cleared'
    } else { Fail 'no search box' }
  }
}
Section 'title' {
  GoTo 'View genres'
  if (Tap 'View genres') {
    Shot 'genres'; Swipe 0.85 0.5 0.35 0.5; Shot 'genres-after-swipe'; Up; Up; Shot 'genres-end'; Down; Down
    if (Tap 'Action') { Shot 'genre-picked' }
    [void](Tap 'Back'); Shot 'movies-after-genres'; [void](Tap 'Clear')
  }
  if (Tap 'Nine Fathoms') {
    Start-Sleep 2; Shot 'title'
    Swipe 0.85 0.35 0.35 0.35; Shot 'title-after-swipe'
    Swipe 0.9 0.88 0.35 0.88; Swipe 0.9 0.88 0.2 0.88; Shot 'watch-on-end'
    if (Tap 'More') { Shot 'description-open'; Up; Shot 'description-open-scrolled'; Down; [void](Tap 'Less'); Shot 'description-closed' }
    [void](Tap 'Back')
  }
}
function OpenSettings { if (Tap 'System') { [void](Tap 'Lumen settings') } }
Section 'settings' {
  OpenSettings; Shot 'settings'; Up; Shot 'settings-end'; Down; Down
  if (Tap 'Meross account') { Shot 'account'; if (Tap 'Sign out') { Shot 'sign-out-question'; TapAt 0.05 0.9 }; [void](Tap 'Meross account') }
  if (Tap 'Speaker') { Shot 'speakers'; TapAt 0.05 0.9 }
  if (Tap 'Movies & TV') { Shot 'movies-key'; [void](Tap 'Close') }
  if (Tap 'Page order') { Shot 'page-order'; [void](Tap 'Cancel') }
  Up
  if (Tap 'Updates') {
    Shot 'updates'; Flip 'Install updates automatically'; Shot 'updates-off'; [void](Tap 'Close')
    if (Tap 'Updates') { Shot 'updates-reopened'; Flip 'Install updates automatically'; if (Tap "What's new") { Shot 'updates-whats-new' }; [void](Tap 'Close') }
  }
  Launch @(); CloseNews; OpenSettings
  if (Tap 'Weather location') { Shot 'place'; if (Tap 'Town') { SendText 'Newc'; Start-Sleep 2; Shot 'place-typed' }; TapAt 0.05 0.9; if (-not (Tap 'Back' -Optional)) { [void](Tap 'Done' -Optional) }; Shot 'place-back' }
  Launch @(); CloseNews; OpenSettings
  if (Tap 'Lights & groups') { Shot 'setup-choose'; Up; Up; Shot 'setup-choose-end'; if (Tap 'Next') { Shot 'setup-group'; Up; Shot 'setup-group-end'; [void](Tap 'Back') }; [void](Tap 'Back'); Shot 'setup-left' }
}
Section 'updates' {
  OpenSettings; Up
  if (Tap 'Updates') {
    Shot 'updates'; Flip 'Install updates automatically'; Shot 'updates-off'; [void](Tap 'Close')
    if (Tap 'Updates') { Shot 'updates-reopened'; Flip 'Install updates automatically'; Shot 'updates-on-again'; [void](Tap 'Close') }
  }
}
Section 'tour' {
  OpenSettings; Up
  if (Tap 'Replay tour') { for ($i = 1; $i -le 12; $i++) { Shot "tour-$i"; if (-not (Tap 'Next' -Optional)) { break } }; if (-not (Tap 'Done' -Optional)) { [void](Tap 'Skip' -Optional) }; Shot 'after-tour' }
}
Section 'backup' {
  OpenSettings; Up
  if (Tap 'Backup & restore') {
    Shot 'backup'
    Choose 'Export backup' $zip; Shot 'exported'
    "zip exists: $(Test-Path $zip) $((Get-Item $zip -ErrorAction SilentlyContinue).Length)"
    Choose 'Restore backup' $old; Shot 'old-confirm'
    if (Tap 'Restore') { Start-Sleep 3; Shot 'old-restored' }
    [void](Tap 'Close')
    [void](Tap 'Back'); GoTo 'Select'; Shot 'home-after-old'
    OpenSettings; Up
    if (Tap 'Backup & restore') {
      Choose 'Restore backup' $zip; Shot 'zip-confirm'
      if (Tap 'Restore') { Start-Sleep 4; Shot 'zip-restored' }
      [void](Tap 'Close')
      [void](Tap 'Back'); GoTo 'Select'; Shot 'home-after-zip'
      OpenSettings; Up; if (Tap 'Backup & restore') { Choose 'Restore backup' $junk; Shot 'junk-in-settings'; [void](Tap 'Close') }
    }
  }
}
function ToChoose {
  Shot 'welcome'
  if (Tap 'Get started') {
    Shot 'sign-in'
    # Made-up values: the sample account takes anything and sends nothing.
    $edit = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Edit)
    $box = $script:root.FindAll('Descendants', $edit) | Where-Object { -not $_.Current.IsOffscreen } | Select-Object -First 1
    if ($box) { TapE $box; SendText 'test@example.com{TAB}sample{ENTER}' } else { Fail 'no email box' }
    Start-Sleep 4; Shot 'first-choose'
  }
}
foreach ($case in @(@('zip', $zip), @('long', $long), @('old', $old))) {
  Section "setup-$($case[0])" {
    ToChoose
    if ($case[0] -eq 'zip') { Choose 'Restore backup' $junk; Shot 'first-junk'; Up; Up; Shot 'first-choose-end'; Down; Down }
    Choose 'Restore backup' $case[1]; Start-Sleep 2; Shot "first-restored-$($case[0])"
    Up; Up; Shot "first-restored-$($case[0])-end"
    if (Tap 'Done') { Start-Sleep 2; Shot "first-after-$($case[0])"; [void](Tap 'Skip' -Optional); Shot "first-home-$($case[0])" }
  } @('--view', 'setup')
}
Section 'themes' {
  OpenSettings
  if (Tap 'Theme') {
    Shot 'themes'; Swipe 0.5 0.7 0.5 0.35; Shot 'themes-end'
    if (Tap 'Remove' -Optional) { Shot 'remove-question'; if (Tap 'Remove theme') { Start-Sleep 2; Shot 'removed' } }
    [void](Tap 'Close'); Shot 'settings-after-themes'
  }
}
if (-not $script:ran) { $script:section = 'start'; Fail "no section matches $Only" }
if ($script:failed) { "`n$($script:failed.Count) problem(s):"; $script:failed; exit 1 }
"All screens passed"
