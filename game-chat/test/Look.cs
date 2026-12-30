// Draws the real interface into PNG files without opening a window. Usage: Look.exe <folder>
using System; using System.IO; using System.Windows; using System.Windows.Controls; using System.Windows.Media; using System.Windows.Media.Imaging;
static class Look {
  static string dir;
  static void Shot(FrameworkElement e, int w, int h, string name) { e.Measure(new Size(w, h)); e.Arrange(new Rect(0, 0, w, h)); e.UpdateLayout(); e.Dispatcher.Invoke(new Action(() => { }), System.Windows.Threading.DispatcherPriority.Loaded);
    var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(e); var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(dir, name + ".png"))) p.Save(f); Console.WriteLine("drew " + name); }
  static void Only(MainWindow m, string panel) { foreach (var n in new[] { "SignedOut", "Waiting", "NoRoom", "InRoom" }) ((UIElement)m.Root.FindName(n)).Visibility = n == panel ? Visibility.Visible : Visibility.Collapsed; ((UIElement)m.Root.FindName("SignOut")).Visibility = panel == "NoRoom" || panel == "InRoom" ? Visibility.Visible : Visibility.Collapsed; }
  static ChatView Chat() { var v = new ChatView { TextSize = 18 }; v.Add("Rin", "earlier message from history", true, false); v.Add("Rin", "who's up for one more race?", false, false); v.Add("Hosty", "I am, but let me finish this delivery run first because it pays double and I really need the new tires", false, true); v.Add("Mika", "ok", false, false); v.Add(null, "Not sent (can't reach the server): brb", false, false); return v; }
  static Grid Scene(ChatView v) { var g = new Grid { Background = new LinearGradientBrush(Color.FromRgb(250, 246, 230), Color.FromRgb(60, 90, 80), 0) }; v.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(v); return g; }
  [STAThread] static void Main(string[] a) {
    dir = a[0]; Directory.CreateDirectory(dir);
    var playing = Chat(); playing.SetOpen(false); Shot(Scene(playing), 640, 380, "chat-playing");
    var empty = Chat(); empty.Hint = "Message Car club"; empty.SetOpen(true); Shot(Scene(empty), 640, 380, "chat-open");
    var typing = Chat(); typing.SetOpen(true); typing.Input.Text = "on my way"; var s = Scene(typing); Shot(s, 640, 380, "chat-typing"); typing.Input.Select(9, 0); typing.ShowOwnCaret = true; Shot(s, 640, 380, "chat-typing");
    var store = new ThemeStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "themes")); var wall = new Grid { Background = new LinearGradientBrush(Color.FromRgb(250, 246, 230), Color.FromRgb(60, 90, 80), 0) }; wall.ColumnDefinitions.Add(new ColumnDefinition()); wall.ColumnDefinitions.Add(new ColumnDefinition()); int row = 0;
    foreach (var t in store.All) { wall.RowDefinitions.Add(new RowDefinition()); for (int i = 0; i < 2; i++) { var v = Chat(); v.TextSize = 15; v.Theme = t; v.Hint = "Message Car club"; v.SetOpen(i == 1); v.HorizontalAlignment = HorizontalAlignment.Center; v.VerticalAlignment = VerticalAlignment.Center; Grid.SetRow(v, row); Grid.SetColumn(v, i); wall.Children.Add(v); } row++; }
    Shot(wall, 960, row * 300, "themes");
    var cfg = new Config(); cfg.PerGame["SomeShooter"] = true; var m = new MainWindow(cfg, new Matrix(Path.Combine(dir, "none.dat"), delegate { }), Path.Combine(dir, "x.ini"), store);
    Shot(m.Root, 924, 721, "window-signin");
    Only(m, "NoRoom"); m.Tell("That is not a room invite link."); Shot(m.Root, 924, 721, "window-join");
    m.Tell(""); m.SawGame("NeedForSpeedHeat"); Only(m, "InRoom"); ((TextBlock)m.Root.FindName("RoomName")).Text = "Car club"; ((TextBlock)m.Root.FindName("RoomStatus")).Text = "Connected as @someone:matrix.org"; ((CheckBox)m.Root.FindName("LetIn")).IsChecked = true; Shot(m.Root, 924, 900, "window-room");
    Shot(m.Root, 844, 441, "window-small");
  }
}
