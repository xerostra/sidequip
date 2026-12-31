# Sidequip

Text chat with your friends on top of any game. Press a key, type, send, and you're back in the game.

- Works over games that have no chat of their own. Nothing is changed in the game.
- Chat rooms run on [Matrix](https://matrix.org), so everyone needs a free Matrix account. Playing alone works without one.
- Snip a piece of the screen for your friends, keep pictures in a gallery, and pin counters, timers and notes.
- Looks are plain `.theme` files anyone can make.

| System | State |
| --- | --- |
| Windows | Works |
| Linux (X11) | Passes its checks on test screens, not yet tried on a real desktop |
| macOS | First version, being checked |

Building needs the .NET 10 SDK: `publish.ps1` makes the app, `check.ps1`, `check-linux.ps1` and `check-mac.sh` run the checks.
