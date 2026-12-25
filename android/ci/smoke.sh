#!/bin/bash
# Runs on a virtual phone: posts real notifications and checks what is spoken and what is not.
# Usage: smoke.sh DEBUG_APK RELEASE_APK
set -e
PKG=app.notificationreader
SHOTS=${SHOTS:-shots}; mkdir -p "$SHOTS"

log()      { adb logcat -d -v raw -s NotifReader:I; }
crashes()  { adb logcat -d -s AndroidRuntime:E ActivityManager:E | grep -E "Process: $PKG|ANR in $PKG" || true; }
fail()     { echo "FAILED: $1"; echo "--- log"; log; adb logcat -d -s AndroidRuntime:E | tail -40; adb exec-out screencap -p > "$SHOTS/failed.png"; exit 1; }
ok()       { echo "ok: $1"; }
wait_for() { for _ in $(seq 1 60); do if log | grep -qF -- "$1"; then ok "$1"; return; fi; sleep 0.5; done; fail "never saw: $1"; }
never()    { if log | grep -qF -- "$1"; then fail "should not appear: $1"; fi; ok "never: $1"; }
once()     { local n; n=$(log | grep -cF -- "$1" || true); [ "$n" = 1 ] || fail "expected once, saw $n times: $1"; ok "once: $1"; }
post()     { adb shell "cmd notification post $1" >/dev/null; }
screen()   { for _ in 1 2 3 4 5; do adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1 && adb shell cat /sdcard/ui.xml | tr '>' '\n' && return; sleep 1; done; }
tap() {
  local xy; xy=$(screen | grep -F "text=\"$1" | head -1 | grep -o 'bounds="[^"]*"' | tr -c '0-9\n' ' ' | awk '{print int(($1+$3)/2), int(($2+$4)/2)}')
  [ -n "$xy" ] || fail "not on screen: $1"
  adb shell input tap $xy; sleep 1.5
}
shot()     { adb exec-out screencap -p > "$SHOTS/$1.png"; }

# On a slow virtual phone other apps can hang. Their message must not cover this app. Its own faults are found in the log.
adb shell settings put global hide_error_dialogs 1

echo "=== test build"
adb install -r -g "$1" >/dev/null
# A choice a user could have made: the Office chat is switched off.
adb shell "run-as $PKG sh -c 'mkdir -p shared_prefs; cat > shared_prefs/settings.xml'" <<'XML'
<?xml version='1.0' encoding='utf-8' standalone='yes' ?>
<map><set name="chats:Shell.off"><string>Office</string></set></map>
XML
adb logcat -c
adb shell cmd notification allow_listener $PKG/$PKG.ReaderService
wait_for "CONNECTED"

post "-S messaging --conversation Family --message 'Ravi:dinner is ready' t1 x"
wait_for "SPEAK Shell, Ravi in Family: dinner is ready -> true"
post "-S messaging --conversation Office --message 'Boss:come early' t2 x"
wait_for "SKIP this chat is switched off"
post "-S messaging --conversation Family --message 'Bank:your OTP is 482910' t3 x"
wait_for "SPEAK Shell, Bank in Family: a code, not read aloud -> true"
post "-S bigtext -t Battery a1 'charge now'"
wait_for "SPEAK Shell, Battery: charge now -> true"
post "-S bigtext -t Battery a2 'charge now'"

# A chat app sends all older messages again with every new one. Each must be read once.
for step in 1 2 3 4; do adb shell am broadcast -n $PKG/.FakeChat --ei step $step >/dev/null; sleep 1; done
wait_for "Ravi in Trip: third message"
sleep 2 # time for a late summary to appear, if it wrongly would
once "Ravi in Trip: first message"
once "Sita in Trip: second message"
once "Ravi in Trip: third message"
once "Battery: charge now"
never "my own reply"
never "from 1 chat"
never "come early"
never "482910"

