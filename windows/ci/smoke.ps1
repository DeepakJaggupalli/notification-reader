# Runs the real app from an empty folder, posts real Windows notifications and checks what it does with them.
# Usage: smoke.ps1 -Exe NotificationReader.exe -Work FOLDER
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Work | Out-Null
$Work = (Resolve-Path $Work).Path
Copy-Item $Exe $Work -Force
$log = Join-Path $Work 'log.txt'
Remove-Item $log -ErrorAction SilentlyContinue

# Choices a user could have made: only one app is read, and its Office chat is switched off.
# This also keeps real messages out of the log when the test runs on someone's own laptop.
$settings = '{"app":"notification-reader","version":1,"settings":{},"apps":{"default":false,"on":["Windows PowerShell"],"off":[]},"chats":{"Windows PowerShell":{"default":true,"on":[],"off":["Office"]}},"laptop":{"quietMic":false,"quietLocked":false}}'
[IO.File]::WriteAllText((Join-Path $Work 'NotificationReader.settings.json'), $settings)

function Read-Log { if (Test-Path $log) { [IO.File]::ReadAllText($log) } else { '' } }
function Assert-Seen($text) {
  foreach ($i in 1..50) { if ((Read-Log).Contains($text)) { "ok: $text"; return }; Start-Sleep -Milliseconds 300 }
  throw "never saw: $text`n--- log`n$(Read-Log)"
}
function Assert-Never($text) { if ((Read-Log).Contains($text)) { throw "should not appear: $text`n--- log`n$(Read-Log)" }; "ok, never: $text" }

$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
$sender = '{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe'
$notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($sender)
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
function Find-Control($name) {
  $c = $window.FindFirst('Descendants', (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, $name))
  if (-not $c) { throw "not in the window: $name" }
  $c
}

$app = Start-Process (Join-Path $Work 'NotificationReader.exe') -ArgumentList '--tray', '--silent', '--log', "`"$log`"" -PassThru
try {
  Assert-Seen 'READY'
  Send-Toast 'Family' 'Ravi: dinner is ready'
  Assert-Seen 'SPEAK Windows PowerShell, Family: Ravi: dinner is ready |'
  Send-Toast 'Office' 'come early'
  Assert-Seen 'SKIP this chat is switched off'
  Send-Toast 'Bank' 'your OTP is 482910'
  Assert-Seen 'SPEAK Windows PowerShell, Bank: a code, not read aloud |'
  Send-Toast 'Family' 'Ravi: dinner is ready'
  Assert-Seen 'SKIP repeat'
  Assert-Never 'come early'
  Assert-Never '482910'
  Assert-Never 'ERROR'
  Assert-Never 'CRASH'
  if ($app.HasExited) { throw 'the app stopped by itself' }

  # Starting it again must not start a second reader.
  $second = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru
  if (-not $second.WaitForExit(10000)) { $second.Kill(); throw 'a second copy kept running' }
  'ok: only one copy runs'

  # The second start opens the window of the first. Use its real buttons.
  $window = $null
  foreach ($i in 1..50) { $window = $ui::RootElement.FindFirst('Children', (New-Object System.Windows.Automation.AndCondition (New-Object System.Windows.Automation.PropertyCondition $ui::ProcessIdProperty, $app.Id), (New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, 'Notification Reader'))); if ($window) { break }; Start-Sleep -Milliseconds 200 }
  if (-not $window) { throw 'the window did not open' }
  (Find-Control 'Read my notifications now').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Assert-Seen 'DRAWER'
  (Find-Control 'Read notifications aloud').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
  Send-Toast 'Family' 'Ravi: this one stays quiet'
  Assert-Seen 'SKIP reading is switched off'
  Assert-Never 'this one stays quiet'
  if (-not [IO.File]::ReadAllText((Join-Path $Work 'NotificationReader.settings.json')).Contains('"enabled":false')) { throw 'the choice was not saved' }
  'ok: the choice was saved'

  $app.Refresh(); $cpu = $app.TotalProcessorTime.TotalSeconds; Start-Sleep 10; $app.Refresh()
  'processor use while waiting: {0:0.0}% of one core, memory {1:0} MB' -f (($app.TotalProcessorTime.TotalSeconds - $cpu) * 10), ($app.PrivateMemorySize64 / 1MB)
  'ALL WINDOWS CHECKS PASSED'
}
finally {
  if (-not $app.HasExited) { $app.Kill() }
  # Take only the test notifications away again.
  foreach ($tag in $script:sent) { try { [Windows.UI.Notifications.ToastNotificationManager]::History.Remove($tag, 'nr-test', $sender) } catch { } }
}
