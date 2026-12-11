param(
    [string]$action = "shot",
    [string]$arg = "",
    [string]$out = "",
    [int]$x = 0,
    [int]$y = 0
)

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public class UiTool {
  public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
  [DllImport("user32.dll")] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
  [DllImport("user32.dll")] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

  public static IntPtr FindTitle(string title) {
    IntPtr found = IntPtr.Zero;
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var t = new StringBuilder(256); GetWindowText(h, t, 256);
      if (t.ToString().Contains(title)) { found = h; return false; }
      return true;
    }, IntPtr.Zero);
    return found;
  }

  public static int CloseAlerts() {
    int n = 0;
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var c = new StringBuilder(64); GetClassName(h, c, 64);
      var t = new StringBuilder(256); GetWindowText(h, t, 256);
      if (c.ToString() == "#32770" && t.ToString().Contains("Windows")) {
        PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
        n++;
      }
      return true;
    }, IntPtr.Zero);
    return n;
  }
}
"@

[UiTool]::SetProcessDPIAware() | Out-Null
[UiTool]::CloseAlerts() | Out-Null
Start-Sleep -Milliseconds 300

function Save-Window([IntPtr]$hwnd, [string]$path) {
    $rect = New-Object UiTool+RECT
    [UiTool]::GetWindowRect($hwnd, [ref]$rect) | Out-Null
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($rect.Left, $rect.Top, 0, 0, (New-Object System.Drawing.Size $w, $h))
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Output ("SAVED " + $path + " " + $w + "x" + $h)
}

$proc = Get-Process MiniGet -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "WINDOW_NOT_FOUND"; exit 1 }
$hwnd = $proc.MainWindowHandle
[UiTool]::SetForegroundWindow($hwnd) | Out-Null
Start-Sleep -Milliseconds 400

$rect = New-Object UiTool+RECT
[UiTool]::GetWindowRect($hwnd, [ref]$rect) | Out-Null
$w = $rect.Right - $rect.Left
$h = $rect.Bottom - $rect.Top
$scale = $w / 520.0

switch ($action) {
    "shot" {
        Save-Window $hwnd $arg
    }
    "shotwindow" {
        $target = [UiTool]::FindTitle($arg)
        if ($target -eq [IntPtr]::Zero) { Write-Output "TARGET_NOT_FOUND"; exit 1 }
        Save-Window $target $out
    }
    "click" {
        $px = [int]($rect.Left + $x * $scale)
        $py = [int]($rect.Top + $y * $scale)
        [UiTool]::SetCursorPos($px, $py) | Out-Null
        Start-Sleep -Milliseconds 120
        [UiTool]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
        [UiTool]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
        Write-Output ("CLICKED " + $px + "," + $py)
    }
    "alerts" {
        Write-Output ("CLOSED_ALERTS " + [UiTool]::CloseAlerts())
    }
    default {
        Write-Output ("UNKNOWN_ACTION " + $action)
    }
}
