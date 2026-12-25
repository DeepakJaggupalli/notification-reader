# Runs the real app from an empty folder, posts real Windows notifications and checks what it does with them.
# Usage: smoke.ps1 -Exe NotificationReader.exe -Work FOLDER
# -Denied is for a computer that does not let apps see notifications: the app must then say so.
# -TestComputer also switches Do not disturb on and off in Windows and tries to lock the screen at the end.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Work, [switch]$Denied, [switch]$TestComputer)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Work | Out-Null
$Work = (Resolve-Path $Work).Path
Copy-Item $Exe $Work -Force
$log = Join-Path $Work 'log.txt'
$from = 'Test Chat' # the made-up app that sends the notifications
Remove-Item $log -ErrorAction SilentlyContinue

# Choices a user could have made: only one app is read, and its Office chat is switched off.
# This also keeps real messages out of the log when the test runs on someone's own laptop.
# Do not disturb is ignored at first, because some test computers start with it on.
$settings = '{"app":"notification-reader","version":1,"settings":{},"apps":{"default":false,"on":["Test Chat"],"off":[]},"chats":{"Test Chat":{"default":true,"on":[],"off":["Office"]}},"laptop":{"quietDnd":false,"quietMic":false,"quietLocked":false}}'
[IO.File]::WriteAllText((Join-Path $Work 'NotificationReader.settings.json'), $settings)

function Read-Log { if (Test-Path $log) { [IO.File]::ReadAllText($log) } else { '' } }
function Assert-Seen($text) {
  foreach ($i in 1..50) { if ((Read-Log).Contains($text)) { "ok: $text"; return }; Start-Sleep -Milliseconds 300 }
  throw "never saw: $text`n--- log`n$(Read-Log)"
}
function Assert-Never($text) { if ((Read-Log).Contains($text)) { throw "should not appear: $text`n--- log`n$(Read-Log)" }; "ok, never: $text" }

$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
$id = 'NRTest.Sender'
$key = "HKCU:\Software\Classes\AppUserModelId\$id"
if (Test-Path $key) { Remove-Item $key -Recurse } # left over from a test that was stopped halfway
New-Item $key -Force | Out-Null
New-ItemProperty $key -Name DisplayName -Value $from | Out-Null
$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($id)
$script:sent = @()
function Send-Toast($title, $text) {
  $x = New-Object Windows.Data.Xml.Dom.XmlDocument
  $x.LoadXml("<toast><visual><binding template=`"ToastGeneric`"><text>$title</text><text>$text</text></binding></visual><audio silent=`"true`"/></toast>")
  $t = New-Object Windows.UI.Notifications.ToastNotification $x
  $t.Tag = "nr$($script:sent.Count)"
  $t.Group = 'nr-test'
  $script:sent += $t.Tag
  $notifier.Show($t)
}

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [System.Windows.Automation.AutomationElement]
function Get-Window {
  $mine = New-Object System.Windows.Automation.PropertyCondition $ui::ProcessIdProperty, $app.Id
  $named = New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, 'Notification Reader'
  $both = New-Object System.Windows.Automation.AndCondition $mine, $named
  foreach ($i in 1..50) { $w = $ui::RootElement.FindFirst('Children', $both); if ($w) { return $w }; Start-Sleep -Milliseconds 200 }
  throw 'the window did not open'
}
function Find-Control($name) {
  $c = $window.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, $name))
  if (-not $c) { throw "not in the window: $name" }
  $c
}
function Switch-Choice($name) { (Find-Control $name).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }

