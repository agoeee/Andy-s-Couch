$ErrorActionPreference='Continue'
mkdir out -Force | Out-Null
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
 [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
 [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
 [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
 [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
 public struct R { public int l,t,r,b; }
}
'@
[W]::SetProcessDPIAware() | Out-Null
function Shot($n){ $b=[System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; $g=[Drawing.Graphics]::FromImage($i); $g.CopyFromScreen(0,0,0,0,$i.Size); $i.Save("$pwd\out\$n.png"); "screen $b" }
$j=Invoke-RestMethod https://plex.tv/api/downloads/6.json
$w=$j.computer.Windows; "Plex desktop $($w.version)"; $w.releases | % { $_.url }
Invoke-WebRequest $w.releases[0].url -OutFile plex.exe -UseBasicParsing
Start-Process .\plex.exe -ArgumentList '/S' -Wait
$exe=(Get-ChildItem 'C:\Program Files\Plex','C:\Program Files (x86)\Plex',"$env:LOCALAPPDATA\Plex" -Recurse -Filter Plex.exe -ErrorAction SilentlyContinue | select -First 1).FullName
"exe $exe"
Get-ChildItem (Split-Path $exe) -Filter 'Qt*Core.dll' | % { "$($_.Name) $($_.VersionInfo.FileVersion)" }
$A=[System.Windows.Automation.AutomationElement]; $T=[System.Windows.Automation.TreeScope]
foreach($scale in '1','1.5'){
  "===== scale $scale"
  $env:QT_SCALE_FACTOR=$scale
  Start-Process $exe
  $p=$null; for($i=0;$i -lt 40 -and -not $p;$i++){ Start-Sleep 1; $p=Get-Process Plex -ErrorAction SilentlyContinue | ? { $_.MainWindowHandle -ne 0 } | select -First 1 }
  Start-Sleep 12; $p=Get-Process Plex | ? { $_.MainWindowHandle -ne 0 } | select -First 1
  $h=$p.MainWindowHandle; [W]::ShowWindow($h,3)|Out-Null; [W]::SetForegroundWindow($h)|Out-Null; Start-Sleep 3
  $s=New-Object Text.StringBuilder 200; [W]::GetClassName($h,$s,200)|Out-Null; $r=New-Object W+R; [W]::GetWindowRect($h,[ref]$r)|Out-Null
  "class $s window $($r.l),$($r.t),$($r.r),$($r.b)"
  $e=$A::FromHandle($h)
  $e.FindAll($T::Descendants,[System.Windows.Automation.Condition]::TrueCondition)|Out-Null; Start-Sleep 4
  $all=$e.FindAll($T::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
  "elements $($all.Count)"
  $n=0
  foreach($x in $all){ $c=$x.Current; $b=$c.BoundingRectangle; $inv=$x.GetSupportedPatterns() | % { $_.ProgrammaticName -replace 'PatternIdentifiers.Pattern' }
    "{0} [{1}] focusable={2} off={3} rect={4} {5}" -f ($c.ControlType.ProgrammaticName -replace 'ControlType.'),$c.Name,$c.IsKeyboardFocusable,$c.IsOffscreen,$b,($inv -join ','); if(++$n -gt 120){break} }
  Shot "plex$scale"
  Get-Process Plex*,QtWebEngine* -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
}
