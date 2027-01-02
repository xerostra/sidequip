# Timpa

Chat with your friends on top of whatever is on your screen: a game, a movie, your browser. Press a key, type, send, and carry on.

- Works over any program, in a window or fullscreen. You choose where it shows, and you can pause it. Nothing is changed in the program itself.
- Chat rooms run on [Matrix](https://matrix.org), so everyone needs a free Matrix account. Playing alone works without one.
- Snip a piece of the screen for your friends, keep pictures in a gallery, and play the videos and voice messages they send.
- Put counters, timers, notes, volume sliders, the song that's playing, shapes and pictures on your own screen, at any size, with or without a background, on their own or grouped, or put your own widget together from text, numbers, bars and buttons. With the chat open, F2 is where you add and place them. One layout is shared by every program, and a program can have its own when you ask for it.
- Looks are plain `.theme` files anyone can make. In Timpa, *Look* has a button that starts one for you, or learn from [the template](themes/template/My%20theme.theme).

Get it from [Releases](https://github.com/xerostra/project-timpa/releases). Until version 0.2.0 is out, it is still called Sidequip there, and that version cannot update itself yet.

Timpa tells you when there is a new version and updates itself when you click *Update*. On a Mac it opens the download page instead. To find out, it asks GitHub each time it starts, which you can switch off under Chat. It only installs files signed with the project's own key.

| System | State |
| --- | --- |
| Windows | Works |
| Linux | Passes its checks on test screens, not yet tried on a real desktop. On Wayland it needs a game that runs through XWayland, as most Proton games do |
| macOS | Experimental: its parts pass a check on a real Mac, the whole app has not been tried |

Building needs the .NET 10 SDK: `publish.ps1` makes the app, `check.ps1`, `check-linux.ps1` and `check-mac.sh` run the checks. `check-update.ps1` lets one built version update itself to another, and `release.ps1` makes and signs the files of a release.

Licensed under [MIT](LICENSE).
