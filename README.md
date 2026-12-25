# Notification Reader

Reads your notifications out loud, on an Android phone and on a Windows laptop.

- Reads everything that arrives, or only what you choose: apps, chats, groups and people. Messages with words such as "sale" can be skipped.
- Hides OTPs, codes and passwords: you hear who sent it, but not the code.
- Stays quiet when it should: silent mode, Do Not Disturb, calls, a locked laptop, quiet hours, or whenever no headphones are connected. You can also pause it for a while.
- Give important people a star, or choose words such as your name. Those messages are read even in quiet times and, if you want, once more when they stay unread.
- Stops at once when a call starts or you pause it, and keeps the rest for later.
- Lists what came in lately, so you can hear it again or catch up on what you missed.
- Talks naturally: the same chat is not named twice, "brb" becomes "be right back", and long messages can be kept short.
- Sends nothing to its developer ([privacy policy](android/app/src/main/assets/privacy.md)). The phone app has no internet permission. It gives the words to the voice app of the phone, and some voices use the internet. The laptop app never uses the internet. (For apps on the phone, it looks up their names in the list of senders that Windows keeps.)

Only on the phone: it says who is calling, and you can answer a message by typing or speaking. If you switch it on under **Voice**, shaking the phone stops the voice. There are buttons for the home screen and the quick settings.

Only on the laptop: it also reads the pop-ups of Microsoft Teams, which are not normal Windows notifications. In any program, Ctrl + Alt + S stops the voice, Ctrl + Alt + L can say the last message again and Ctrl + Alt + R can read your notifications. When you lock the laptop, the voice stops at once, and you can hear the rest afterwards.

It cannot work on an iPhone, because Apple does not let an app read other apps' notifications.

## Install

