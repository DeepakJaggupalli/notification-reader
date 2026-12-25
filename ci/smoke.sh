#!/bin/bash
# Installs the test build on an emulator, posts real notifications and checks what gets spoken.
set -ex
PKG=app.notificationreader
mkdir -p shots
adb install -r app/build/outputs/apk/debug/app-debug.apk
cat <<'XML' | adb shell "run-as $PKG sh -c 'mkdir -p shared_prefs; cat > shared_prefs/settings.xml'"
<?xml version='1.0' encoding='utf-8' standalone='yes' ?>
<map>
  <set name="apps"><string>com.android.shell</string></set>
  <boolean name="only:com.android.shell" value="true" />
  <set name="on:com.android.shell"><string>Family</string></set>
</map>
XML
adb logcat -c
adb shell cmd notification allow_listener $PKG/$PKG.ReaderService
sleep 10
post() { adb shell "cmd notification post -S messaging --conversation '$1' --message '$2' $3 x"; sleep 4; }
post Family 'Ravi:dinner is ready' t1
post Office 'Boss:come early' t2
post Family 'Bank:your OTP is 482910' t3
adb shell am start -W -n $PKG/.MainActivity; sleep 4
adb exec-out screencap -p > shots/main.png
adb shell input keyevent KEYCODE_HOME
LOG=$(adb logcat -d -s NotifReader AndroidRuntime:E)
echo "$LOG"
echo "$LOG" | grep -q 'SPEAK .*Ravi in Family: dinner is ready -> true'
echo "$LOG" | grep -q 'SKIP chat-off'
echo "$LOG" | grep -q 'SKIP otp'
! echo "$LOG" | grep -q 'come early'
! echo "$LOG" | grep -q "Process: $PKG"
echo "SMOKE PASSED"
