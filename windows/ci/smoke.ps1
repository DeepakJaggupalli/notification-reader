# Runs the real app from an empty folder, posts real Windows notifications and checks what it does with them.
# Usage: smoke.ps1 -Exe NotificationReader.exe -Work FOLDER
# -Denied is for a computer that does not let apps see notifications: the app must then say so.
# -TestComputer also sends notifications as other apps and as a linked phone, switches Do not disturb on and off in Windows, pretends that the microphone is in use
# and presses keys or, together with -Denied, really locks the screen.
# -FakeTeams is the stand-in for Microsoft Teams. Without it, pop-ups of Teams are left alone.
# -Part reading or -Part window runs only one half, so that both can run at the same time on two computers.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Work, [switch]$Denied, [switch]$TestComputer, [string]$FakeTeams, [ValidateSet('all', 'reading', 'window')][string]$Part = 'all')
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Work | Out-Null
$Work = (Resolve-Path $Work).Path
Copy-Item $Exe $Work -Force
$log = Join-Path $Work 'log.txt'
$from = 'Test Chat' # the made-up app that sends the notifications
Remove-Item $log -ErrorAction SilentlyContinue

# Choices a user could have made: only one app is read, its Office chat is switched off and its Mom chat has a star.
# This also keeps real messages out of the log when the test runs on someone's own laptop.
# On a test computer, a made-up browser and a made-up Telegram are read too, and a made-up WhatsApp, but only chats, groups and people whose names were typed.
# Do not disturb is ignored at first, because some test computers start with it on.
$settings = '{"app":"notification-reader","version":1,"settings":{"remind":true,"catchUp":true},"apps":{"default":false,"on":["Test Chat"MORE],"off":[]},"chats":{"Test Chat":{"default":true,"on":[],"off":["Office"]},"WhatsApp":{"default":false,"on":[],"off":[]}},"important":{"Test Chat":["Mom"]},"words":"urgent","skip":"big sale","laptop":{"quietDnd":false,"quietMic":false,"quietLocked":false,"readKey":true,"lastKey":true,"typed":{"WhatsApp":"Family, Ravi"}}}'
$more = ''
if ($FakeTeams) { $more += ',"Microsoft Teams"' }
if ($TestComputer) { $more += ',"WhatsApp","Telegram Desktop","Google Chrome","WhatsApp Business"' }
$settings = $settings.Replace('MORE', $more)
[IO.File]::WriteAllText((Join-Path $Work 'NotificationReader.settings.json'), $settings)

# Shares the file, because the app may write to it at the same moment.
function Read-Log {
  if (-not (Test-Path $log)) { return '' }
  $stream = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
  try { (New-Object IO.StreamReader $stream).ReadToEnd() } finally { $stream.Dispose() }
}
function Assert-Seen($text) {
  foreach ($i in 1..100) { if ((Read-Log).Contains($text)) { "ok: $text"; return }; Assert-Phone; Start-Sleep -Milliseconds 300 }
  throw "never saw: $text`n--- log`n$(Read-Log)"
}
$phone = Join-Path $Work 'phone' # what the stand-in for a phone is told to send, and what went wrong there
function Assert-Phone { if (Test-Path "$phone\failed.txt") { throw "the stand-in for a phone failed: $(Get-Content "$phone\failed.txt" -Raw)" } }
function Assert-Never($text) { if ((Read-Log).Contains($text)) { throw "should not appear: $text`n--- log`n$(Read-Log)" }; "ok, never: $text" }

