@echo off
title Notification Reader - install on phone
set "NR_SELF=%~f0"
rem The full path is used because some laptops have lost the Windows folder from their PATH.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command "iex ([IO.File]::ReadAllText($env:NR_SELF) -split ('#'+'PS#'),2)[1]"
echo.
if not defined NR_NO_PAUSE pause
exit /b
#PS#
# Puts the app on an Android phone over USB, using Google's own adb tool. Everything it downloads is removed at the end.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$app = 'app.notificationreader'
$work = Join-Path (Split-Path $env:NR_SELF) 'phone-install-temp'
$adb = Join-Path $work 'adb.exe'
if ($env:NR_ADB) { $adb = $env:NR_ADB } # for testing
$shared = [bool](Get-Process adb -ErrorAction SilentlyContinue) # another program is already using adb

# adb writes normal progress to its error output, so errors are judged by the text and not by PowerShell.
function Invoke-Adb { $ErrorActionPreference = 'Continue'; (& $adb @args 2>&1 | ForEach-Object { "$_" }) -join "`n" }

try {
  Write-Host ''
  Write-Host '  Notification Reader - install on your phone' -ForegroundColor Green
  Write-Host ''
  Write-Host '  On the phone (needed once):'
  Write-Host '   1. Open Settings > About phone and tap "Build number" 7 times.'
  Write-Host '      On Xiaomi, Redmi and POCO tap "OS version" or "MIUI version" instead.'
  Write-Host '   2. Go back, open Developer options (often under System) and switch on "USB debugging".'
  Write-Host '      On Xiaomi, Redmi and POCO also switch on "Install via USB".'
  Write-Host '   3. Connect the phone to this laptop with a USB cable.'
  Write-Host '   4. When the phone asks "Allow USB debugging?", tap Allow.'
  Write-Host ''
  New-Item -ItemType Directory -Force $work | Out-Null

  if (-not $env:NR_ADB) {
    Write-Host '  Getting the USB tool from Google (8 MB)...'
    $zip = Join-Path $work 'tools.zip'
    Invoke-WebRequest 'https://dl.google.com/android/repository/platform-tools-latest-windows.zip' -OutFile $zip -UseBasicParsing
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
      foreach ($e in $z.Entries) {
        if ($e.Name -in 'adb.exe', 'AdbWinApi.dll', 'AdbWinUsbApi.dll') { [IO.Compression.ZipFileExtensions]::ExtractToFile($e, (Join-Path $work $e.Name), $true) }
      }
    } finally { $z.Dispose() }
    Remove-Item $zip
    if ((Get-AuthenticodeSignature $adb).Status -ne 'Valid') { throw 'The USB tool did not arrive correctly. Please try again.' }
  }
  Write-Host '  Getting the app (2 MB)...'
  $apk = Join-Path $work 'notification-reader.apk'
  Invoke-WebRequest 'https://github.com/DeepakJaggupalli/notification-reader/releases/latest/download/notification-reader.apk' -OutFile $apk -UseBasicParsing

  Write-Host '  Looking for the phone...'
  $said = ''; $serial = $null
  $end = (Get-Date).AddMinutes($(if ($env:NR_WAIT) { [double]$env:NR_WAIT } else { 10 }))
  while (-not $serial) {
    $list = @((Invoke-Adb devices) -split "`n" | Select-Object -Skip 1 | Where-Object { $_ -match "`t" })
    $ready = @($list | Where-Object { $_ -match "`tdevice\s*$" } | ForEach-Object { ($_ -split "`t")[0] })
    if ($ready.Count -eq 1) { $serial = $ready[0]; break }
    $say = if ($ready.Count -gt 1) { 'More than one phone is connected. Leave only one connected.' }
           elseif ($list -match 'unauthorized') { 'Phone found. Unlock it and tap Allow.' }
           else { 'No phone yet. Check the cable and that "USB debugging" is on. If the phone shows a USB menu, choose File transfer.' }
    if ($say -ne $said) { Write-Host "  $say" -ForegroundColor Yellow; $said = $say }
    if ((Get-Date) -gt $end) { throw 'No phone was found. Start this again when the phone is connected.' }
    Start-Sleep 2
  }

  Write-Host '  Installing. If the phone asks, choose Install or Install anyway...'
  $out = Invoke-Adb -s $serial install -r $apk
  if ($out -notmatch 'Success') {
    if ($out -match 'USER_RESTRICTED') { throw 'The phone refused. In Developer options switch on "Install via USB", then start this again.' }
    if ($out -match 'OLDER_SDK') { throw 'This phone is too old. The app needs Android 10 or newer.' }
    if ($out -match 'UPDATE_INCOMPATIBLE') { throw 'Another version of the app is on the phone. Uninstall it there, then start this again.' }
    if ($out -match 'NO_SPACE|INSUFFICIENT_STORAGE') { throw 'The phone is full. Free some space, then start this again.' }
    throw "The phone did not accept the app. It said: $out"
  }
  $null = Invoke-Adb -s $serial shell cmd notification allow_listener "$app/$app.ReaderService"
  $granted = (Invoke-Adb -s $serial shell settings get secure enabled_notification_listeners) -match [regex]::Escape($app)
  $null = Invoke-Adb -s $serial shell am start -n "$app/.MainActivity"
  Write-Host ''
  Write-Host '  Done. Notification Reader is open on your phone.' -ForegroundColor Green
  if ($granted) { Write-Host '  Notification access is switched on. If the app shows a notice, read it and tap Agree. Then it reads your next notification aloud.' -ForegroundColor Yellow }
  else { Write-Host '  If the app shows a notice, read it and tap Agree. Then switch on Notification Reader in the list of apps with notification access.' -ForegroundColor Yellow }
  Write-Host '  You can switch "USB debugging" off again now.'
}
catch { Write-Host ''; Write-Host "  $($_.Exception.Message)" -ForegroundColor Red }
finally {
  if ((Test-Path $adb) -and -not $shared) { $null = Invoke-Adb kill-server; Start-Sleep 1 }
  if (Test-Path $work) { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}
