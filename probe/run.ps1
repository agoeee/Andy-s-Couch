Set-DisplayResolution -Width 1920 -Height 1080 -Force
$ErrorActionPreference='Continue'; mkdir out -Force | Out-Null
git archive origin/main src -o old.zip; Expand-Archive old.zip old
dotnet build probe/drive -c Release -o bin/new 2>&1 | sls "error|Warn|Elapsed" | select -First 8
if(!(Test-Path bin/new/drive.exe)){exit 1}
Remove-Item -Recurse probe/drive/obj
dotnet build probe/drive -c Release -o bin/old "-p:Couch=$pwd\old\src" 2>&1 | sls "error|Warn|Elapsed" | select -First 8
$edge='C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$keys='DRRRRRRRLLDDLLUUDDDDDLLDDUU'
foreach($sf in '1','1.5'){ foreach($v in ,'new'){
  "===== edge scale $sf $v"
  Start-Process $edge "--app=file:///$($pwd -replace '\\','/')/probe/page.html --user-data-dir=$pwd\prof$v$sf --no-first-run --start-fullscreen --force-device-scale-factor=$sf"
  Start-Sleep 6
  $p=Start-Process "bin/$v/drive.exe" "CouchProbe out/edge$sf-$v $keys" -PassThru -NoNewWindow -RedirectStandardOutput "l.txt"; if(-not $p.WaitForExit(120000)){$p.Kill()}; Get-Content l.txt
  Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2
}}
"===== plex"
Invoke-WebRequest (Invoke-RestMethod https://plex.tv/api/downloads/6.json).computer.Windows.releases[0].url -OutFile plex.exe -UseBasicParsing
7z x plex.exe -oplexapp -y | sls "error|Warn|Elapsed" | select -First 8
$exe=(Get-ChildItem plexapp -Recurse -Filter Plex.exe | select -First 1).FullName; "exe $exe"
Get-ChildItem plexapp -Recurse -Filter 'Qt*Core.dll' | % { "$($_.Name) $($_.VersionInfo.FileVersion)" }
foreach($c in '1 new','1.5 old','1.5 new','2 new'){ $sf,$v=$c -split ' '; foreach($q in ,1){
  "===== plex scale $sf $v"; $env:QT_SCALE_FACTOR=$sf
  Start-Process $exe; Start-Sleep 25
  Get-Process | ? { $_.MainWindowTitle } | % { "$($_.Name): $($_.MainWindowTitle)" }
  $p=Start-Process "bin/$v/drive.exe" "Plex out/plex$sf-$v DRRDRRRRRRLLLLLLDDDRUULLLE" -PassThru -NoNewWindow -RedirectStandardOutput "l.txt"; if(-not $p.WaitForExit(90000)){$p.Kill()}; Get-Content l.txt
  Get-Process Plex*,QtWebEngine* -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 3
}}
