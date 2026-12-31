# A pretend music player for the Linux checks. It only lives on a private bus, so no real player is touched.
from gi.repository import Gio, GLib
state = ['Playing']
xml = '<node><interface name="org.mpris.MediaPlayer2.Player"><method name="PlayPause"/><method name="Next"/><property name="PlaybackStatus" type="s" access="read"/><property name="Metadata" type="a{sv}" access="read"/><property name="Position" type="x" access="read"/><property name="CanGoNext" type="b" access="read"/></interface></node>'
def call(c, sender, path, iface, method, args, inv):
    if method == 'PlayPause': state[0] = 'Paused' if state[0] == 'Playing' else 'Playing'
    inv.return_value(None)
def get(c, sender, path, iface, name):
    if name == 'Metadata': return GLib.Variant('a{sv}', {'xesam:title': GLib.Variant('s', 'Night Drive'), 'xesam:artist': GLib.Variant('as', ['Rin', 'Mika']), 'mpris:length': GLib.Variant('x', 214000000)})
    if name == 'Position': return GLib.Variant('x', 83500000)
    return GLib.Variant('b', False) if name == 'CanGoNext' else GLib.Variant('s', state[0])
def ready(c, name): c.register_object('/org/mpris/MediaPlayer2', Gio.DBusNodeInfo.new_for_xml(xml).interfaces[0], call, get, None)
Gio.bus_own_name(Gio.BusType.SESSION, 'org.mpris.MediaPlayer2.spotify', 0, ready, None, None)
GLib.MainLoop().run()
