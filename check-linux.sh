#!/bin/sh
# Runs the Linux checks side by side on invisible screens. Usage: check-linux.sh <folder with the published checks> [folder for pictures]
# From Windows, check-linux.ps1 builds them and calls this in WSL.
here=$(cd "$(dirname "$0")" && pwd); run=$(mktemp -d); trap 'kill $x1 $x2 2>/dev/null; rm -rf "$run"' EXIT
cp -r "$1" "$run/app"; cp "$here/tests/player.py" "$run/"; cd "$run" || exit 1; app="$run/app/GameChat.App.Tests"; chmod +x "$app" "$run/app/core/GameChat.Core.Tests" "$run/app/full/GameChat"
Xvfb :91 -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 & x1=$!
Xvfb :92 -screen 0 1280x720x24 -nolisten tcp >/dev/null 2>&1 & x2=$!
unset WAYLAND_DISPLAY; sleep 1
part() { name=$1; shift; { "$@" > "$name.txt" 2>&1; echo "exit $?" >> "$name.txt"; } & }
part core timeout 50 "$run/app/core/GameChat.Core.Tests"
part linux env DISPLAY=:91 timeout 55 "$app" linux
part parts env GAMECHAT_PLAYER=1 timeout 30 dbus-run-session -- sh -c "python3 player.py & \"$app\" linux-parts; r=\$?; kill %1 2>/dev/null; exit \$r"
part startup env DISPLAY=:92 ${2:+GAMECHAT_PICTURE="$2/window.png"} timeout 50 "$app" linux-startup "$run/app/full/GameChat"
for j in core linux parts startup; do while ! grep -q '^exit ' $j.txt 2>/dev/null; do sleep .2; done; echo "=== $j"; cat $j.txt; done
if [ "$(cat core.txt linux.txt parts.txt startup.txt | grep -c '^exit 0')" = 4 ]; then echo EVERYTHING PASSED; else echo SOME PARTS FAILED; exit 1; fi
