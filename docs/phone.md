# Hear your phone without this app

Some phones block Notification Reader, because it comes from GitHub and not from the Play Store. The two ways on this page need no app from outside the Play Store. In both, the voice comes from the phone itself.

| | Way 1: the Google app | Way 2: the app SpeakThat! |
|---|---|---|
| Install | Usually nothing. Some phones need the app Google Gemini from the Play Store | A free app from the Play Store |
| Reads | When you ask. With some headphones also by itself | Every new message by itself |
| You choose | A person, a group or an app, each time you ask | Apps and chats, once |

You can use both. If a company manages the phone, its IT admin decides whether an app may read notifications there.

## Way 1: ask the Google app

1. Open the **Settings** of the phone and choose **Apps**, **Special app access**, **Notification read, reply & control**, **Google**. Switch on **Allow notification access**. On some phones it is **Apps**, **More**, **Special access**, **Notification access**.
2. Say "Hey Google, play my notifications", or open the Gemini app, tap the microphone and say it there.
3. This works while the phone is unlocked. For a locked phone, open the Gemini app, tap your picture, **Settings**, **Gemini on lock screen**, and switch on **Use Gemini without unlocking** and **Make calls and send messages without unlocking**. Then open the **Settings** of the phone, **Notifications**, and switch on **Sensitive notifications**.

You can also say "Play my WhatsApp messages", "Read my messages from my Family group" or "Read all my messages in full".

**By itself, with headphones:** some headphones work together with Google's assistant. Connect them, open **Settings**, **Connected devices**, the settings of the headphones, **Digital assistant**, **Spoken notifications**. Switch on **Announce notifications** and choose the apps. Gemini has to be the assistant of the phone: **Settings**, **Apps**, **Default apps**, **Digital assistant app**, **Google**.

Google brings this to phones step by step, so yours may not have it yet. Google gets the messages it reads and shortens long ones. Its help pages say more about [reading messages](https://support.google.com/gemini/answer/15235441) and [headphones](https://support.google.com/gemini/answer/15456140).

## Way 2: every message by itself, with SpeakThat!

SpeakThat! is a free app from another developer, and its [code is public](https://github.com/mitchib1440/SpeakThat). Our file with ready settings saves you the setup. You then hear new messages from **WhatsApp, WhatsApp Business, Teams and Outlook**, with the name of who wrote. It stays quiet in silent mode, Do Not Disturb and calls.

Do everything on the phone. It takes about five minutes.

### Get the app and the file

1. Install [SpeakThat! Notification Reader](https://play.google.com/store/apps/details?id=com.micoyc.speakthat) from the Play Store.
2. Download the file [SpeakThat-settings.json](https://github.com/DeepakJaggupalli/notification-reader/releases/latest/download/SpeakThat-settings.json).

### Let it see your notifications

3. Open SpeakThat! and tap the arrow at the bottom right three times. Tap **Open Settings**.
4. Choose **SpeakThat!**, switch on **Allow notification access** and tap **Allow**.
5. Go back until you read **Permission granted!** Then tap the arrow with a line beside it, in the middle at the bottom. If a notice about Google's rules for developers comes, tap **OK**.

<img src="phone/next.png" width="160" alt="The arrow at the bottom right"> <img src="phone/open-settings.png" width="160" alt="The button Open Settings"> <img src="phone/switch.png" width="160" alt="The switch Allow notification access"> <img src="phone/allow.png" width="160" alt="The button Allow"> <img src="phone/skip.png" width="160" alt="The arrow with a line beside it">

### Load the file

6. Tap **SpeakThat! Settings**, **General Settings**, and at the bottom **Import Configuration**. Choose **SpeakThat-settings.json**.
7. Tap **Enable** and **Allow**. This is how the app knows that you are in a call.
8. Tap **Import Rules**, not Skip Rules. Without the rules you do not hear who wrote.

<img src="phone/settings.png" width="160" alt="The button SpeakThat! Settings"> <img src="phone/import.png" width="160" alt="Import Configuration at the bottom"> <img src="phone/file.png" width="160" alt="The file in the list"> <img src="phone/enable.png" width="160" alt="The button Enable"> <img src="phone/import-rules.png" width="160" alt="The button Import Rules">

That is all. Lock the phone and let someone send you a message.

### If you hear nothing

- Open SpeakThat! and tap the stethoscope at the top. If the phone asks whether SpeakThat! may send notifications, tap **Allow**. The test tells you what is wrong with the voice, the volume or the access.
- The test is fine, but an app stays silent? Then this app is not ticked under [More apps](#more-apps), or a name under [Only some chats](#only-some-chats) is not right.
- The phone must not be on silent or vibrate, Do Not Disturb must be off, and the media volume must be up.
- Muted chats are not read, and apps whose notifications are set to **Silent** in the settings of the phone are not read either.
- If it stops after some hours, open **SpeakThat! Settings**, **General Settings**, switch on **Battery Optimisation Exemption** and tap **Allow**. On OnePlus phones, also allow SpeakThat! under **Settings**, **Apps**, **Auto launch**.
- If the switch in step 4 is grey, your IT admin has locked it. Only the admin can change that.

### Only some chats

1. Open **SpeakThat! Settings**, **Conditional Rules**, **WhatsApp: only these chats** (or the one for Teams).
2. Tap the pencil beside **FIRST CHAT NAME**. Delete these words, type the name of a group or person exactly as WhatsApp shows it, and tap **Save** at the bottom. Do the same with **SECOND CHAT NAME**, or leave it as it is.
3. Tap **Save Rule** and switch the rule on.

You also hear a message from another chat when one of the names is in it.

<img src="phone/rule.png" width="160" alt="The rule in the list"> <img src="phone/names.png" width="160" alt="The two names with a pencil"> <img src="phone/type-name.png" width="160" alt="The field for the name, and the button Save"> <img src="phone/save-rule.png" width="160" alt="The button Save Rule"> <img src="phone/rule-on.png" width="160" alt="The switch of the rule">

### More apps

Open **SpeakThat! Settings**, **Filter Settings** and tap the button **Manage Apps**. Tick every app you want to hear, then tap the round button at the bottom right to save.

<img src="phone/manage-apps.png" width="160" alt="The button Manage Apps"> <img src="phone/choose-app.png" width="160" alt="An app with a tick, and the button to save">

### Good to know

- Messages with codes and passwords are not read: you only hear that something came from the app. A number without any word beside it cannot be recognised.
- WhatsApp sends unread messages again with every new one. So that you do not hear them twice, the same text is read only once in an hour. A second "ok" stays silent.
- In the normal WhatsApp (not Business), this also skips messages that come within 30 seconds after another one. To hear them all, open **SpeakThat! Settings**, **Compatibility Settings** and switch off **Enable notification deduplication**. Messages you have not opened yet are then read again with every new one.
- The voice reads the first 40 words. The rest of a long message is on the screen.
- If you only hear "You have a new message" from Teams or Outlook, your company hides the text in notifications. Only the IT admin can change that.
- If you hear "Sensitive notification content hidden", Android 15 or newer has hidden the message, because something in it looks like a code. For the next hour, more hidden messages of the same app stay silent.
- Music and videos stop while a message is read and go on afterwards. Shaking the phone stops the voice.
- We tested the file on virtual phones with Android 14, 15, 16 and 17, with stand-ins for these apps. SpeakThat! is not our app, so its next versions can look different. The notice at the first start says that it may stop working when Google's new rules for developers begin in 2026 or 2027.
