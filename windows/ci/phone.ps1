# Stands in for a phone that is linked with Microsoft's Phone Link. It runs as a part of Phone Link and shows notifications the same way:
# each app on the phone has a collection of its own, and its name stands above the message. Only for test computers.
# smoke.ps1 starts it and writes the orders, one file for each message.
param([Parameter(Mandatory)][string]$Orders)
$ErrorActionPreference = 'Stop'
$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.UI.Notifications.ToastCollection, Windows.UI.Notifications, ContentType = WindowsRuntime]
$null = [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom, ContentType = WindowsRuntime]
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTask = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$ofResult = ($asTask | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0].MakeGenericMethod([Windows.UI.Notifications.ToastNotifier])
$ofAction = ($asTask | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' })[0]
$manager = [Windows.UI.Notifications.ToastNotificationManager]::GetDefault()
$collections = $manager.GetToastCollectionManager()
$notifiers = @{}
try {
  [IO.File]::WriteAllText("$Orders\ready.txt", 'ready')
  while (-not (Test-Path "$Orders\stop.txt")) {
    foreach ($file in Get-ChildItem $Orders -Filter *.json | Sort-Object Name) {
      $o = [IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json
      $id = "YourPhoneNotifications_$($o.id)"
      if (-not $notifiers[$id]) {
        $null = $ofAction.Invoke($null, @($collections.SaveToastCollectionAsync((New-Object Windows.UI.Notifications.ToastCollection $id, $o.app, 'open', ([uri]'ms-appx:///Assets/x.png'))))).Wait(10000)
        $notifiers[$id] = $ofResult.Invoke($null, @($manager.GetToastNotifierForToastCollectionIdAsync($id))).Result
      }
      if ($o.text) {
        $x = New-Object Windows.Data.Xml.Dom.XmlDocument
        $texts = -join (@(if (-not $o.bare) { $o.app }) + $o.title + $o.text | ForEach-Object { "<text>$([Security.SecurityElement]::Escape($_))</text>" })
        $x.LoadXml("<toast><visual><binding template=`"ToastGeneric`">$texts</binding></visual><audio silent=`"true`"/></toast>")
        $notifiers[$id].Show((New-Object Windows.UI.Notifications.ToastNotification $x))
      }
      Remove-Item $file.FullName
    }
    Start-Sleep -Milliseconds 100
  }
} catch { [IO.File]::WriteAllText("$Orders\failed.txt", "$_ $($_.Exception.InnerException)") }