$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
$keys = 'HKCU:\Software\Classes\AppUserModelId'
$ids = [ordered]@{ 'NRTest.Sender' = $from; 'NRTest.WhatsApp' = 'WhatsApp'; 'NRTest.Telegram' = 'Telegram Desktop'; 'NRTest.Chrome' = 'Google Chrome' }
foreach ($id in $ids.Keys) {
  if (Test-Path "$keys\$id") { Remove-Item "$keys\$id" -Recurse } # left over from a test that was stopped halfway
  New-Item "$keys\$id" -Force | Out-Null
  New-ItemProperty "$keys\$id" -Name DisplayName -Value $ids[$id] | Out-Null
}
$script:sent = @()
function Send-Toast($title, $text, $id = 'NRTest.Sender', $tag = "nr$($script:sent.Count)", $more = '') {
  $x = New-Object Windows.Data.Xml.Dom.XmlDocument
  $x.LoadXml("<toast><visual><binding template=`"ToastGeneric`"><text>$title</text><text>$text</text>$more</binding></visual><audio silent=`"true`"/></toast>")
  $t = New-Object Windows.UI.Notifications.ToastNotification $x
  $t.Tag = $tag
  $t.Group = 'nr-test'
  $script:sent += $t.Tag
  [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($id).Show($t)
}
# The way WhatsApp for Windows shows a message in a group: the sender with an invisible mark, then the message.
function Send-Group($group, $who, $text, $tag = "nr$($script:sent.Count)") { Send-Toast $group "$who$([char]0x200E): $text" 'NRTest.WhatsApp' $tag }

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
  $c = $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like $name } | Select-Object -First 1
  if (-not $c) { throw "not in the window: $name" }
  $c
}
function Write-Into($name, $text) {
  $named = New-Object System.Windows.Automation.PropertyCondition $ui::NameProperty, $name
  $isBox = New-Object System.Windows.Automation.PropertyCondition $ui::IsValuePatternAvailableProperty, $true
  $box = $window.FindFirst('Descendants', (New-Object System.Windows.Automation.AndCondition $named, $isBox))
  $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
  Start-Sleep 1
}
function Switch-Choice($name) { (Find-Control $name).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
function Push-Button($name) {
  (Find-Control $name).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Start-Sleep -Milliseconds 400
}
# Reads something long, so that there is time to stop it.
function Send-Story($part, $length = 12) {
  Send-Toast 'Story' "Part $part. $('and then they walked a little further ' * $length)"
  Assert-Seen "SPEAK $from, Story: Part $part."
}
# Waits until the voice has finished. A message that is cut off counts as missed.
function Wait-ForSilence {
  do {
    $last = [regex]::Matches((Read-Log), '(?m)^(\S+) SPEAK .* \| ([0-9.]+) s') | Select-Object -Last 1
    $end = [datetime]::ParseExact($last.Groups[1].Value, 'HH:mm:ss.fff', [cultureinfo]::InvariantCulture).AddSeconds([double]::Parse($last.Groups[2].Value, [cultureinfo]::InvariantCulture) + 1)
    while ((Get-Date) -lt $end) { Start-Sleep -Milliseconds 100 }
    $now = [regex]::Matches((Read-Log), '(?m)^(\S+) SPEAK .* \| ([0-9.]+) s') | Select-Object -Last 1
  } while ($now.Value -ne $last.Value)
}
function Get-Times($text) { [regex]::Matches((Read-Log), [regex]::Escape($text)).Count }
function Assert-Times($text, $times) {
  foreach ($i in 1..100) { if ((Get-Times $text) -ge $times) { "ok, $times times: $text"; return }; Start-Sleep -Milliseconds 300 }
  throw "not seen $times times: $text`n--- log`n$(Read-Log)"
}

Add-Type -Namespace Smoke -Name Native -UsingNamespace System.Text -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string name);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int process);
[DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint message, IntPtr w, IntPtr l);
[DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
public static void Press(params byte[] keys) {
  foreach (var k in keys) keybd_event(k, 0, 0, IntPtr.Zero);
  for (var i = keys.Length - 1; i >= 0; i--) keybd_event(keys[i], 0, 2, IntPtr.Zero);
}
public static void HotKey(IntPtr window, char key) { int p; PostThreadMessage(GetWindowThreadProcessId(window, out p), 0x0312, (IntPtr)(int)key, IntPtr.Zero); }
public static int Tell(int process, uint message, int what, string windows) {
  var told = 0; var h = IntPtr.Zero;
  while ((h = FindWindowEx(IntPtr.Zero, h, null, null)) != IntPtr.Zero) {
    int p; GetWindowThreadProcessId(h, out p); if (p != process) continue;
    var type = new StringBuilder(256); GetClassName(h, type, 256);
    if (type.ToString().StartsWith(windows)) { SendMessage(h, message, (IntPtr)what, IntPtr.Zero); told++; }
  }
  return told;
}
'@
# Tells the app that the screen was locked or unlocked, with the message Windows sends. The screen stays as it is.
function Send-Lock([bool]$locked) {
  if ([Smoke.Native]::Tell($app.Id, 0x02B1, $(if ($locked) { 7 } else { 8 }), '.NET-BroadcastEventWindow') -lt 1) { throw 'the app does not listen for the lock' }
}

# Presses Ctrl+Alt and this key. On someone's own laptop only the app gets the message that Windows would send.
function Send-Keys([char]$key) {
  if ($TestComputer) { [Smoke.Native]::Press(0x11, 0x12, [byte]$key) } else { [Smoke.Native]::HotKey([IntPtr]$window.Current.NativeWindowHandle, $key) }
}

# Leaves the same mark that Windows makes when a program starts or stops using the microphone.
$microphone = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged\NRTest'
function Set-Microphone([bool]$inUse) {
  New-Item $microphone -Force | Out-Null
  $now = [DateTime]::UtcNow.ToFileTimeUtc()
  New-ItemProperty $microphone -Name LastUsedTimeStart -Value $now -PropertyType QWord -Force | Out-Null
  New-ItemProperty $microphone -Name LastUsedTimeStop -Value $(if ($inUse) { 0 } else { $now }) -PropertyType QWord -Force | Out-Null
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

# Windows tells other apps that everything from a phone is from "Phone Link". The app has to find the name of the phone app by itself.
function Start-Phone {
  New-Item -ItemType Directory -Force $phone | Out-Null
  $developer = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' # Windows only allows this in developer mode
  New-Item $developer -Force | Out-Null
  New-ItemProperty $developer -Name AllowDevelopmentWithoutDevLicense -Value 1 -PropertyType DWord -Force | Out-Null
  Invoke-CommandInDesktopPackage -PackageFamilyName 'Microsoft.YourPhone_8wekyb3d8bbwe' -AppId App -PreventBreakaway -Command powershell.exe -Args "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$PSScriptRoot\phone.ps1`" -Orders `"$phone`""
  foreach ($i in 1..100) { if (Test-Path "$phone\ready.txt") { 'ok: the stand-in for a phone runs'; Send-Phone 'com.rapido.passenger' 'Rapido'; return }; Start-Sleep -Milliseconds 300 }
  throw 'the stand-in for a phone did not start'
}
$script:calls = 0
# Without a title and a text, Windows only gets to know the app. With -Bare, the name of the app is not above the message.
function Send-Phone($id, $name, $title = '', $text = '', [switch]$Bare) {
  $script:calls++
  $draft = "$phone\{0:000}.new" -f $script:calls
  [IO.File]::WriteAllText($draft, (@{ id = $id; app = $name; title = $title; text = $text; bare = [bool]$Bare } | ConvertTo-Json))
  Move-Item $draft ($draft -replace 'new$', 'json')
}

# Teams shows its own pop-ups instead of Windows notifications.
function Test-Teams {
  $pages = Join-Path $Work 'teams'
  New-Item -ItemType Directory -Force $pages | Out-Null
  $script:teams = Start-Process $FakeTeams -ArgumentList "`"$pages`"" -PassThru
  foreach ($i in 1..100) { if (Test-Path "$pages\ready.txt") { break }; Start-Sleep -Milliseconds 300 }
  "stand-in for Teams: $(Get-Content "$pages\ready.txt" -Raw)"
  # Built like the real one: the parts have the id of the chat, and a tiny text repeats the whole message for screen readers.
  function Show-Popup($chat, $text, $id = '19:meeting_test@thread.v2') {
    [IO.File]::WriteAllText("$pages\page.html", @"
<div role="group" aria-label="$text $chat Microsoft Teams">
  <label id="card-title-1" aria-label="$text $chat" style="position:absolute;width:1px;height:1px;overflow:hidden">Microsoft Teams</label>
  <div><span>Microsoft Teams</span><button aria-label="More options">.</button><button aria-label="Chat settings">.</button><button aria-label="Dismiss notification">x</button></div>
  <div id="cn-normal-notification-toast-title-$id"><span>$chat</span></div>
  <div id="cn-normal-notification-main-text-$id"><span>$text</span></div>
  <div><input aria-label="Type a quick reply"><button aria-label="Reply">.</button></div>
</div>
"@)
  }
  function Hide-Popup { Remove-Item "$pages\page.html"; Start-Sleep 2 }
  Show-Popup 'Weekly plan' 'Ravi Kumar: are you <i>coming</i> to the meeting?'
  Assert-Seen 'SPEAK Microsoft Teams, Ravi Kumar in Weekly plan: are you coming to the meeting? |'
  Show-Popup 'Weekly plan' 'Ravi Kumar: bring your laptop' # while the first one is still there
  Assert-Seen 'SPEAK bring your laptop |'
  Show-Popup 'Weekly plan' 'Sita: me too'
  Assert-Seen 'SPEAK Sita: me too |'
  Show-Popup 'Stand-up 10:30' 'Anil: starting now' '19:meeting_other@thread.v2' # the time belongs to the name
  Assert-Seen 'SPEAK Microsoft Teams, Anil in Stand-up 10:30: starting now |'
  Hide-Popup
  foreach ($i in 1..2) { Show-Popup 'Sita' 'Note: ok' '19:one_two@unq.gbl.spaces'; Start-Sleep 3; Hide-Popup } # a chat of two people
  if ([regex]::Matches((Read-Log), 'SPEAK (Microsoft Teams, Sita: )?Note: ok \|').Count -ne 2) { throw "two short messages were not read twice`n$(Read-Log)" }
  'ok: the same words in a new pop-up are read again'
  Show-Popup 'Sita' 'urgent, call me' '19:one_two@unq.gbl.spaces'
  Assert-Seen 'urgent, call me |'
  Hide-Popup
  # A pop-up without those ids.
  [IO.File]::WriteAllText("$pages\page.html", '<div><img alt="Teams"><span>Microsoft Teams</span><button>Close</button></div><div><b>Anita</b> <span>10:32 AM</span></div><div>has a <i>question</i> for you</div>')
  Assert-Seen 'SPEAK Microsoft Teams, Anita: has a question for you |'
  Hide-Popup
  [IO.File]::WriteAllText("$pages\page.html", '<div><span>You are sharing your screen</span><button>Stop sharing</button></div>')
  Start-Sleep 4
  Assert-Never 'sharing your screen'
  Hide-Popup
  Assert-Never 'new message'
  [IO.File]::WriteAllText("$pages\page.html", '<img alt="Picture"><button>Close</button>') # nothing to read in this one
  Assert-Seen 'SPEAK Microsoft Teams: new message |'
  Hide-Popup
  foreach ($noise in 'quick reply', '10:32', 'More options', 'Chat settings') { Assert-Never $noise }
  if ([regex]::Matches((Read-Log), 'coming to the meeting').Count -ne 1) { throw "the first message was read twice`n$(Read-Log)" }
  Assert-Seen 'SPEAK Reminder, Microsoft Teams, Sita: urgent, call me |' # nobody opened Teams
  Assert-Never 'ERROR'
}

function Start-App { Start-Process (Join-Path $Work 'NotificationReader.exe') -ArgumentList '--tray', '--silent', '--log', "`"$log`"" -PassThru }
if ($TestComputer -and -not $Denied) { Start-Phone }
$app = Start-App
try {
  if ($Denied) {
    Assert-Seen 'PROBLEM Windows is not letting apps see your notifications'
    $second = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru # opens the window of the first
    $window = Get-Window
    $null = Find-Control 'Open Windows settings'
    'ok: the window explains the problem and offers the settings'
    if ($FakeTeams) { Test-Teams }
    if ($TestComputer) {
      & "$env:SystemRoot\System32\rundll32.exe" user32.dll,LockWorkStation
      Assert-Seen 'SESSION SessionLock'
      # After an update, Windows signs in by itself and locks the screen, and only then starts the app.
      $app.Kill(); $app.WaitForExit(); Remove-Item $log
      $app = Start-App
      Assert-Seen 'LOCKED'
    }
    Assert-Never 'CRASH'
    'ALL WINDOWS CHECKS PASSED'
    return
  }
  Assert-Seen 'READY'
  if ($Part -ne 'window') {
    Send-Toast 'Family' 'Ravi: dinner is ready'
    Assert-Seen "SPEAK $from, Family: Ravi: dinner is ready |"
    Send-Toast 'Office' 'come early'
    Assert-Seen "SKIP ${from}: this chat is switched off"
    Send-Toast 'Office' 'this is urgent'
    Assert-Seen "SPEAK $from, Office: this is urgent |"
    Send-Toast 'Family' 'our big sale starts'
    Assert-Seen "SKIP ${from}: it has a word you skip"
    Send-Toast 'Bank' 'your OTP is 482910'
    Assert-Seen "SPEAK $from, Bank: a code, not read aloud |"
    Send-Toast 'Family' 'Ravi: dinner is ready'
    Assert-Seen "SKIP ${from}: repeat"
    Assert-Seen "SPEAK Reminder, $from, Office: this is urgent |"
    Assert-Never 'come early'
    Assert-Never 'our big sale'
    Assert-Never '482910'
    Assert-Never 'ERROR'
    Assert-Never 'CRASH'
    if ($app.HasExited) { throw 'the app stopped by itself' }

    if ($TestComputer) {
      Send-Group 'Family fun' '~ Sita' 'dinner is ready'
      Assert-Seen 'SPEAK WhatsApp, Sita in Family fun: dinner is ready |'
      Send-Group 'Old friends' 'Ravi Kumar' 'hi all'
      Assert-Seen 'SPEAK WhatsApp, Ravi Kumar in Old friends: hi all |'
      Send-Group 'Old friends' '~ Anil' 'nobody wants this one'
      Assert-Seen 'SKIP WhatsApp: this chat is switched off'
      Assert-Never 'nobody wants this one'
      # WhatsApp keeps one notification for each chat, so a newer message takes the place of the one before.
      $quick = 'first', 'second', 'third', 'fourth'
      foreach ($n in $quick) { Send-Group 'Family fun' '~ Sita' "the $n of four quick ones" 'same-chat'; Start-Sleep -Milliseconds 600 }
      foreach ($n in $quick) { Assert-Seen "the $n of four quick ones |" }
      # Telegram writes the group, the sender and the message.
      Send-Toast 'Cousins' 'Anil' 'NRTest.Telegram' -more '<text>see you at 8</text>'
      Assert-Seen 'SPEAK Telegram Desktop, Anil in Cousins: see you at 8 |'
      # A website sends through the browser. Windows does not tell an app which website it was.
      Send-Toast 'New ticket' 'the printer is broken' 'NRTest.Chrome' -more '<text placement="attribution">help.example.com</text>'
      Assert-Seen 'SPEAK Google Chrome, New ticket: the printer is broken |'

      Send-Phone 'com.whatsapp.w4b' 'WhatsApp Business' 'Cousins (2 messages): Sita' 'lunch on Sunday'
      Assert-Seen 'SPEAK WhatsApp Business, Sita in Cousins: lunch on Sunday |'
      Send-Phone 'com.whatsapp.w4b' 'WhatsApp Business' 'Bank' 'your OTP is 715320' -Bare
      Assert-Seen 'SPEAK WhatsApp Business, Bank: a code, not read aloud |'
      Assert-Never '715320'
      Send-Phone 'in.swiggy.android' 'Swiggy' 'Hungry?' 'order now'
      Assert-Seen 'SKIP Swiggy: this app is switched off'
      # The same message comes from WhatsApp on the laptop and from the phone, and Phone Link shows it twice.
      Send-Group 'Family fun' '~ Sita' 'said only once'
      Assert-Seen 'said only once |'
      foreach ($i in 1..2) { Send-Phone 'com.whatsapp.w4b' 'WhatsApp Business' 'Family fun: Sita' 'said only once' }
      Assert-Seen 'SKIP WhatsApp Business: it also came from WhatsApp'
      Assert-Seen 'SKIP WhatsApp Business: repeat'
      Send-Phone 'com.whatsapp.w4b' 'WhatsApp Business' 'Family fun: Sita' 'only on the phone'
      Assert-Seen 'only on the phone |'
      if ((Get-Times 'said only once |') -ne 1) { throw "a message from both was read twice`n$(Read-Log)" }
      Assert-Never 'PHONE'
    }
    if ($FakeTeams) { Test-Teams }
  }
  else {
    Send-Toast 'Family' 'Ravi: something to read later'
    Assert-Seen "SPEAK $from, Family: Ravi: something to read later |"
  }

  if ($Part -ne 'reading') {
    # Starting it again must not start a second reader.
    $second = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru
    if (-not $second.WaitForExit(10000)) { $second.Kill(); throw 'a second copy kept running' }
    'ok: only one copy runs'

    # The second start opened the window of the first. Use its real buttons.
    $window = Get-Window
    Push-Button 'Read my notifications now'
    Assert-Seen 'DRAWER'
    Push-Button 'Stop talking'
    Assert-Seen 'STOPPED'
    Push-Button 'Apps and chats'
    foreach ($i in 1..30) { try { $null = Find-Control 'Show * more apps'; break } catch { Start-Sleep -Milliseconds 500 } } # Windows has listed the apps
    if ($TestComputer) {
      Push-Button 'Show 1 app on your phone'
      Switch-Choice 'Rapido'
      Send-Phone 'com.rapido.passenger' 'Rapido' 'Your ride' 'the driver is here'
      Assert-Seen 'SPEAK Rapido, Your ride: the driver is here |'
    }
    Write-Into 'Find an app' 'notepad'
    Switch-Choice 'Notepad'
    if (-not [IO.File]::ReadAllText((Join-Path $Work 'NotificationReader.settings.json')).Contains('"Notepad"')) { throw 'Notepad was not switched on' }
    'ok: an installed app can be found and switched on before its first notification'
    if ($TestComputer) {
      Switch-Choice 'Skip group chats'
      Send-Group 'Old friends' 'Ravi Kumar' 'only for the group'
      Assert-Seen 'SKIP WhatsApp: group chats are skipped'
      Assert-Never 'only for the group'
      Send-Group 'Family fun' '~ Sita' 'you chose this group'
      Assert-Seen 'SPEAK WhatsApp, Sita in Family fun: you chose this group |'
      Send-Toast 'Ravi Kumar' 'only for you' 'NRTest.WhatsApp'
      Assert-Seen 'SPEAK WhatsApp, Ravi Kumar: only for you |'
      Send-Toast 'Cousins' 'Anil' 'NRTest.Telegram' -more '<text>only for the cousins</text>'
      Assert-Seen 'SKIP Telegram Desktop: group chats are skipped'
      Send-Toast 'New person' "~ New person$([char]0x200E): is this Ravi?" 'NRTest.Telegram' # not in the contacts, but not a group
      Assert-Seen 'SPEAK Telegram Desktop, New person: is this Ravi? |'
      Assert-Never 'only for the cousins'
    }
    Push-Button 'Back'
    if ($TestComputer) {
      Set-DoNotDisturb 'On'
      Send-Toast 'Family' 'Ravi: read, because the choice is off'
      Assert-Seen "SPEAK $from, Family: Ravi: read, because the choice is off |"
      Push-Button 'Quiet times'
      Switch-Choice 'Obey Do not disturb'
      Push-Button 'Back'
      Send-Toast 'Family' 'Ravi: sent while quiet'
      Assert-Seen "SKIP ${from}: Do not disturb was on"
      Assert-Never 'sent while quiet'
      Send-Toast 'Mom' 'please call me'
      Assert-Seen "SPEAK $from, Mom: please call me |" # this chat has a star
      Set-DoNotDisturb 'Off'
      Assert-Seen "SPEAK $from, Family: Ravi: sent while quiet |" # what was missed
    }

    Wait-ForSilence
    Push-Button 'Pause'
    Push-Button '30 minutes'
    Send-Toast 'Family' 'Ravi: sent during the pause'
    Assert-Seen "SKIP ${from}: you paused it"
    Assert-Never 'sent during the pause'
    Push-Button 'Recent (1 missed)'
    Push-Button 'Test Chat Family Ravi: sent during the pause'
    Assert-Seen "SPEAK $from, Family: Ravi: sent during the pause |" # the user asked for it
    Push-Button 'Back'
    Push-Button 'Go on reading'

    Send-Story 1
    Send-Keys 'S'
    Assert-Seen 'KEY S'
    $drawers = [regex]::Matches((Read-Log), 'DRAWER').Count
    Send-Keys 'R'
    Assert-Seen 'KEY R'
    Start-Sleep 1
    if ([regex]::Matches((Read-Log), 'DRAWER').Count -le $drawers) { throw 'the keys did not read the notifications' }
    Push-Button 'Stop talking'
    'ok: the shortcut keys work'
    if ($TestComputer) {
      Push-Button 'Quiet times'
      Switch-Choice 'Stay quiet while I am using the laptop'
      [Smoke.Native]::Press(0x7E) # F15, which does nothing
      Send-Toast 'Family' 'Ravi: sent while busy'
      Assert-Seen "SKIP ${from}: you were using the laptop"
      Switch-Choice 'Stay quiet while I am using the laptop'
      Push-Button 'Back'
      Assert-Seen "SPEAK $from, Family: Ravi: sent while busy |"
      Send-Keys 'L'
      Assert-Times "SPEAK $from, Family: Ravi: sent while busy |" 2

      # A call starts while it is talking. The message is read again after the call.
      Push-Button 'Quiet times'
      Switch-Choice 'Stay quiet while the microphone is in use'
      Push-Button 'Back'
      $stops = Get-Times 'STOPPED'
      Send-Story 2 4
      Set-Microphone $true
      Assert-Times 'STOPPED' ($stops + 1)
      Start-Sleep 3
      if ((Get-Times 'Story: Part 2.') -ne 1) { throw "it went on talking during the call`n$(Read-Log)" }
      Set-Microphone $false
      Assert-Times 'Story: Part 2.' 2
      Push-Button 'Stop talking'
      Push-Button 'Recent'
      $null = Find-Control '*Not read, because you stopped it*'
      Push-Button 'Back'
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
    Push-Button 'Quiet times'
    Switch-Choice 'Stay quiet while the laptop is locked'
    Push-Button 'Back'
    Send-Lock $true
    Send-Toast 'Family' 'Ravi: sent while locked'
    Assert-Seen "SKIP ${from}: the laptop was locked"
    Assert-Never 'sent while locked'
    Send-Lock $false
    Assert-Seen "SPEAK $from, Family: Ravi: sent while locked |" # what was missed

    # What was waiting for the voice when the screen was locked is read afterwards, too.
    Send-Story 3 3
    Send-Toast 'Family' 'Ravi: waiting while you lock'
    Start-Sleep 1
    Send-Lock $true
    Start-Sleep 3
    Assert-Never 'waiting while you lock'
    Send-Lock $false
    Assert-Seen "SPEAK $from, Family: Ravi: waiting while you lock |"
    Assert-Times 'Story: Part 3.' 2

    # Someone chooses "Shut down" and then cancels it, but Windows has already asked every program.
    foreach ($message in 0x11, 0x16) { $null = [Smoke.Native]::Tell($app.Id, $message, 0, '') }
    Send-Toast 'Family' 'Ravi: after the cancelled shutdown'
    Assert-Seen "SPEAK $from, Family: Ravi: after the cancelled shutdown |"
    $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() # it goes on near the clock
    Start-Sleep 1
    $null = Start-Process (Join-Path $Work 'NotificationReader.exe') -PassThru
    $window = Get-Window
    $null = Find-Control 'Recent*'
    'ok: after the cancelled shutdown, the window can be closed and opened again'
    Assert-Never 'is still running' # its own notifications are not read
  }
  Assert-Never 'CRASH'
  'ALL WINDOWS CHECKS PASSED'
}
finally {
  if (-not $app.HasExited) { $app.Kill() }
  if (Test-Path $microphone) { Remove-Item $microphone }
  if ($teams -and -not $teams.HasExited) { $teams.Kill() }
  if (Test-Path $phone) { [IO.File]::WriteAllText("$phone\stop.txt", '') }
  # Take only the test notifications and the made-up apps away again.
  foreach ($id in $ids.Keys) {
    foreach ($tag in $script:sent) { try { [Windows.UI.Notifications.ToastNotificationManager]::History.Remove($tag, 'nr-test', $id) } catch { } }
    Remove-Item "$keys\$id" -Recurse -ErrorAction SilentlyContinue
  }
}
