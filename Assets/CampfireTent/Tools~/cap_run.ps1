param([string]$Tag = "Fire", [string]$OutDir = "D:\VRChat Worlds\Campsite\renders\campfire_real", [int]$Seconds = 175)
# One desktop VRChat client on the last local export; grabs a PrintWindow still 1.5 s after each
# "[<Tag>] demo cam N name" log line, then saves the tagged log lines.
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
$before = @(Get-Process VRChat -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Id)
$logDir = "$env:USERPROFILE\AppData\LocalLow\VRChat\VRChat"
$oldLogs = @(Get-ChildItem $logDir -Filter "output_log*" | Select-Object -ExpandProperty FullName)
$roomId = (Get-Random -Minimum 1000000000 -Maximum 2147483647).ToString()
$url = "create?roomId=$roomId&hidden=true&name=BuildAndRun&url=file:///" + $world.Replace([string][char]92, "/").Replace(" ", "%20")
$vrc = "C:\Program Files (x86)\Steam\steamapps\common\VRChat\VRChat.exe"
Start-Process -FilePath $vrc -ArgumentList @("--url=$url", "--profile=0", "--enable-debug-gui", "--enable-sdk-log-levels", "--enable-udon-debug-logging", "--fps=0", "--no-vr", "-screen-fullscreen", "0", "-screen-width", "1600", "-screen-height", "900") -WorkingDirectory (Split-Path $vrc) | Out-Null
$p = $null
for ($i = 0; $i -lt 30 -and -not $p; $i++) { Start-Sleep 1; $p = Get-Process VRChat -ErrorAction SilentlyContinue | Where-Object { $before -notcontains $_.Id } | Select-Object -First 1 }
if (-not $p) { "no client"; exit 1 }
"pid $($p.Id)"
$log = $null
for ($i = 0; $i -lt 60 -and -not $log; $i++) { Start-Sleep 1; $log = Get-ChildItem $logDir -Filter "output_log*" | Where-Object { $oldLogs -notcontains $_.FullName } | Select-Object -First 1 }
"log $($log.FullName)"
$t0 = Get-Date; $seen = 0
while (((Get-Date) - $t0).TotalSeconds -lt $Seconds) {
  Start-Sleep -Milliseconds 300
  $lines = @(Select-String -Path $log.FullName -Pattern "\[$Tag\] demo cam (\d+) (\S+)" | ForEach-Object { $_.Matches[0] })
  while ($seen -lt $lines.Count) {
    $m = $lines[$seen]; $seen++
    Start-Sleep -Milliseconds 1500
    $p.Refresh()
    $f = Join-Path $OutDir ("{0}_{1}.png" -f $m.Groups[1].Value, $m.Groups[2].Value)
    try { [Still]::Save($p.MainWindowHandle, $f); "still $f" } catch { "still failed $f" }
  }
  if ($p.HasExited) { "client exited"; break }
}
if (-not $p.HasExited) { $p | Stop-Process -Force }
Start-Sleep 1
Select-String -Path $log.FullName -Pattern "\[$Tag\]|\[Fire\] sfx|Exception|halt|UdonVM" | ForEach-Object { $_.Line } | Set-Content -Encoding utf8 (Join-Path $OutDir "log.txt")
"lines $((Get-Content (Join-Path $OutDir 'log.txt')).Count)"
