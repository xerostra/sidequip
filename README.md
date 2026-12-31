# Sidequip

Text chat with your friends on top of any game. Press a key, type, send, and you're back in the game.

- Works over any game or program, in a window or fullscreen. Nothing is changed in the game.
- Chat rooms run on [Matrix](https://matrix.org), so everyone needs a free Matrix account. Playing alone works without one.
- Snip a piece of the screen for your friends, keep pictures in a gallery, and play the videos and voice messages they send.
- Put counters, timers, notes, volume sliders and the song that's playing on your own screen. With the chat open, F2 is where you add and place them.
- Looks are plain `.theme` files anyone can make.

Get it from [Releases](https://github.com/xerostra/sidequip/releases).

| System | State |
| --- | --- |
| Windows | Works |
| Linux | Passes its checks on test screens, not yet tried on a real desktop. On Wayland it needs a game that runs through XWayland, as most Proton games do |
| macOS | Experimental: its parts pass a check on a real Mac, the whole app has not been tried |

Building needs the .NET 10 SDK: `publish.ps1` makes the app, `check.ps1`, `check-linux.ps1` and `check-mac.sh` run the checks.

Licensed under [MIT](LICENSE).
