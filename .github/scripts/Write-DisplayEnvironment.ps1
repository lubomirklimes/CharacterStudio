<#
.SYNOPSIS
  Prints the display environment of the session that runs the WPF tests: session, monitors (pixels), working areas, DPI and the largest
  window size Windows allows (the maximum tracking size, which limits windows to the desktop plus their frame). Diagnostic only.
#>
$ErrorActionPreference = 'Stop'
Add-Type -Namespace CharacterStudioCi -Name Display -MemberDefinition @"
[DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
[DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
[DllImport("user32.dll")] public static extern uint GetDpiForSystem();
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
[DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr desktop);
"@
# Per-monitor aware: physical pixels and the real DPI.
[void][CharacterStudioCi.Display]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
Add-Type -AssemblyName System.Windows.Forms
$m = { param($i) [CharacterStudioCi.Display]::GetSystemMetrics($i) }
"Session: $([Environment]::UserName), interactive=$([Environment]::UserInteractive), session id $((Get-Process -Id $PID).SessionId)"
$desktop = [CharacterStudioCi.Display]::OpenInputDesktop(0, $false, 0x0100)
"Input desktop available: $($desktop -ne [IntPtr]::Zero); foreground window: $([CharacterStudioCi.Display]::GetForegroundWindow())"
if ($desktop -ne [IntPtr]::Zero) { [void][CharacterStudioCi.Display]::CloseDesktop($desktop) }
"System DPI: $([CharacterStudioCi.Display]::GetDpiForSystem()) ($([CharacterStudioCi.Display]::GetDpiForSystem() / 96 * 100) %)"
foreach ($screen in [System.Windows.Forms.Screen]::AllScreens) {
  "Monitor $($screen.DeviceName): bounds $($screen.Bounds), working area $($screen.WorkingArea), primary $($screen.Primary)"
}
"Virtual screen: $(& $m 78) x $(& $m 79) px; maximum window tracking size: $(& $m 59) x $(& $m 60) px; minimum: $(& $m 34) x $(& $m 35) px"