Add-Type -Namespace Smoke -Name Native -UsingNamespace System.Text -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string name);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int process);
[DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
public static int Tell(int process, uint message, int what) {
  var told = 0; var h = IntPtr.Zero;
  while ((h = FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero) {
    int p; GetWindowThreadProcessId(h, out p); if (p != process) continue;
    var type = new StringBuilder(256); GetClassName(h, type, 256);
    if (type.ToString().StartsWith(".NET-BroadcastEventWindow")) { SendMessage(h, message, (IntPtr)what, IntPtr.Zero); told++; }
  }
  return told;
}
'@
# Tells the app that the screen was locked or unlocked, with the message Windows sends. The screen stays as it is.
function Send-Lock([bool]$locked) {
  if ([Smoke.Native]::Tell($app.Id, 0x02B1, $(if ($locked) { 7 } else { 8 })) -lt 1) { throw 'the app does not listen for the lock' }
}

# Uses the real switch in Windows Settings.
function Set-DoNotDisturb($state) {
  Start-Process 'ms-settings:notifications'
  $named = New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, 'Do not disturb'
  $isSwitch = New-Object System.Windows.Automation.PropertyCondition $ui::IsTogglePatternAvailableProperty, $true
  $both = New-Object System.Windows.Automation.AndCondition $named, $isSwitch
  $page = $null
  foreach ($i in 1..60) {
    $page = $ui::RootElement.FindFirst('Children', (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, 'Settings'))
    $c = if ($page) { $page.FindFirst('Descendants', $both) }
    if ($c) {
      $t = $c.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
      if ($t.Current.ToggleState -ne $state) { $t.Toggle(); Start-Sleep 1 }
      "ok: Do not disturb is $($t.Current.ToggleState)"
      return
    }
    Start-Sleep -Milliseconds 500
  }
  $names = if ($page) { $page.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) } else { $ui::RootElement.FindAll('Children', [System.Windows.Automation.Condition]::TrueCondition) }
  throw "no Do not disturb switch found. On the screen: $(($names | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique) -join ' | ')"
}

$app = Start-Process (Join-Path $Work 'NotificationReader.exe') -ArgumentList '--tray', '--silent', '--log', "`"$log`"" -PassThru
try {
  if ($Denied) {
    Assert-Seen 'PROBLEM Windows is not letting apps see your notifications'
    $second = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru # opens the window of the first
    $window = Get-Window
    $null = Find-Control 'Open Windows settings'
    Assert-Never 'CRASH'
    'ok: the window explains the problem and offers the settings'
    'ALL WINDOWS CHECKS PASSED'
    return
  }
  Assert-Seen 'READY'
  Send-Toast 'Family' 'Ravi: dinner is ready'
  Assert-Seen "SPEAK $from, Family: Ravi: dinner is ready |"
  Send-Toast 'Office' 'come early'
  Assert-Seen "SKIP ${from}: this chat is switched off"
  Send-Toast 'Bank' 'your OTP is 482910'
  Assert-Seen "SPEAK $from, Bank: a code, not read aloud |"
  Send-Toast 'Family' 'Ravi: dinner is ready'
  Assert-Seen "SKIP ${from}: repeat"
  Assert-Never 'come early'
  Assert-Never '482910'
  Assert-Never 'ERROR'
  Assert-Never 'CRASH'
  if ($app.HasExited) { throw 'the app stopped by itself' }

  # Starting it again must not start a second reader.
  $second = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru
  if (-not $second.WaitForExit(10000)) { $second.Kill(); throw 'a second copy kept running' }
  'ok: only one copy runs'

  # The second start opened the window of the first. Use its real buttons.
  $window = Get-Window
  (Find-Control 'Read my notifications now').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Assert-Seen 'DRAWER'
  if ($TestComputer) {
    Set-DoNotDisturb 'On'
    Send-Toast 'Family' 'Ravi: read, because the choice is off'
    Assert-Seen "SPEAK $from, Family: Ravi: read, because the choice is off |"
    Switch-Choice 'Obey Do not disturb'
    Send-Toast 'Family' 'Ravi: sent while quiet'
    Assert-Seen "SKIP ${from}: Do not disturb was on"
    Assert-Never 'sent while quiet'
    Set-DoNotDisturb 'Off'
    Send-Toast 'Family' 'Ravi: sent afterwards'
    Assert-Seen "SPEAK $from, Family: Ravi: sent afterwards |"
  }
  Switch-Choice 'Read notifications aloud'
  Send-Toast 'Family' 'Ravi: this one stays quiet'
  Assert-Seen "SKIP ${from}: reading is switched off"
  Assert-Never 'this one stays quiet'
  if (-not [IO.File]::ReadAllText((Join-Path $Work 'NotificationReader.settings.json')).Contains('"enabled":false')) { throw 'the choice was not saved' }
  'ok: the choice was saved'

  $app.Refresh(); $cpu = $app.TotalProcessorTime.TotalSeconds; Start-Sleep 10; $app.Refresh()
  'processor use while waiting: {0:0.0}% of one core, memory {1:0} MB' -f (($app.TotalProcessorTime.TotalSeconds - $cpu) * 10), ($app.PrivateMemorySize64 / 1MB)

  Switch-Choice 'Read notifications aloud'
  Switch-Choice 'Stay quiet while the laptop is locked'
  Send-Lock $true
  Send-Toast 'Family' 'Ravi: sent while locked'
  Assert-Seen "SKIP ${from}: the laptop was locked"
  Assert-Never 'sent while locked'
  Send-Lock $false
  Send-Toast 'Family' 'Ravi: sent after unlocking'
  Assert-Seen "SPEAK $from, Family: Ravi: sent after unlocking |"

  if ($TestComputer) {
    & "$env:SystemRoot\System32\rundll32.exe" user32.dll,LockWorkStation
    $here = (Get-Process -Id $PID).SessionId
    foreach ($i in 1..16) { $lockScreen = Get-Process LogonUI -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq $here }; if ($lockScreen) { break }; Start-Sleep -Milliseconds 500 }
    if ($lockScreen) {
      Start-Sleep 1
      Send-Toast 'Family' 'Ravi: sent on a really locked screen'
      Start-Sleep 6
      Assert-Never 'sent on a really locked screen'
    } else { 'note: this computer cannot be locked, so only the message was tested' }
  }
  'ALL WINDOWS CHECKS PASSED'
}
finally {
  if (-not $app.HasExited) { $app.Kill() }
  # Take only the test notifications and the made-up app away again.
  foreach ($tag in $script:sent) { try { [Windows.UI.Notifications.ToastNotificationManager]::History.Remove($tag, 'nr-test', $id) } catch { } }
  Remove-Item $key -Recurse -ErrorAction SilentlyContinue
}