Get the files from the [latest release](https://github.com/DeepakJaggupalli/notification-reader/releases/latest).

| Device | What to do |
|---|---|
| Laptop (Windows 10 or 11) | Download `NotificationReader.exe` and open it. If Windows warns you, choose **More info**, then **Run anyway**. |
| Phone (Android 10 or newer) | Connect it to the laptop by USB, download `Install-on-phone.cmd` and open it. Then open the app on the phone and tap **Agree**. |

The phone app can also be installed by opening `notification-reader.apk` on the phone. In some countries, including India, Google Play Protect blocks apps that read notifications when they are downloaded this way, so the USB way is the reliable one.

**Blocked on your phone?** [Hear your phone without this app](docs/phone.md) shows two ways that need no app from outside the Play Store.

**A phone that a company manages:** ask its IT admin first. The part [For an IT admin](#for-an-it-admin) tells them what they need to know.

**A new version:** on the laptop, open the new file. When the old version is running or starts with Windows, the new one offers to take its place. On the phone, install it over the old one and open it once. Your choices stay.

## Hearing your phone through the laptop

Use this when the app cannot be on the phone itself. Microsoft's Phone Link shows the notifications of an Android phone on the laptop, and the laptop app reads them.

1. On the laptop, open **Phone Link**, choose **Android** and connect your phone. The phone needs Microsoft's app **Link to Windows**, which many phones already have.
2. In Phone Link, go to **Settings**, **Features**, **Notifications** and switch them on. Choose **View apps** and set each app you want to hear to **Feed and Banner**.
3. In Notification Reader, open **Apps and chats** and switch on the same apps. They are under **Your apps** or behind the button **Show apps on your phone**.

An app appears in both lists after its first notification, so let someone send you a message first. Each app on the phone has its own switch, and its chats, groups and people can be chosen like those on the laptop. An app with the same name on both, such as WhatsApp, has one switch for both.

When a message comes from the phone and also from an app on the laptop, it is read only once. If your company hides the text on the phone, you also hear "You have a new message". Then switch that app off in Phone Link, under **View apps**. The Teams or Outlook on your laptop still brings the text.

If a company manages the phone, its IT admin decides whether this is allowed. Phone Link does not support work accounts.

## Choosing what is read

Everything is under **Apps and chats**.

- **Apps:** switch off **Read every app** and switch on the ones you want, for example WhatsApp, Microsoft Teams and Outlook. All installed apps are in the list.
- **Chats, groups and people:** choose **Choose chats** below an app and switch off **Read every chat**. Then switch on the ones you want. On the laptop you can also type names such as "Family, Ravi, Project team" before the first message arrives, and for apps such as Outlook the buttons there say "senders" instead of "chats".
- **Groups:** **Skip group chats** leaves them out. You still hear groups with a star and messages with one of your words, and on the laptop also groups you chose while **Read every chat** is off. On the phone it is under **What you hear**. On the laptop it works for WhatsApp, Teams, Telegram and the chat apps of a linked phone.
- **Stars** are for the most important chats. They are read even in quiet times.
- **Websites** (laptop) send their notifications through the browser, so they are read when the browser is switched on. Windows does not tell which website it was.
- **Recent** lists what came in. On the laptop, the dots beside a message let you switch its chat or its app on or off right there, or give the chat a star.

## Using both

- If this app is on both devices and both have the same chat apps, turn on **My laptop reads chat apps** on the phone, or **My phone reads chat apps** on the laptop. Messages are then not read twice.
- **Save settings** and **Load settings**, under **Phone and laptop**, copy your choices from one device to the other as a small file. Names you typed on the laptop become chats on the phone. There, a name has to be exactly the name of the chat.

## What it cannot read

- Text that an app leaves out of its notification, such as "2 new messages".
- Messages that Android 15 and newer hide from other apps because they look like codes.
- Chats that are muted, and usually the chat that is open on the screen.
- Ongoing items such as music players and downloads.
- On the laptop: messages of an app that is not running, or whose notifications are switched off. Teams messages are read when their pop-up appears. **Read my notifications now** does not include them, because Teams does not keep them in the notification centre, but **Recent** does.

## For an IT admin

Somebody in your company would like to hear notifications read aloud on an Android phone. This app can only be there if you allow it.

- **What it does:** it reads the notifications a person has chosen with the voice of the phone. It has no account and no internet permission, and it hides codes and passwords.
- **Fully managed phone:** in Microsoft Intune, choose **Apps**, **All Apps**, **Create**, then the platform **Android**, the category **Line-of-business app** and the app type **Intune**. Select `notification-reader.apk` and assign the app to the person.
- **The same through managed Google Play:** choose the app type **Managed Google Play** instead. Under **Private apps**, choose **+**, write a title, choose **Upload APK** and then **Create**. Choose **Select** and **Sync**, and assign the app to the person. You need no developer account and there is no fee. Google Play takes each package name only once worldwide, and `app.notificationreader` is kept for the page of this app in the Play Store. So this way needs a copy of this project with your own `applicationId` in `android/app/build.gradle.kts`.
- **Work profile:** the app cannot help there, because Android does not let apps in a work profile read notifications. An app on the personal side can read those of work apps only if your management allows it. With the Android Management API, its package name has to be in `personalAppsThatCanReadWorkNotifications`.
- **Teams and Outlook** only send "You have a new message" or "You have new mail" while your app protection policy blocks company data in notifications.
- **Where it comes from:** GitHub builds every release from the code on this page. The certificate of the APK has the SHA-256 `cda009f31fabce91191b86a5809f30a61a4a217788659434138e87a938140ac7`.

## For developers

| Folder | Contents |
|---|---|
| `android` | Phone app in Kotlin, without libraries |
| `windows` | Laptop app in C# for .NET Framework 4.8, which is part of Windows |
| `shared` | Rules both apps must follow. Both test suites run every case. |
| `tools` | USB installer for the phone |

GitHub Actions builds and tests everything on each push that changes an app. The phone app runs on virtual phones with Android 10, 14, 15, 16 and 17, and the laptop app is tested with real Windows notifications, with stand-ins for Microsoft Teams and for a phone behind Phone Link, and as an update of the last release. A release is published only when every check passes.

The edition for Google Play is the same app without the link to downloads outside of the Play Store. `PLAY=1 gradle -p android bundleRelease` builds it, and every run on GitHub keeps it as the artifact `google-play`.

The laptop app has two options for testing: `--log FILE` writes what it does to a file and shortens the wait for a reminder, and `--silent` plays no sound.
