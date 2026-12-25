#!/bin/bash
# Runs on a virtual phone: posts real notifications and checks what is spoken and what is not.
# Usage: smoke.sh DEBUG_APK RELEASE_APK PART
# The parts reading, calls, screens and release do not need each other, so each can run on a phone of its own.
set -e
PKG=app.notificationreader
SHOTS=${SHOTS:-shots}; mkdir -p "$SHOTS"

log()      { adb logcat -d -v raw -s NotifReader:I; }
crashes()  { adb logcat -d -s AndroidRuntime:E ActivityManager:E | grep -E "Process: $PKG|ANR in $PKG" || true; }
fail()     { echo "FAILED: $1"; echo "--- log"; log; adb logcat -d -s AndroidRuntime:E | tail -40; adb exec-out screencap -p > "$SHOTS/failed.png"; exit 1; }
ok()       { echo "ok: $1"; }
count()    { log | grep -cF -- "$1" || true; }
wait_for() { for _ in $(seq 1 "${2:-60}"); do if log | grep -qF -- "$1"; then ok "$1"; return; fi; sleep 0.5; done; fail "never saw: $1"; }
never()    { [ "$(count "$1")" = 0 ] || fail "should not appear: $1"; ok "never: $1"; }
times()    { local n; n=$(count "$2"); [ "$n" = "$1" ] || fail "expected $1 times, saw $n times: $2"; ok "$1 times: $2"; }
more()     { for _ in $(seq 1 80); do [ "$(count "$1")" -gt "$2" ] && ok "again: $1" && return; sleep 0.5; done; fail "not again: $1"; }
post()     { adb shell "cmd notification post $1" >/dev/null; }
say()      { post "-S messaging --conversation '$1' --message '$2' t$((++N)) x"; }
story()    { post "-S bigtext -t Story s$((++N)) 'Part $N. $(printf 'and then they walked a little further %.0s' $(seq 1 10))'"; wait_for "Story: Part $N."; }
fake()     { adb shell am broadcast -n $PKG/.FakeChat "$@" >/dev/null; }
open()     { adb shell am start -W -n $PKG/."$1" >/dev/null; sleep 2; }
back()     { adb shell input keyevent BACK; sleep 1; }
screen()   { for _ in 1 2 3 4 5; do adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1 && adb shell cat /sdcard/ui.xml | tr '>' '\n' && return; sleep 1; done; }
place()    { screen | grep -E "(text|content-desc)=\"$1" | head -1 | grep -o 'bounds="[^"]*"' | tr -c '0-9\n' ' ' | awk '{print int(($1+$3)/2), int(($2+$4)/2)}'; }
tap() {
  local xy
  for _ in 1 2 3 4; do
    xy=$(place "$1"); [ -n "$xy" ] && break
    adb shell input swipe 500 1500 500 700 300; sleep 1 # it may be further down
  done
  [ -n "$xy" ] || fail "not on screen: $1"
  adb shell input tap $xy; sleep 1.5
}
shown()    { for _ in $(seq 1 10); do screen | grep -F "$1" | grep -qF "$2" && return; sleep 1; done; return 1; }
phone()    { for _ in $(seq 1 30); do adb shell dumpsys telephony.registry | grep -q "mCallState=$1" && break; sleep 0.5; done; sleep 2; } # 0: no call, 2: answered
shot()     { adb exec-out screencap -p > "$SHOTS/$1.png"; }
N=0

# On a slow virtual phone other apps can hang. Their message must not cover this app. Its own faults are found in the log.
adb shell settings put global hide_error_dialogs 1
# A busy phone would otherwise push the lines of this app out of its log.
adb logcat -G 16M

test_build() {
  adb install -r -g "$1" >/dev/null
  # Choices a user could have made.
  adb shell "run-as $PKG sh -c 'mkdir -p shared_prefs; cat > shared_prefs/settings.xml'" <<'XML'
<?xml version='1.0' encoding='utf-8' standalone='yes' ?>
<map>
  <set name="chats:Shell.off"><string>Office</string></set>
  <set name="important:Shell"><string>Mom</string></set>
  <string name="words">urgent</string><string name="skip">big sale</string>
  <boolean name="remind" value="true" /><boolean name="catchUp" value="true" /><boolean name="shake" value="true" />
</map>
XML
  adb logcat -c
  adb shell cmd notification allow_listener $PKG/$PKG.ReaderService
  wait_for "CONNECTED" 120
  # A phone that was just switched on can need a minute before its voice says the first words.
  post "-S bigtext -t Morning m1 'good morning'"
  wait_for "Morning: good morning -> true" 240
  wait_for "DONE" 240
}

