#!/bin/sh
# Runs the chat over a pretend game on a real GNOME desktop with Wayland, without a screen. Made for the Fedora machine in .github/workflows/gnome.yml.
# Usage: check-gnome.sh <folder with the published checks> <folder for pictures>
here=$(cd "$(dirname "$0")" && pwd); export app="$1" GAMECHAT_PICTURES="$2" GAMECHAT_HANDS="$here/tests/gnome.py"; mkdir -p "$2"
export XDG_RUNTIME_DIR=$(mktemp -d) XDG_SESSION_TYPE=wayland XDG_CURRENT_DESKTOP=GNOME LIBGL_ALWAYS_SOFTWARE=1; chmod 700 "$XDG_RUNTIME_DIR"
mkdir -p /run/dbus; [ -S /run/dbus/system_bus_socket ] || dbus-daemon --system --fork; python3 -m dbusmock --system --template logind >/tmp/logind.txt 2>&1 & sleep 2
exec dbus-run-session -- sh -c '
  gsettings set org.gnome.desktop.interface enable-animations false
  gnome-shell --version; gnome-shell --headless --wayland --unsafe-mode --virtual-monitor 1280x720 >"$GAMECHAT_PICTURES/shell.txt" 2>&1 & shell=$!
  for i in $(seq 60); do [ -e "$XDG_RUNTIME_DIR/wayland-0" ] && break; sleep .5; done; sleep 4
  export DISPLAY=:0 WAYLAND_DISPLAY=wayland-0 XAUTHORITY=$(ls "$XDG_RUNTIME_DIR"/.mutter-Xwaylandauth.* 2>/dev/null | head -1)
  dbus-update-activation-environment DISPLAY WAYLAND_DISPLAY XAUTHORITY XDG_CURRENT_DESKTOP XDG_SESSION_TYPE XDG_RUNTIME_DIR
  timeout 80 "$app/GameChat.App.Tests" gnome; r=$?
  echo "Xwayland was started with:"; for p in /proc/[0-9]*; do tr "\0" " " < $p/cmdline 2>/dev/null | grep "^[^ ]*Xwayland "; done
  echo "--- the desktop said"; tail -40 "$GAMECHAT_PICTURES/shell.txt"; kill $shell; exit $r'
