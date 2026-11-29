#!/bin/bash
# Smoke test on an emulator (used by CI): install, open, first start, look around, check for crashes.
set +e
APK="$1"; PKG=io.github.shotgn16.lifehub
shot() {   # small JPEG as a base64 log line (SHOT name data), so it can be seen without downloading anything
  adb exec-out screencap -p > "/tmp/$1.png"
  python3 - "$1" <<'PY'
import base64, io, sys
from PIL import Image
im = Image.open(f"/tmp/{sys.argv[1]}.png").convert("RGB")
im.thumbnail((360, 800))
b = io.BytesIO(); im.save(b, "JPEG", quality=60)
print(f"SHOT {sys.argv[1]} " + base64.b64encode(b.getvalue()).decode())
PY
}
texts() { adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; adb shell cat /sdcard/ui.xml | grep -o 'text="[^"]*"' | grep -v 'text=""' | head -40 | tr '\n' ' '; }
tap_text() {   # taps the first element whose text contains $1
  adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1
  b=$(adb shell cat /sdcard/ui.xml | tr '>' '\n' | grep -F "$1" | grep -o 'bounds="[^"]*"' | head -1 | grep -oE '[0-9]+')
  set -- $b
  [ -n "$4" ] && adb shell input tap $(( ($1 + $3) / 2 )) $(( ($2 + $4) / 2 ))
}
no_anr() {   # the emulator's own apps sometimes hang ("Pixel Launcher isn't responding"): choose Wait
  adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1
  if adb shell cat /sdcard/ui.xml | grep -q "isn't responding"; then tap_text 'text="Wait"'; sleep 2; fi
}
adb install -r "$APK" || { echo "::error::APK didn't install"; exit 1; }
adb logcat -c
adb shell monkey -p $PKG -c android.intent.category.LAUNCHER 1 >/dev/null
sleep 40
no_anr
shot 1-start
echo "::notice title=screen 1::$(texts)"
no_anr; tap_text "Use LifeHub on this phone"; sleep 4
tap_text "e.g. Alex"; sleep 1; adb shell input text "Alex"; sleep 1; adb shell input keyevent 111; sleep 1
no_anr; tap_text "Start"; sleep 15
no_anr
shot 2-asks
# Android asks to allow notifications
tap_text 'text="Allow"'; sleep 15
no_anr
shot 3-today
echo "::notice title=screen 2::$(texts)"
crash=$(adb logcat -d | grep -E "FATAL EXCEPTION|Unhandled Exception|Unhandled managed exception|System\.[A-Za-z.]*Exception" | head -15)
running=$(adb shell pidof $PKG)
# Everything for the run's "phone-check" artifact
mkdir -p /tmp/phone-check && cp /tmp/*.png /tmp/phone-check/ 2>/dev/null
adb logcat -d > /tmp/phone-check/logcat.txt
adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; adb shell cat /sdcard/ui.xml > /tmp/phone-check/ui.xml
echo "----- LifeHub log -----"; adb logcat -d -s LifeHub:W chromium:I | grep -v "^-" | head -60
if [ -n "$crash" ]; then echo "$crash" | while read -r l; do echo "::warning::$l"; done; fi
adb logcat -d | grep -iE "lifehub|blazor|chromium.*console" | grep -iE "error|exception|fail" | head -15 | while read -r l; do echo "::warning::$l"; done
if [ -z "$running" ]; then
  echo "----- crash -----"
  adb logcat -d | grep -E "AndroidRuntime|DOTNET|monodroid|mono-rt" | head -120
  echo "----- crash buffer -----"; adb logcat -d -b crash | head -80
  echo "----- system -----"; adb logcat -d | grep -E "ActivityManager|ActivityTaskManager|libc|DEBUG|lowmemorykiller|lmkd" | grep -iE "lifehub|signal|fatal|kill|died|anr|backtrace|#0" | head -60
  # The emulator's own Google Play services sometimes crash under memory pressure, and Android then stops every
  # app using its font provider (WebView does). That isn't LifeHub's fault, so it only counts as a warning.
  if adb logcat -d | grep -qE "Killing [0-9]+:$PKG.*depends on provider .* in dying proc com.google.android.gms"; then
    echo "::warning::Android stopped LifeHub because the emulator's Google Play services crashed — not a LifeHub crash"
    exit 0
  fi
  echo "::error::LifeHub isn't running any more (crashed)"; exit 1
fi
echo "::notice::LifeHub opened and is still running"

# Battery: put the app in the background, check it's quiet and its scheduled check waits for a decent battery,
# then bring it back and make sure it comes back to life.
adb shell input keyevent KEYCODE_HOME; sleep 40
job=$(adb shell dumpsys jobscheduler $PKG | grep -E "JOB #|Required constraints|Satisfied constraints|Periodic|flex" | head -12)
echo "----- scheduled check -----"; echo "$job"
if echo "$job" | grep -q "JOB #"; then
  echo "$job" | grep -q "BATTERY_NOT_LOW" && echo "::notice::Background check is scheduled and waits for a decent battery" \
    || echo "::warning::Background check is scheduled but doesn't wait for battery"
else
  echo "::error::No background check is scheduled after setting up"; exit 1
fi
cpu=$(adb shell top -b -n 1 -p "$(adb shell pidof $PKG)" | tail -1 | awk '{print $9}')
echo "::notice::CPU use in the background: ${cpu}%"
adb shell monkey -p $PKG -c android.intent.category.LAUNCHER 1 >/dev/null; sleep 12
shot 4-resumed
[ -n "$(adb shell pidof $PKG)" ] && echo "::notice::LifeHub came back after being in the background" || { echo "::error::LifeHub didn't survive going into the background"; exit 1; }
