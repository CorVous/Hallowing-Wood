param([string]$OutDir = "D:\VRChat Worlds\Campsite\renders\cook\main", [int]$Clients = 2, [int]$Seconds = 120, [string]$Stills = "\[Cook\] state from|\[CampTour\] spot [01]$|\[Fire\] demo cam \d+ \S+")
# Desktop VRChat clients in one local instance of the last campsite export (_vrc_build.txt). Client 0 (the master)
# gets a PrintWindow still 1.5 s after the first log line matching each kind in $Stills (the first [Cook] state line
# = the view from spawn before the CampTour starts moving the player; CampTour spots 0 camp_close and 1 camp; fire
# demo cams when exported with -fireDemo). Saves every client's [Cook]/[Fire]/exception lines as log_N.txt.
# powershell -NoProfile -ExecutionPolicy Bypass -File cook_main_test.ps1 [-Clients 1] [-Seconds 40]
$code = @'
using System; using System.Drawing; using System.Drawing.Imaging; using System.Runtime.InteropServices;
public static class Still {
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  struct RECT { public int L, T, R, B; } struct POINT { public int X, Y; }
  public static void Save(IntPtr h, string path) {
    RECT wr; GetWindowRect(h, out wr); RECT cr; GetClientRect(h, out cr); POINT p = new POINT(); ClientToScreen(h, ref p);
    using (var b = new Bitmap(Math.Max(1, wr.R - wr.L), Math.Max(1, wr.B - wr.T), PixelFormat.Format32bppRgb)) {
      using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); PrintWindow(h, dc, 2); g.ReleaseHdc(dc); }
      using (var c = b.Clone(new Rectangle(p.X - wr.L, p.Y - wr.T, Math.Max(1, cr.R), Math.Max(1, cr.B)), PixelFormat.Format32bppRgb)) c.Save(path, ImageFormat.Png);
    }
  }
}
'@
Add-Type -TypeDefinition $code -ReferencedAssemblies System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null
$world = (Get-Content "D:\VRChat Worlds\Campsite\_vrc_build.txt")[1]
$logDir = "$env:USERPROFILE\AppData\LocalLow\VRChat\VRChat"
$roomId = (Get-Random -Minimum 1000000000 -Maximum 2147483647).ToString()
$url = "create?roomId=$roomId&hidden=true&name=CookMain&url=file:///" + $world.Replace([string][char]92, "/").Replace(" ", "%20")
$vrc = "C:\Program Files (x86)\Steam\steamapps\common\VRChat\VRChat.exe"
$procs = @(); $logs = @()
for ($c = 0; $c -lt $Clients; $c++) {
  $before = @(Get-Process VRChat -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
  $oldLogs = @(Get-ChildItem $logDir -Filter "output_log*" | Select-Object -ExpandProperty FullName)
  Start-Process -FilePath $vrc -ArgumentList @("--url=$url", "--profile=$c", "--enable-debug-gui", "--enable-sdk-log-levels", "--enable-udon-debug-logging", "--no-vr", "-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900") -WorkingDirectory (Split-Path $vrc) | Out-Null
  $p = $null
  for ($i = 0; $i -lt 30 -and -not $p; $i++) { Start-Sleep 1; $p = Get-Process VRChat -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id } | Select-Object -First 1 }
  if (-not $p) { "no client $c"; exit 1 }
  $log = $null
  for ($i = 0; $i -lt 60 -and -not $log; $i++) { Start-Sleep 1; $log = Get-ChildItem $logDir -Filter "output_log*" | Where-Object { $oldLogs -notcontains $_.FullName } | Select-Object -First 1 }
  "client $c pid $($p.Id) log $($log.FullName)"
  $procs += $p; $logs += $log.FullName
  if ($c -eq 0) { $t0 = Get-Date }
  # stills of client 0 while waiting for the next client
  if ($c -lt $Clients - 1) { $wait = (Get-Date).AddSeconds(15) } else { $wait = $t0.AddSeconds($Seconds) }
  if (-not $script:seenKinds) { $script:seenKinds = @{} }
  while ((Get-Date) -lt $wait) {
    Start-Sleep -Milliseconds 300
    foreach ($m in @(Select-String -Path $logs[0] -Pattern $Stills | ForEach-Object { $_.Matches[0].Value })) {
      $kind = $m -replace '\[Cook\] state from.*', 'spawn' -replace '\[CampTour\] spot ', 'tour_' -replace '\[Fire\] demo cam ', 'fire_' -replace ' ', '_'
      if ($script:seenKinds.ContainsKey($kind)) { continue }
      $script:seenKinds[$kind] = 1
      Start-Sleep -Milliseconds 1500
      $procs[0].Refresh()
      $f = Join-Path $OutDir ("{0}.png" -f $kind)
      try { [Still]::Save($procs[0].MainWindowHandle, $f); "still $f" } catch { "still failed $f" }
    }
    if ($procs[0].HasExited) { "client 0 exited"; break }
  }
}
$procs | Where-Object { -not $_.HasExited } | Stop-Process -Force
Start-Sleep 1
for ($c = 0; $c -lt $logs.Count; $c++) {
  Select-String -Path $logs[$c] -Pattern "\[Cook\]|\[Fire\] demo|Exception|halted|UdonVM" | ForEach-Object { $_.Line } | Set-Content -Encoding utf8 (Join-Path $OutDir "log_$c.txt")
  "log_$c lines $((Get-Content (Join-Path $OutDir "log_$c.txt")).Count)"
}
