# Plays the person at a GNOME desktop: presses keys and moves the mouse through the desktop itself, as real ones do. Reads what to do line by line.
import sys, time
from gi.repository import Gio, GLib
bus = Gio.bus_get_sync(Gio.BusType.SESSION)
def call(name, path, face, what, args=None): return bus.call_sync(name, path, face, what, args, None, 0, 8000, None)
R = 'org.gnome.Mutter.RemoteDesktop'
for i in range(60):
    try: s = call(R, '/org/gnome/Mutter/RemoteDesktop', R, 'CreateSession').unpack()[0]; break
    except GLib.Error as e: last = e; time.sleep(.5)
else: raise last
do = lambda what, args=None: call(R, s, R + '.Session', what, args)
do('Start'); print('ready', flush=True)
for line in sys.stdin:
    a = line.split()
    try:
        if a[0] == 'key': do('NotifyKeyboardKeycode', GLib.Variant('(ub)', (int(a[1]), a[2] == '1')))
        elif a[0] == 'move': do('NotifyPointerMotionRelative', GLib.Variant('(dd)', (float(a[1]), float(a[2]))))
        elif a[0] == 'button': do('NotifyPointerButton', GLib.Variant('(ib)', (int(a[1]), a[2] == '1')))
        elif a[0] == 'shot': call('org.gnome.Shell.Screenshot', '/org/gnome/Shell/Screenshot', 'org.gnome.Shell.Screenshot', 'Screenshot', GLib.Variant('(bbs)', (True, False, a[1])))
        print('ok', flush=True)
    except GLib.Error as e: print('no ' + str(e), flush=True)
