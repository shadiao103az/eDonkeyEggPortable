param(
    [string]$action = "",
    [string]$arg = "",
    [string]$arg2 = ""
)

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class UiaWin {
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, IntPtr extra);
  public static void ClickAt(int x, int y) {
    SetCursorPos(x, y);
    System.Threading.Thread.Sleep(120);
    mouse_event(0x0002, 0, 0, 0, IntPtr.Zero);
    mouse_event(0x0004, 0, 0, 0, IntPtr.Zero);
  }
}
"@

$proc = Get-Process MiniGet -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
if (-not $proc) { Write-Output "WINDOW_NOT_FOUND"; exit 1 }
[UiaWin]::SetForegroundWindow($proc.MainWindowHandle) | Out-Null
Start-Sleep -Milliseconds 300

$root = [System.Windows.Automation.AutomationElement]::FromHandle($proc.MainWindowHandle)

function Find-First($controlType) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $controlType)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-ByName($name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

function Find-VisibleByName($name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
    foreach ($e in $all) {
        if (-not $e.Current.IsOffscreen) { return $e }
    }
    return $null
}

function Invoke-Element($element) {
    if (-not $element) { return $false }
    $pattern = $null
    if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
        return $true
    }
    return $false
}

switch ($action) {
    "addlink" {
        $edit = Find-First ([System.Windows.Automation.ControlType]::Edit)
        if (-not $edit) { Write-Output "EDIT_NOT_FOUND"; exit 1 }
        $pattern = $null
        if (-not $edit.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) {
            Write-Output "VALUE_PATTERN_MISSING"; exit 1
        }
        $pattern.SetValue($arg)
        Start-Sleep -Milliseconds 400
        $button = Find-ByName $arg2
        if (Invoke-Element $button) { Write-Output "LINK_ADDED" } else { Write-Output "BUTTON_NOT_FOUND"; exit 1 }
    }
    "press" {
        $button = Find-VisibleByName $arg
        if (Invoke-Element $button) { Write-Output "PRESSED" } else { Write-Output "BUTTON_NOT_FOUND"; exit 1 }
    }
    "clickname" {
        $element = Find-VisibleByName $arg
        if (-not $element) { Write-Output "ELEMENT_NOT_FOUND"; exit 1 }
        $r = $element.Current.BoundingRectangle
        $px = [int]($r.Left + $r.Width / 2)
        $py = [int]($r.Top + $r.Height / 2)
        [UiaWin]::ClickAt($px, $py)
        Write-Output ("CLICKED " + $arg + " at " + $px + "," + $py + " size " + $r.Width + "x" + $r.Height)
    }
    "dump" {
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($e in $all) {
            $name = $e.Current.Name
            $type = $e.Current.ControlType.ProgrammaticName
            if ($name) {
                $r = $e.Current.BoundingRectangle
                Write-Output ($type + " | " + $name + " | " + [int]$r.Left + "," + [int]$r.Top + " " + [int]$r.Width + "x" + [int]$r.Height)
            }
        }
    }
    default {
        Write-Output ("UNKNOWN_ACTION " + $action)
    }
}
