using System;
using System.IO;
using System.Linq;
using System.IO.Pipes;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using Avalonia.Threading;

namespace GameChat
{
    public class App : Application
    {
        public static string Data; public static bool Own;   // a settings folder of its own, with everything inside it
        MainWindow main; Overlay overlay; ITransport service; TrayIcon tray; Config cfg; ThemeStore themes; IPlatform platform; PlaceWindow placing; Gallery gallery; GalleryWindow browsing;

        public override void Initialize() { RequestedThemeVariant = ThemeVariant.Dark; Styles.Add(new SimpleTheme()); var menus = new Uri("avares://GameChat/Menus.axaml"); Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(menus) { Source = menus }); }

        // Timpa used to be called Game chat, and then Sidequip. Whoever has a folder from then keeps using it.
        public static string Kept(string folder, string before) { var old = Path.Combine(folder, before); if (Directory.Exists(old)) return old; var later = Path.Combine(folder, "Sidequip"); return Directory.Exists(later) ? later : Path.Combine(folder, "Timpa"); }

        public static IPlatform MakePlatform()
        {
            if (OperatingSystem.IsWindows()) return new Windows.WindowsPlatform();
            if (OperatingSystem.IsLinux()) return new Linux.X11Platform();
            if (OperatingSystem.IsMacOS()) return new Mac.MacPlatform();
            throw new PlatformNotSupportedException("Timpa doesn't run on this system yet.");
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var life = ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
            if (life != null)
            {
                life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var platform = MakePlatform(); ChatView.Still = platform.ReducedMotion;
                Directory.CreateDirectory(Data);
                var ini = Path.Combine(Data, "chat.ini"); string trouble = null; Config cfg;
                try { cfg = Config.Load(ini); } catch (Exception e)
                {
                    cfg = new Config(); trouble = "Your settings file has a mistake, so the defaults are in use. " + e.Message;
                    try { File.Copy(ini, ini + ".old", true); trouble += " Your own version is kept as chat.ini.old."; } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { }
                }
                var themes = new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes"), Path.Combine(Data, "themes"));
                var matrix = cfg.Local ? null : new Matrix(platform.Secrets(Data), url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }));
                var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                try { gallery = new Gallery(Own || pictures == "" ? Path.Combine(Data, "gallery") : Kept(pictures, "Game chat")); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { gallery = new Gallery(Path.Combine(Data, "gallery")); trouble = "Your gallery folder can't be opened right now, so new things are kept in " + gallery.Folder + ". " + e.Message; }
                main = new MainWindow(cfg, matrix, ini, themes, platform);
                // A full disk or a locked file is worth a message, not the end of the chat.
                Dispatcher.UIThread.UnhandledException += (o, e) => { if (e.Exception is IOException || e.Exception is UnauthorizedAccessException) { e.Handled = true; main.Tell("Something couldn't be saved: " + e.Exception.Message); } };
                service = matrix == null ? (ITransport)new LocalEcho() : matrix; var pins = new PinStore(Path.Combine(Data, "pins")); Bring(cfg, pins, ini, trouble == null); overlay = new Overlay(cfg, service, themes, platform, pins, gallery);
                main.OnlyIn = g => pins.For(g).Count(p => p.Kind != "plan" && !pins.For("").Any(o => PinStore.Same(o, p))); main.Lay = (g, how) => { if (placing != null) return; if (how == "own") Layouts.Own(cfg, pins, g); else if (how == "everywhere") Layouts.Everywhere(cfg, pins, g); else Layouts.Shared(cfg, pins, g); };
                main.Made += overlay.Mine; overlay.Problem += main.Tell; overlay.GameSeen += main.SawGame; overlay.SettingsChanged += main.Edited; main.GalleryAsked += OpenGallery; main.Recent = () => overlay.Recent; main.PauseAsked += Pause;
                main.Changed += overlay.Apply; main.QuitAsked += () => { overlay.EndPlay(); if (browsing != null) browsing.Close(); if (tray != null) tray.IsVisible = false; life.Shutdown(); };
                main.PlaceAsked += PlaceFor; overlay.PlaceAsked += g => PlaceOn(g.Name, g.Screen, true, () => platform.Focus(g.Handle), g.Handle);
                this.cfg = cfg; this.themes = themes; this.platform = platform;
                AddTray();
                if (Updates.Possible) { var updates = new Updates(cfg); main.Use(updates); updates.Changed += () => TellTray("Timpa " + updates.Found.Version + " is ready"); updates.Begin(); }
                if (matrix != null) matrix.Resume();
                trouble = trouble ?? platform.Warning; if (trouble != null) main.Tell(trouble);
                main.Open();
                Program.ShowAsked += () => Dispatcher.UIThread.Post(main.Open); Program.EndAsked += () => Dispatcher.UIThread.Post(main.Quit);
            }
            base.OnFrameworkInitializationCompleted();
        }

        // Settings of an older version are kept next to the new ones.
        static void Bring(Config cfg, PinStore pins, string ini, bool save)
        {
            if (!cfg.Layouts) foreach (var f in new[] { ini, Path.Combine(Data, "pins", "pins.json") }) if (File.Exists(f) && !File.Exists(f + ".before-layouts")) File.Copy(f, f + ".before-layouts");
            if (Layouts.Bring(cfg, pins) && save) cfg.Save(ini);
        }

        // From settings: over the game itself when it is running, otherwise over whatever is on the screen.
        async void PlaceFor(string game)
        {
            var area = main.ScreenArea; bool running = false; main.Hide();
            if (game != "" && platform.Bring(game))
            {
                await System.Threading.Tasks.Task.Delay(500);   // time to restore itself
                var g = platform.Front(); running = string.Equals(g.Name, game, StringComparison.OrdinalIgnoreCase); if (running) area = g.Screen;
            }
            if (area == null) { main.Open(); return; }
            PlaceOn(game, area.Value, running, main.Open);
        }

        void PlaceOn(string game, PixelRect area, bool running, Action back, IntPtr handle = default(IntPtr))
        {
            if (placing != null) { placing.Activate(); return; }
            overlay.Pause(true);
            placing = new PlaceWindow(cfg, game, themes.Get(cfg.ThemeFor(game)), area, running, platform, overlay.Arrange(game, area, handle), saved =>
            {
                bool left = placing != null && placing.Left; placing = null; overlay.Arranged(saved); if (saved) { if (game != "") main.SawGame(game); main.Placed(); }
                if (!left) back(); overlay.Pause(false);   // whoever went to another program stays there
            });
        }

        void OpenGallery()
        {
            if (browsing != null) { if (browsing.WindowState == WindowState.Minimized) browsing.WindowState = WindowState.Normal; browsing.Activate(); return; }
            browsing = new GalleryWindow(gallery, themes.Get(cfg.Theme), platform.Recycle); browsing.View.Share = es => GalleryView.ShareWith(service, gallery, es); browsing.Closed += delegate { browsing = null; }; overlay.Mine(browsing); browsing.Show();
        }

        void Pause(bool on) { overlay.Stop(on); main.Paused(on); if (pause != null) { pause.Header = on ? "Start again" : "Pause"; pause.Icon = Picture(on ? "play" : "pause"); } if (tray != null) tray.ToolTipText = on ? "Timpa, paused" : "Timpa"; }
        NativeMenuItem pause;

        // Only Windows shows our own menu. The others draw it themselves, in colors these might not show on.
        static Bitmap Picture(string icon)
        {
            if (!OperatingSystem.IsWindows()) return null; if (icon == "") return MainWindow.DrawMark(32, false);
            var i = Style.Icon(icon, ChatView.Paint(Style.Faint), icon == "window" || icon == "gallery" ? 32 : 25); i.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center; i.StrokeThickness = 3.2; var on = new Border { Width = 32, Height = 32, Child = i };
            on.Measure(new Size(32, 32)); on.Arrange(new Rect(0, 0, 32, 32)); var b = new RenderTargetBitmap(new PixelSize(32, 32)); b.Render(on); return b;
        }

        public static NativeMenu TrayMenu(Action open, Action pictures, Action pausing, Action quit, out NativeMenuItem pause)
        {
            var menu = new NativeMenu(); Func<string, string, Action, NativeMenuItem> add = (icon, words, act) => { var i = new NativeMenuItem(words) { Icon = Picture(icon) }; i.Click += delegate { act(); }; menu.Add(i); return i; };
            add("", "Open Timpa", open); add("gallery", "Gallery", pictures); pause = add("pause", "Pause", pausing); menu.Add(new NativeMenuItemSeparator()); add("close", "Quit", quit); return menu;
        }

        // Only opens the window: nobody should lose the chat to a wrong click in the middle of a game.
        NativeMenuItem fresh;
        void TellTray(string words) { if (fresh != null) return; fresh = new NativeMenuItem(words) { Icon = Picture("") }; fresh.Click += delegate { main.Open(); }; tray.Menu.Items.Insert(0, fresh); tray.Menu.Items.Insert(1, new NativeMenuItemSeparator()); }

        void AddTray()
        {
            var menu = TrayMenu(main.Open, OpenGallery, () => Pause(!overlay.Stopped), main.Quit, out pause);
            tray = new TrayIcon { Icon = MainWindow.DrawIcon(), ToolTipText = "Timpa", Menu = menu };
            tray.Clicked += delegate { main.Open(); };
            TrayIcon.SetIcons(this, new TrayIcons { tray });
        }
    }

    static class Program
    {
        public static event Action ShowAsked, EndAsked;
        static readonly string build = typeof(Program).Module.ModuleVersionId.ToString();   // another one for every version

        // Tells the running one which version is here. True when there is one.
        static bool Knock(string id, int ms)
        {
            try { using (var p = new NamedPipeClientStream(".", id, PipeDirection.Out, PipeOptions.CurrentUserOnly)) { p.Connect(ms); try { p.Write(System.Text.Encoding.UTF8.GetBytes(build)); } catch (IOException) { } return true; } } catch (Exception e) when (e is TimeoutException || e is IOException || e is UnauthorizedAccessException) { return false; }
        }
        // True when another version wants to take over.
        static bool Asked(Stream p)
        {
            var b = new byte[36]; var read = System.Threading.Tasks.Task.Run(() => { try { return p.ReadAtLeast(b, b.Length, false); } catch (Exception) { return 0; } });
            return read.Wait(1000) && read.Result == b.Length && System.Text.Encoding.UTF8.GetString(b) != build;
        }

        // Usage: Timpa [--data folder]
        [STAThread]
        static int Main(string[] args)
        {
            int i = Array.IndexOf(args, "--data");
            App.Data = Path.GetFullPath(i >= 0 && i + 1 < args.Length ? args[i + 1] : App.Kept(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameChat"));
            App.Own = i >= 0;
            // One copy per settings folder. Starting it again brings up the running one's window, unless that is another version: then this one takes its place.
            var id = "GameChat." + Environment.UserName + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(App.Data.ToLowerInvariant()))).Substring(0, 16);
            bool first;
            using (var only = new Mutex(true, (OperatingSystem.IsWindows() ? "" : "Global\\" /* otherwise every terminal has its own */) + id, out first))
            {
                // The first versions can't be found by the mutex from another terminal, only by their pipe.
                bool other = Knock(id, first ? 300 : 3000);
                if (!first) { try { first = other && only.WaitOne(5000); } catch (AbandonedMutexException) { first = true; } if (!first) return 0; } else if (other) return 0;
                Updater.Tidy(AppContext.BaseDirectory, Updates.Program);
                new Thread(() => { while (true) try { using (var p = new NamedPipeServerStream(id, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly)) { p.WaitForConnection(); var h = Asked(p) ? EndAsked : ShowAsked; if (h != null) h(); } } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Thread.Sleep(5000); } }) { IsBackground = true }.Start();
                return AppBuilder.Configure<App>().UsePlatformDetect().With(new MacOSPlatformOptions { ShowInDock = false } /* only then can windows be above a fullscreen game */).StartWithClassicDesktopLifetime(new string[0]);
            }
        }
    }
}
