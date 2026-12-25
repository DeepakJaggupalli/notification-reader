# Lets the last released version run in one folder and opens this version from another one, like after a download.
# It must take the place of the old one, and the choices must stay. Usage: update.ps1 -Exe NotificationReader.exe -Work FOLDER
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$there = (New-Item -ItemType Directory -Force "$Work\app").FullName
$downloads = (New-Item -ItemType Directory -Force "$Work\downloads").FullName
$old = "$there\NotificationReader.exe"
$new = "$downloads\NotificationReader (1).exe" # the name a browser gives to the second download
Copy-Item $Exe $new
Invoke-WebRequest 'https://github.com/DeepakJaggupalli/notification-reader/releases/latest/download/NotificationReader.exe' -OutFile $old -UseBasicParsing
$choices = '{"app":"notification-reader","version":1,"settings":{},"apps":{"default":false,"on":["WhatsApp"],"off":[]}}'
[IO.File]::WriteAllText("$there\NotificationReader.settings.json", $choices)
function Get-Version($file) { [Diagnostics.FileVersionInfo]::GetVersionInfo($file).FileVersion }
"the old one is $(Get-Version $old), the new one $(Get-Version $new)"

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ui = [System.Windows.Automation.AutomationElement]
Add-Type -Namespace UpdateTest -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);'
$wanted = Get-Version $new
$first = Start-Process $old -ArgumentList '--tray' -PassThru
$null = $first.Handle # or its exit code is not kept
Start-Sleep 4
$second = Start-Process $new -ArgumentList '--tray' -PassThru
try {
  $its = New-Object System.Windows.Automation.PropertyCondition $ui::ProcessIdProperty, $second.Id
  foreach ($i in 1..50) { $question = $ui::RootElement.FindFirst('Children', $its); if ($question) { break }; Start-Sleep -Milliseconds 300 }
  if (-not $question) { throw 'it did not ask' }
  ($question.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | '
  $null = [UpdateTest.Native]::PostMessage([IntPtr]$question.Current.NativeWindowHandle, 0x111, [IntPtr]6, [IntPtr]::Zero) # the message of the button "Yes"

  foreach ($i in 1..60) { $running = Get-Process NotificationReader -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $old -and $_.Id -ne $first.Id }; if ($running) { break }; Start-Sleep -Milliseconds 300 }
  if (-not $running) { throw 'the new one does not run in the old place' }
  if (-not $first.HasExited -or $first.ExitCode -ne 0) { throw "the old one did not end by itself: $($first.HasExited) $($first.ExitCode)" }
  if (-not $second.WaitForExit(10000)) { throw 'the downloaded one still runs' }
  if ((Get-Version $old) -ne $wanted) { throw "wrong version: $(Get-Version $old)" }
  if (Test-Path "$old.new") { throw 'a draft was left behind' }
  if (-not [IO.File]::ReadAllText("$there\NotificationReader.settings.json").Contains('"default":false,"on":["WhatsApp"]')) { throw 'the choices are gone' }
  Start-Sleep 3
  if ($running.HasExited) { throw 'the new one ended again' }
  'ok: the new version took the place of the old one, and the choices are still there'

  # Opened once more, it is the same version, so it must not ask again.
  $third = Start-Process $new -ArgumentList '--tray' -PassThru
  if (-not $third.WaitForExit(10000)) { throw 'it asks although the versions are the same' }
  'ALL UPDATE CHECKS PASSED'
}
finally { Get-Process 'NotificationReader*' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$there*" -or $_.Path -like "$downloads*" } | Stop-Process -Force }