# Android 10 cannot switch Do Not Disturb from a script, so that check starts with Android 11.
DND=no; if adb shell cmd notification set_dnd priority >/dev/null 2>&1; then DND=yes; fi
echo "can switch Do Not Disturb: $DND"
if [ $DND = yes ]; then
sleep 1
post "-S messaging --conversation Family --message 'Ravi:late night joke' t4 x"
wait_for "SKIP Do Not Disturb was on"
never "late night joke"
adb shell cmd notification set_dnd off
fi

wait_for "DONE" # the voice engine really played something to the end
never "ERROR"

# Telugu must give a sound even when that voice was never downloaded and the phone is offline.
adb shell svc wifi disable; adb shell svc data disable; sleep 3
played() { log | grep -c "DONE" || true; }
before=$(played)
post "-S messaging --conversation Family --message 'Sita:భోజనం సిద్ధం' t5 x"
for _ in $(seq 1 80); do [ "$(played)" -gt "$before" ] && break; sleep 0.5; done
log | grep -F "Sita in Family" || true
[ "$(played)" -gt "$before" ] || fail "a Telugu message made no sound"
ok "a Telugu message is heard while offline"
adb shell svc wifi enable; adb shell svc data enable

# A call stops the voice at once, and nothing is read while it lasts.
post "-S bigtext -t Story a3 '$(printf 'and then they walked a little further %.0s' $(seq 1 20))'"
wait_for "SPEAK Shell, Story"
sleep 1
adb emu gsm call 5550100 >/dev/null
wait_for "STOPPED by a call"
post "-S messaging --conversation Family --message 'Ravi:are you free' t6 x"
wait_for "SKIP you were in a call"
shot android-call
adb emu gsm cancel 5550100 >/dev/null; sleep 3
never "are you free"

adb shell am start -W -n $PKG/.MainActivity >/dev/null; sleep 2
shot android-main
tap "Read my notifications now"
wait_for "DRAWER"
[ $DND = no ] || once "Ravi in Family: late night joke" # skipped before, read when asked
tap "Choose apps and chats"; sleep 2
shot android-apps
tap "Choose chats in Shell"
shot android-chats
screen | grep -qF 'text="Office' || fail "Office is missing from the chat list"
adb shell input keyevent BACK; adb shell input keyevent BACK; sleep 1
adb shell cmd uimode night yes >/dev/null; sleep 2
shot android-main-dark
adb shell cmd uimode night no >/dev/null
[ -z "$(crashes)" ] || fail "the test build crashed"

echo "=== release build"
adb uninstall $PKG >/dev/null
adb install "$2" >/dev/null
adb logcat -c
if adb shell dumpsys package $PKG | grep -q 'android.permission.INTERNET'; then fail "the release app asks for internet"; fi
ok "no internet permission"
adb shell am start -W -n $PKG/.MainActivity >/dev/null; sleep 2
shot android-first-start
screen | grep -qF 'Allow notification access' || fail "the first screen does not ask for access"
# The same command the USB installer uses.
adb shell cmd notification allow_listener $PKG/$PKG.ReaderService
sleep 3
post "-S messaging --conversation Family --message 'Ravi:release check' r1 x"
sleep 3
adb shell input keyevent HOME; adb shell am start -W -n $PKG/.MainActivity >/dev/null; sleep 2
shot android-ready
screen | grep -F 'Last notification: Shell' | grep -qF 'read aloud' || fail "the release app did not read the message"
ok "release app read the message"
never "release check" # message text is never written to the log

# Without a working voice, the main screen says so.
for engine in $(adb shell cmd package query-services --brief -a android.intent.action.TTS_SERVICE | tr -d '\r ' | grep / | cut -d/ -f1 | sort -u); do
  echo "switching off the voice: $engine"; adb shell pm disable-user --user 0 "$engine" >/dev/null
done
post "-S messaging --conversation Family --message 'Ravi:nobody hears this' r2 x"
for _ in $(seq 1 10); do screen | grep -F 'Last notification' | grep -qF 'voice did not work' && break; sleep 1; done
shot android-no-voice
screen | grep -F 'Last notification' | grep -qF 'voice did not work' || fail "the app does not say that the voice is missing"
ok "a missing voice is reported"
[ -z "$(crashes)" ] || fail "the release build crashed"
echo "ALL PHONE CHECKS PASSED"
