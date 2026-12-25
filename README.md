# Notification Reader

Reads your notifications out loud, on an Android phone and on a Windows laptop.

- Reads everything that arrives, or only what you choose: apps, chats, groups and people. Messages with words such as "sale" can be skipped.
- Hides OTPs, codes and passwords: you hear who sent it, but not the code.
- Stays quiet when it should: silent mode, Do Not Disturb, calls, a locked laptop, quiet hours, or whenever no headphones are connected. You can also pause it for a while.
- Give important people a star, or choose words such as your name. Those messages are read even in quiet times and, if you want, once more when they stay unread.
- Lists what came in lately, so you can hear it again or catch up on what you missed.
- Talks naturally: the same chat is not named twice, "brb" becomes "be right back", and long messages can be kept short.
- Everything stays on the device. The phone app has no internet permission, and the laptop app never uses the internet.

Only on the phone: it says who is calling, you can answer a message by typing or speaking, and shaking the phone stops the voice. There are buttons for the home screen and the quick settings.

Only on the laptop: it also reads the pop-ups of Microsoft Teams, which are not normal Windows notifications. In any program, Ctrl + Alt + S stops the voice, Ctrl + Alt + L can say the last message again and Ctrl + Alt + R can read your notifications. When a call starts or you lock the laptop, the voice stops at once, and you can hear the rest afterwards.

It cannot work on an iPhone, because Apple does not let an app read other apps' notifications.

## Install

Get the files from the [latest release](https://github.com/DeepakJaggupalli/notification-reader/releases/latest).

| Device | What to do |
|---|---|
| Laptop (Windows 10 or 11) | Download `NotificationReader.exe` and open it. If Windows warns you, choose **More info**, then **Run anyway**. |
| Phone (Android 10 or newer) | Connect it to the laptop by USB, download `Install-on-phone.cmd` and open it. |

The phone app can also be installed by opening `notification-reader.apk` on the phone. In some countries, including India, Google Play Protect blocks apps that read notifications when they are downloaded this way, so the USB way is the reliable one.

**A new version:** on the laptop, open the new file. When the old version is running or starts with Windows, the new one offers to take its place. On the phone, install it over the old one. Your choices stay.

## Choosing what is read

Everything is under **Apps and chats**.

- **Apps:** switch off **Read every app** and switch on the ones you want, for example WhatsApp, Microsoft Teams and Outlook. All installed apps are in the list.
- **Chats, groups and people:** choose **Choose chats** below an app and switch off **Read every chat**. Then switch on the ones you want. On the laptop you can also type names such as "Family, Ravi, Project team" before the first message arrives.
- **Groups:** **Skip group chats** leaves them out, except the ones with a star. On the phone it is under **What you hear**. On the laptop it works for WhatsApp, Teams and Telegram.
- **Stars** are for the most important chats. They are read even in quiet times.
- **Websites** (laptop) send their notifications through the browser, so they are read when the browser is switched on. Windows does not tell which website it was.
- **Recent** lists what came in. On the laptop, the dots beside a message let you switch its chat or its app on or off right there, or give the chat a star.

## Using both

- If the same chat apps are on both devices, turn on **My laptop reads chat apps** on the phone, or **My phone reads chat apps** on the laptop. Messages are then not read twice.
- **Save settings** and **Load settings**, under **Phone and laptop**, copy your choices from one device to the other as a small file.

## What it cannot read

- Text that an app leaves out of its notification, such as "2 new messages".
- Messages that Android 15 and newer hide from other apps because they look like codes.
- Chats that are muted, and usually the chat that is open on the screen.
- Ongoing items such as music players and downloads.
- On the laptop: messages of an app that is not running, or whose notifications are switched off. Teams messages are read when their pop-up appears. **Read my notifications now** does not include them, because Teams does not keep them in the notification centre, but **Recent** does.

## For developers

| Folder | Contents |
|---|---|
| `android` | Phone app in Kotlin, without libraries |
| `windows` | Laptop app in C# for .NET Framework 4.8, which is part of Windows |
| `shared` | Rules both apps must follow. Both test suites run every case. |
| `tools` | USB installer for the phone |

GitHub Actions builds and tests everything on each push. The phone app runs on virtual phones with Android 10, 14 and 16, and the laptop app is tested with real Windows notifications, with a stand-in for Microsoft Teams and as an update of the last release. A release is published only when every check passes.

The laptop app has two options for testing: `--log FILE` writes what it does to a file and shortens the wait for a reminder, and `--silent` plays no sound.
