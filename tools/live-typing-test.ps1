# Live typing test: start Retypo with RETYPO_LIVE_INJECTED=1 first, then
#   .\tools\live-typing-test.ps1 -Layout ru -Text "hello how are you " -File C:\path\test.txt
# It opens Notepad and presses real keys: don't touch the keyboard while it runs.
param([string]$Layout = "ru", [string]$Text = "hello how are you ", [string]$File)
# Types $Text as key presses (VK codes, like a real keyboard) into Notepad with the given layout on, then prints the text.
Add-Type -AssemblyName UIAutomationClient
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class K {
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr LoadKeyboardLayout(string id, uint flags);
    [DllImport("user32.dll")] public static extern short VkKeyScanEx(char c, IntPtr hkl);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll")] public static extern IntPtr GetKeyboardLayout(uint t);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
}
"@
$p = Start-Process notepad.exe -ArgumentList "`"$File`"" -PassThru
for ($i = 0; $i -lt 30; $i++) { Start-Sleep -Milliseconds 200; $h = [K]::GetForegroundWindow(); $fp = 0; [K]::GetWindowThreadProcessId($h, [ref]$fp) | Out-Null; if ($fp -eq $p.Id) { break } }
"foreground is notepad: $($fp -eq $p.Id)"
$en = [K]::LoadKeyboardLayout("00000409", 0); $ru = [K]::LoadKeyboardLayout("00000419", 0)
$hkl = if ($Layout -eq "ru") { $ru } else { $en }
[K]::PostMessage($h, 0x50, [IntPtr]::Zero, $hkl) | Out-Null
Start-Sleep -Milliseconds 600
function Lay { $t = [K]::GetWindowThreadProcessId($h, [ref]$null); "{0:X}" -f ([K]::GetKeyboardLayout($t).ToInt64() -band 0xFFFF) }
"layout before typing: " + (Lay)
foreach ($ch in $Text.ToCharArray()) {
    $r = [K]::VkKeyScanEx($ch, $en)   # the key a person presses for this Latin letter
    $vk = [byte]($r -band 0xFF); $shift = ($r -band 0x100) -ne 0
    $sc = [byte][K]::MapVirtualKey($vk, 0)
    if ($shift) { [K]::keybd_event(0x10, 0x2A, 0, [UIntPtr]::Zero) }
    [K]::keybd_event($vk, $sc, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 40
    [K]::keybd_event($vk, $sc, 2, [UIntPtr]::Zero)
    if ($shift) { [K]::keybd_event(0x10, 0x2A, 2, [UIntPtr]::Zero) }
    Start-Sleep -Milliseconds $(if ($ch -eq ' ') { 400 } else { 90 })
}
Start-Sleep 1
"layout after typing: " + (Lay)
$el = [System.Windows.Automation.AutomationElement]::FocusedElement
$tp = $null
"TEXT: [" + $el.Current.Name + "]"