# What is spoken, what is skipped, and what is said later.
reading() {
  say Family "Ravi:dinner is ready"
  wait_for "SPEAK Shell, Ravi in Family: dinner is ready -> true"
  # A chat app sends all older messages again with every new one. Each must be read once, and the chat is named once.
  for step in 2 3 4; do fake --ei step $step; sleep 1; done
  wait_for "SPEAK Notification Reader, Ravi in Trip: first message -> true"
  wait_for "SPEAK Sita: second message -> true"
  wait_for "third message -> true" # with the name of the chat when it came more than 10 seconds later
  say Office "Boss:come early"
  wait_for "SKIP this chat is switched off"
  say Office "Boss:this is urgent"
  wait_for "Boss in Office: this is urgent -> true"
  say Family "Shop:our big sale starts"
  wait_for "SKIP it has a word you skip"
  say Family "Bank:your OTP is 482910"
  wait_for "a code, not read aloud -> true"
  post "-S bigtext -t Battery a1 'charge now'"
  wait_for "SPEAK Shell, Battery: charge now -> true"
  post "-S bigtext -t Battery a2 'charge now'"

  sleep 2
  times 1 "first message"
  times 1 "second message"
  times 1 "third message"
  times 1 "Battery: charge now"
  never "my own reply"
  never "from 1 chat"
  never "come early"
  never "our big sale"
  never "482910"
  wait_for "SPEAK Reminder, Shell, Boss in Office: this is urgent -> true" 90

  # Android 10 cannot switch Do Not Disturb from a script, so that check starts with Android 11.
  DND=no; if adb shell cmd notification set_dnd priority >/dev/null 2>&1; then DND=yes; fi
  echo "can switch Do Not Disturb: $DND"
  if [ $DND = yes ]; then
    for _ in $(seq 1 20); do [ "$(adb shell settings get global zen_mode)" = 0 ] || break; sleep 0.5; done
    sleep 2
    say Family "Ravi:late night joke"
    wait_for "SKIP Do Not Disturb was on"
    never "late night joke"
    say Mom "Mom:please call me"
    wait_for "SPEAK Shell, Mom: please call me -> true"
    adb shell cmd notification set_dnd off
    wait_for "late night joke -> true" # what was missed
    wait_for "SPEAK Reminder, Shell, Mom: please call me -> true" 90
  fi

  wait_for "DONE" # the voice engine really played something to the end
  never "ERROR"

  # Telugu must give a sound even when that voice was never downloaded and the phone is offline.
  adb shell svc wifi disable; adb shell svc data disable; sleep 3
  before=$(count DONE)
  say Family "Sita:భోజనం సిద్ధం"
  more DONE "$before"
  log | grep -F "Sita in Family" || true
  adb shell svc wifi enable; adb shell svc data enable
}

# Callers, and stopping the voice.
calls() {
  story
  adb emu gsm call 5550100 >/dev/null
  wait_for "SPEAK A number ending in 0 1 0 0 is calling -> true"
  say Family "Ravi:are you free"
  wait_for "SKIP you were in a call"
  shot android-call
  more "0 1 0 0 is calling" 1 # it is said again while it rings
  adb shell input keyevent CALL; phone 2
  answered=$(count "is calling"); sleep 7
  times "$answered" "is calling"
  adb emu gsm cancel 5550100 >/dev/null; phone 0
  never "are you free"
  for _ in 1 2 3 4 5; do
    fake --es call start; sleep 2
    [ "$(count "SKIP call: you were in a call")" -gt "${busy:-0}" ] || break
    busy=$(count "SKIP call: you were in a call") # a slow phone is still ending the first call
    fake --es call end; sleep 4
  done
  wait_for "SPEAK Ravi is calling on Notification Reader -> true"
  fake --es call end; sleep 2 # the caller gave up
  over=$(count "Ravi is calling"); sleep 7
  times "$over" "Ravi is calling"

  # Shaking stops the voice, also when the app itself was never opened.
  story
  for _ in 1 2 3 4; do adb emu sensor set acceleration 26:0:9.8 >/dev/null; sleep 0.1; adb emu sensor set acceleration -26:0:9.8 >/dev/null; sleep 0.1; done
  adb emu sensor set acceleration 0:9.77:0.813 >/dev/null
  wait_for "STOPPED by shaking"
}

