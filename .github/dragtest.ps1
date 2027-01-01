Add-Type -AssemblyName System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class U {
  [StructLayout(LayoutKind.Sequential)] public struct P { public int X, Y; }
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref P p);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
'@
[U]::SetProcessDPIAware() | Out-Null
$settings = "$env:LOCALAPPDATA\PcStats\settings.json"
Remove-Item $settings -ErrorAction SilentlyContinue
$app = Start-Process dist/PcStats.exe -PassThru
Start-Sleep 8
$app.Refresh()
$h = $app.MainWindowHandle
[U]::SetForegroundWindow($h) | Out-Null
$origin = New-Object U+P
[U]::ClientToScreen($h, [ref]$origin) | Out-Null
$rect = New-Object U+R
[U]::GetClientRect($h, [ref]$rect) | Out-Null
"client $($rect.Rt) x $($rect.B) at $($origin.X),$($origin.Y)"
function At($x, $y) { [U]::SetCursorPos($origin.X + $x, $origin.Y + $y) | Out-Null; [U]::mouse_event(1, 0, 0, 0, [UIntPtr]::Zero) }
function Shot($name) {
  $bmp = New-Object Drawing.Bitmap $rect.Rt, $rect.B
  $g = [Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($origin.X, $origin.Y, 0, 0, $bmp.Size)
  $bmp.Save("$PWD\$name.png"); $g.Dispose(); $bmp.Dispose()
  "SHOT $name $([Convert]::ToBase64String([IO.File]::ReadAllBytes("$PWD\$name.png")))"
}
# Drag the processor box (left) onto the graphics box (right).
At 120 150; [U]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 100
foreach ($i in 1..20) { At (120 + $i * 28) (150 + $i * 2); Start-Sleep -Milliseconds 20 }
Start-Sleep -Milliseconds 40
Shot 'dragging'
Start-Sleep 1
[U]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep 2
Shot 'dropped'
$app.CloseMainWindow() | Out-Null
if (-not $app.WaitForExit(15000)) { Stop-Process -Id $app.Id -Force; throw 'Did not close' }
$saved = (Get-Content $settings -Raw | ConvertFrom-Json).CardOrder
"saved order: $($saved -join ', ')"
if ($saved[0] -ne 'Graphics' -or $saved[1] -ne 'Processor') { throw 'The boxes did not swap' }