# Every page and every button.
screens() {
  say Office "Boss:come early"
  say Family "Ravi:are you free"
  wait_for "are you free -> true"
  open MainActivity
  shot android-main
  tap "Read my notifications now"
  wait_for "DRAWER"
  more "are you free -> true" 1 # read again when asked
  tap "Stop talking"
  tap "Apps and chats"; sleep 2
  shot android-apps
  tap "Choose chats in Shell"
  screen | grep -qF 'text="Office' || fail "Office is missing from the chat list"
  tap "Family is important"
  shot android-chats
  tap "Family is important" # no star any more, so that the quiet times below count
  back; back
  tap "What you hear"
  shot android-hear
  tap "Say who is calling"
  back
  story
  adb emu gsm call 5550100 >/dev/null
  wait_for "SKIP call: callers are not announced"
  wait_for "STOPPED by a call"
  adb emu gsm cancel 5550100 >/dev/null; phone 0
  tap "Quiet times"
  shot android-quiet
  tap "From 10:00"; shot android-time; back
  tap "Stay quiet while I am using"
  say Family "Ravi:you are busy"
  wait_for "SKIP you were using the phone"
  tap "Stay quiet while I am using"
  back
  tap "Voice"; sleep 2
  tap "Choose voice"
  shot android-voices
  shown 'The phone' 'own choice' || fail "the voices are not shown"
  tap "Done"
  shot android-voice
  back
  tap "Help and updates"
  shot android-help
  back
  tap "Pause"
  tap "30 minutes"
  say Family "Ravi:shall we go"
  wait_for "SKIP you paused it"
  shot android-paused
  tap "Go on reading"
  fake --ei step 5; sleep 2
  tap "Recent"
  shot android-recent
  tap "Read what I missed"
  wait_for "you are busy -> true"
  wait_for "shall we go -> true"
  tap "Reply"
  tap "On my way"
  shot android-reply
  tap "Send"
  wait_for "ANSWER On my way"
  back

  open FakeHome
  shot android-widget
  before=$(count "DRAWER"); tap "Read now"; more "DRAWER" "$before"
  tap "Stop"
  before=$(count "DRAWER")
  adb shell cmd statusbar add-tile $PKG/.NowTile; sleep 2
  adb shell cmd statusbar click-tile $PKG/.NowTile
  more "DRAWER" "$before"
  adb shell cmd statusbar remove-tile $PKG/.NowTile

  back
  adb shell cmd uimode night yes >/dev/null; sleep 1
  open MainActivity
  shot android-main-dark
  tap "Recent"
  shot android-recent-dark
  tap "Reply"
  shot android-reply-dark
  adb shell cmd uimode night no >/dev/null
}

# The app that people install.
release() {
  adb install "$1" >/dev/null
  adb logcat -c
  if adb shell dumpsys package $PKG | grep -q 'android.permission.INTERNET'; then fail "the release app asks for internet"; fi
  ok "no internet permission"
  open MainActivity
  shot android-first-start
  screen | grep -qF 'Allow notification access' || fail "the first screen does not ask for access"
  # The same command the USB installer uses.
  adb shell cmd notification allow_listener $PKG/$PKG.ReaderService
  for try in 1 2 3; do # what comes before the app is connected is not new
    sleep 3; say Family "Ravi:release check $try"; sleep 3
    adb shell input keyevent HOME; sleep 2; open MainActivity
    shown 'Last notification: Shell' 'read aloud' && break
    [ $try -lt 3 ] || fail "the release app did not read the message"
  done
  shot android-ready
  ok "release app read the message"
  never "release check" # message text is never written to the log

  # Without a working voice, the main screen says so.
  for engine in $(adb shell cmd package query-services --brief -a android.intent.action.TTS_SERVICE | tr -d '\r ' | grep / | cut -d/ -f1 | sort -u); do
    echo "switching off the voice: $engine"; adb shell pm disable-user --user 0 "$engine" >/dev/null
  done
  say Family "Ravi:nobody hears this"
  shown 'Last notification' 'voice did not work' || fail "the app does not say that the voice is missing"
  shot android-no-voice
  ok "a missing voice is reported"
}

echo "=== $3"
[ "$3" = release ] || test_build "$1"
"$3" "$2"
[ -z "$(crashes)" ] || fail "the app crashed"
# Android 17 silences sound in the background and does not tell the app. Only Android's own list shows it. Android 16 only writes what it "would" do.
! adb shell dumpsys audio | grep -E "AudioHardening (background playback muted|focus request for req [0-9]+ ignored) for ($PKG|com.google.android.tts)" || fail "Android silenced the voice"
ok "Android lets the voice be heard"
echo "ALL PHONE CHECKS PASSED: $3"
