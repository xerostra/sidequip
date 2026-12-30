// Two real clients talk through a pretend Matrix server on this PC. No window, no internet.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using GameChat;
using Json = System.Collections.Generic.Dictionary<string, object>;
class FakeServer {
  public string Url; public volatile bool Down; public volatile int Limit; public int Sends, Limited; public string LoggedOut, Created;
  public HashSet<string> Tokens = new HashSet<string>(), Members = new HashSet<string>(), Encrypted = new HashSet<string>(), Left = new HashSet<string>();
  readonly List<Json> events = new List<Json>(); readonly HashSet<string> txns = new HashSet<string>(); readonly HttpListener l = new HttpListener(); public const string Room = "!abc/1:localhost"; string rule = "public"; int logins;
  public FakeServer() { var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); int p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); Url = "http://localhost:" + p; l.Prefixes.Add(Url + "/"); l.Start();
    new Thread(() => { while (true) { var c = l.GetContext(); new Thread(() => { try { Serve(c); } catch (Exception e) { Console.WriteLine("server: " + e.Message); try { c.Response.Abort(); } catch { } } }) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start(); }
  public void Add(string sender, string type, object content, string state, string txn) { var e = new Json { { "type", type }, { "sender", sender }, { "content", content }, { "unsigned", txn == null ? new Json() : new Json { { "transaction_id", txn } } } }; if (state != null) e["state_key"] = state; lock (events) { e["event_id"] = txn == null ? "$e" + events.Count : "$" + txn.Split('|')[1]; events.Add(e); } }
  static void Reply(HttpListenerContext c, int s, object o) { var b = Encoding.UTF8.GetBytes(MiniJson.Write(o)); c.Response.StatusCode = s; c.Response.ContentType = "application/json"; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); }
  static void Bytes(HttpListenerContext c, string s) { var b = Encoding.UTF8.GetBytes(s); c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); }
  Json pinned, levels = new Json { { "users_default", 0 }, { "users", new Json { { "@host:localhost", 100 } } }, { "events", new Json { { "m.room.name", 50 } } } };
  public Json Levels { get { return levels; } }
  static object Err(string code) { return new Json { { "errcode", code }, { "error", code } }; }
  void Serve(HttpListenerContext c) {
    var raw = c.Request.RawUrl; var path = raw.Split('?')[0]; var q = c.Request.QueryString; var m = c.Request.HttpMethod; var body = MiniJson.Read(new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd());
    if (Down) { Reply(c, 502, "down"); return; }
    if (path == "/.well-known/matrix/client") { Reply(c, 200, new Json { { "m.homeserver", new Json { { "base_url", Url + "/" } } } }); return; }
    if (path.Contains("/media/")) { if (path.EndsWith("/moved")) { c.Response.Redirect(Url + "/media/elsewhere"); c.Response.Close(); return; }
      if (path == "/media/elsewhere") { Bytes(c, c.Request.Headers["Authorization"] == null ? "moved" : "LEAKED"); return; }
      bool login = (c.Request.Headers["Authorization"] ?? "").StartsWith("Bearer SECRET-"), v1 = path.StartsWith("/_matrix/client/v1/media/thumbnail/localhost/"), v3 = path.StartsWith("/_matrix/media/v3/thumbnail/localhost/"), full = path.StartsWith("/_matrix/client/v1/media/download/localhost/");
      if (login && (v1 && path.EndsWith("/new") || v3 && path.EndsWith("/old") || full && path.EndsWith("/vector"))) Bytes(c, path.Split('/').Last()); else if (path.EndsWith("/huge")) { try { c.Response.OutputStream.Write(new byte[11 * 1024 * 1024], 0, 11 * 1024 * 1024); c.Response.Close(); } catch (HttpListenerException) { } } else Reply(c, 404, Err("M_UNRECOGNIZED")); return; }
    path = path.Substring("/_matrix/client/v3".Length);
    if (path == "/login" && m == "GET") { Reply(c, 200, new Json { { "flows", new[] { new Json { { "type", "m.login.sso" } } } } }); return; }
    if (path == "/login/sso/redirect") { c.Response.Redirect(q["redirectUrl"] + "?loginToken=one%2Btime"); c.Response.Close(); return; }
    if (path == "/login") { if ((string)body["token"] != "one+time") { Reply(c, 403, Err("M_FORBIDDEN")); return; } var u = ++logins == 1 ? "@host:localhost" : "@friend" + logins + ":localhost"; lock (Tokens) Tokens.Add("SECRET-" + u); Reply(c, 200, new Json { { "user_id", u }, { "access_token", "SECRET-" + u } }); return; }
    var token = (c.Request.Headers["Authorization"] ?? "").Replace("Bearer ", ""); lock (Tokens) if (!Tokens.Contains(token)) { Reply(c, 401, Err("M_UNKNOWN_TOKEN")); return; }
    var me = token.Substring(7); var rp = "/rooms/" + Uri.EscapeDataString(Room);
    if (path == "/createRoom") { Created = MiniJson.Write(body); Members.Add(me); Add(me, "m.room.name", new Json { { "name", body["name"] } }, "", null); Add(me, "m.room.join_rules", new Json { { "join_rule", "public" } }, "", null); Add(me, "m.room.member", new Json { { "displayname", "Hosty" } }, me, null); Reply(c, 200, new Json { { "room_id", Room } }); return; }
    if (path.StartsWith("/join/")) { var id = Uri.UnescapeDataString(path.Substring(6)); if (rule != "public") { Reply(c, 403, Err("M_FORBIDDEN")); return; } if (id == Room) { Members.Add(me); Add(me, "m.room.member", new Json { { "displayname", "Pal\u202E\n" } }, me, null); } Reply(c, 200, new Json { { "room_id", id } }); return; }
    if (path.EndsWith("/state/m.room.encryption")) { bool enc = Encrypted.Contains(Uri.UnescapeDataString(path.Split('/')[2])); Reply(c, enc ? 200 : 404, enc ? new Json() : Err("M_NOT_FOUND")); return; }
    if (path.EndsWith("/leave")) { lock (Left) Left.Add(me + " " + Uri.UnescapeDataString(path.Split('/')[2])); Members.Remove(me); Reply(c, 200, new Json()); return; }
    if (path == rp + "/state/m.room.join_rules") { rule = (string)body["join_rule"]; Add(me, "m.room.join_rules", body, "", null); Reply(c, 200, new Json()); return; }
    if (path == rp + "/state/m.room.power_levels") { if (m == "PUT") { levels = body; Add(me, "m.room.power_levels", body, "", null); } Reply(c, 200, levels); return; }
    if (path == rp + "/state/m.room.pinned_events") { if (m == "GET") { Reply(c, pinned == null ? 404 : 200, pinned ?? Err("M_NOT_FOUND")); return; } var ev = (Json)levels["events"]; if (me != "@host:localhost" && !(ev.ContainsKey("m.room.pinned_events") && (int)ev["m.room.pinned_events"] == 0)) { Reply(c, 403, Err("M_FORBIDDEN")); return; } pinned = body; Add(me, "m.room.pinned_events", body, "", null); Reply(c, 200, new Json()); return; }
    if (path.StartsWith(rp + "/event/")) { var id = Uri.UnescapeDataString(path.Split('/').Last()); Json found; lock (events) found = events.FirstOrDefault(x => (string)x["event_id"] == id); Reply(c, found == null ? 404 : 200, found ?? Err("M_NOT_FOUND")); return; }
    if (path.StartsWith(rp + "/send/m.room.message/")) { if (Limit > 0) { Limit--; Limited++; Reply(c, 429, new Json { { "errcode", "M_LIMIT_EXCEEDED" }, { "error", "slow" }, { "retry_after_ms", 200 } }); return; } var txn = path.Split('/').Last(); bool fresh; lock (txns) fresh = txns.Add(txn); if (fresh) { Interlocked.Increment(ref Sends); Add(me, "m.room.message", body, null, me + "|" + txn); } Reply(c, 200, new Json { { "event_id", "$" + txn } }); return; }
    if (path == "/logout") { LoggedOut = me; lock (Tokens) Tokens.Remove(token); Reply(c, 200, new Json()); return; }
    if (path == "/sync") { int since = q["since"] == null ? 0 : int.Parse(q["since"]); var end = DateTime.UtcNow.AddMilliseconds(Math.Min(1500, int.Parse(q["timeout"])));
      while (DateTime.UtcNow < end && Members.Contains(me) && !Down) { lock (events) if (events.Count > since) break; Thread.Sleep(20); }
      if (!Members.Contains(me)) { Reply(c, 200, new Json { { "next_batch", "0" }, { "rooms", new Json { { "leave", new Json { { Room, new Json() } } } } } }); return; }
      Json[] fresh; int n; lock (events) { n = events.Count; fresh = events.Skip(since).ToArray(); }
      var mine = fresh.Select(e => { var k = new Json(e); var t = ((Json)e["unsigned"]).ContainsKey("transaction_id") ? (string)((Json)e["unsigned"])["transaction_id"] : null; k["unsigned"] = t != null && t.StartsWith(me + "|") ? new Json { { "transaction_id", t.Split('|')[1] } } : new Json(); return k; }).ToArray();
      Reply(c, 200, new Json { { "next_batch", n.ToString() }, { "rooms", new Json { { "join", new Json { { Room, new Json { { "timeline", new Json { { "events", mine } } } } } } } } } }); return; }
    Console.WriteLine("server: unexpected " + m + " " + raw); Reply(c, 404, Err("M_UNRECOGNIZED"));
  }
}
class Memory : ISecretStore { public string Value; public string Load() { return Value; } public void Save(string s) { Value = s; } }
static class Program {
  static int fails; static void Check(string n, bool ok, string got) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + (ok ? "" : "   got: " + got)); if (!ok) fails++; }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(8); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(20); } return f(); }
  static List<string> Listen(Matrix m) { var l = new List<string>(); m.Received += x => { lock (l) l.Add((x.Old ? "old " : "") + (x.Name ?? "(notice)") + ": " + x.Text + (x.Picture == null ? "" : "<" + x.Picture.Name + " " + x.Picture.W + "x" + x.Picture.H + ">")); lock (seen) seen.Add(x); }; return l; }
  static readonly List<Message> seen = new List<Message>(); static Message Find(Func<Message, bool> f) { lock (seen) return seen.LastOrDefault(f); }
  static bool Has(List<string> l, string s) { lock (l) return l.Any(x => x.Contains(s)); } static string All(List<string> l) { lock (l) return string.Join(" | ", l); } static int Count(List<string> l, string s) { lock (l) return l.Count(x => x.Contains(s)); }
  static Json levels(FakeServer s) { return s.Levels; }
  static string Throws(Action a) { try { a(); return null; } catch (Exception e) { return Matrix.Friendly(e); } }
  static void Data() {
    var dir = Path.Combine(Path.GetTempPath(), "gamechat-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); try {
      var q = Path.Combine(dir, "chat.ini"); var w = new Config { Key = "F8", Everywhere = new Spot { TextSize = 22, X = 0.25, Y = 1 }, FadeSeconds = 12, OnlyFullscreen = false, Block = true, Theme = "Radio" }; w.PerGame["My Game"] = false; w.GameTheme["Other"] = "Tavern"; w.GameSpot["My Game"] = new Spot { X = 1, Y = 0, Width = 0.3, Height = 0.4, TextSize = 14 }; w.Save(q); w.Save(q); var r = Config.Load(q);
      Check("settings survive saving", r.Key == "F8" && r.Everywhere.TextSize == 22 && r.Everywhere.X == 0.25 && r.Everywhere.Y == 1 && r.FadeSeconds == 12 && !r.OnlyFullscreen && r.Block && !r.FullBlock("my game") && r.FullBlock("x") && r.ThemeFor("x") == "Radio" && r.ThemeFor("other") == "Tavern", "");
      var o = r.SpotFor("my game"); Check("position and size are kept per game", o.X == 1 && o.Y == 0 && o.Width == 0.3 && o.Height == 0.4 && o.TextSize == 14 && r.SpotFor("x") == r.Everywhere, "");
      var sp = new Spot(); var b0 = sp.On(1920, 1080); sp.Resize(b0, -1, -1, 9000, 9000, 1920, 1080); var b1 = sp.On(1920, 1080); Check("resizing stops at the smallest size and keeps the far corner", Math.Abs(b1.W - sp.MinWidth) < .01 && Math.Abs(b1.H - sp.MinHeight) < .01 && Math.Abs(b1.X + b1.W - b0.X - b0.W) < .01 && Math.Abs(b1.Y + b1.H - b0.Y - b0.H) < .01, b1.X + "," + b1.W);
      sp.Resize(b1, 1, 1, 9000, 9000, 1920, 1080); b1 = sp.On(1920, 1080); Check("resizing stops at the screen edge", Math.Abs(b1.X + b1.W - 1904) < .01 && Math.Abs(b1.Y + b1.H - 1064) < .01, "");
      Check("chat fits every screen", new[] { 640, 1280, 1920, 3840, 5120 }.All(sw => { double sh = sw * 9 / 16.0; var bx = o.On(sw, sh); return bx.X >= 15.9 && bx.Y >= 15.9 && bx.X + bx.W <= sw - 15.9 && bx.Y + bx.H <= sh - 15.9; }), "");
      File.WriteAllText(q, "key=`\n[Shooter.exe]\nmode=block\n"); r = Config.Load(q); Check("old settings files still load", r.Key == "Oem3" && r.FullBlock("shooter") && !r.FullBlock("x"), r.Key);
      File.WriteAllText(q, "mode=nope"); Check("bad mode is reported", Throws(() => Config.Load(q)) != null, "");
      var shipped = new ThemeStore(Path.Combine(AppContext.BaseDirectory, "themes")); Check("all shipped themes load", shipped.All.Count() == 5 && shipped.Problem == "", shipped.All.Count() + shipped.Problem);
      var tf = Path.Combine(dir, "Mine.theme"); File.WriteAllText(tf, "own=#112233\nfuture=thing"); var st = new ThemeStore(dir); Check("own theme loads, unknown settings ignored", st.Get("mine").Own == "#112233" && st.Problem == "", st.Problem);
      File.WriteAllText(tf, "own=oops!"); Check("broken edit explained, last good version kept", st.Refresh() && st.Problem.Contains("own must be a color") && st.Get("Mine").Own == "#112233" && !st.Refresh(), st.Problem);
      Check("themes can't load fonts from files or the internet", new[] { "file:///c:/x/#E", "http://e.com/#E", "avares://a/b#E", "./#E", "fonts:x#E" }.All(f => { File.WriteAllText(tf, "font=" + f); return Throws(() => Theme.Load(tf)) != null; }), "");
      Check("emoji search finds and ranks", Emoji.Search("fi", 5).First().Key.StartsWith("fi") && Emoji.Search("zzzz", 5).Count() == 0, "");
    } finally { Directory.Delete(dir, true); }
  }
  static int Main() { Console.OutputEncoding = Encoding.UTF8;
    var fa = new Memory(); var fb = new Memory(); int forged = 0;
    try {
      var s = new FakeServer(); var web = new System.Net.Http.HttpClient();
      Action<string> browser = url => new Thread(() => { var back = Uri.UnescapeDataString(url.Split(new[] { "redirectUrl=" }, StringSplitOptions.None)[1]); forged = (int)web.GetAsync(new Uri(new Uri(back), "/guess?loginToken=evil")).Result.StatusCode; web.GetAsync(url).Wait(); }) { IsBackground = true }.Start();
      var a = new Matrix(fa, browser); var la = Listen(a); var b = new Matrix(fb, browser); var lb = Listen(b);
      a.Send("x"); Check("sending while signed out explains itself", Has(la, "sign in"), All(la));
      Check("plain http servers are refused", Throws(() => a.SignIn("http://example.com", CancellationToken.None)) == "That is not a valid server address.", "");
      a.SignIn(s.Url, CancellationToken.None); b.SignIn(s.Url, CancellationToken.None);
      Check("browser sign-in works, forged login ignored", a.User == "@host:localhost" && b.SignedIn && forged == 404, a.User + " " + forged);
      Check("login is handed to the secret store", fa.Value.Contains("SECRET-@host"), fa.Value);
      a.CreateRoom("Car club"); Check("room is unlisted, link-joinable, unencrypted", s.Created.Contains("\"visibility\":\"private\"") && s.Created.Contains("public_chat") && !s.Created.Contains("initial_state"), s.Created);
      Check("connects and shows room name", Until(() => a.Status == "Connected to Car club") && a.RoomOpen, a.Status);
      a.Send("before you joined"); Until(() => s.Sends == 1);
      b.JoinRoom(a.InviteLink()); Check("friend joins by link and gets history quietly", Until(() => Has(lb, "old Hosty: before you joined")), All(lb));
      b.Send("hello \"host\" \u00e9\u4f60"); Check("message arrives, odd characters cleaned from names", Until(() => Has(la, "Pal: hello \"host\" \u00e9\u4f60")), All(la));
      Thread.Sleep(300); Check("own message shown once", Count(lb, "hello \"host\"") == 1, All(lb));
      b.Send("nice :fire: at 12:30:45 :nosuch:"); Check("shortcodes become emoji, times and unknown names stay", Until(() => Has(la, "Pal: nice \U0001F525 at 12:30:45 :nosuch:")), All(la));
      s.Limit = 2; a.Send("one"); a.Send("two"); Check("rate limit: retried, in order", Until(() => Has(lb, "Hosty: two")) && s.Limited == 2 && All(lb).IndexOf("Hosty: one") < All(lb).IndexOf("Hosty: two") && Has(lb, "Hosty: one"), All(lb));
      s.Down = true; a.Send("during outage"); Check("outage is noticed", Until(() => b.Status.StartsWith("Reconnecting")), b.Status); s.Down = false; Check("recovers and delivers", Until(() => Has(lb, "Hosty: during outage")), All(lb)); Thread.Sleep(300); Check("no duplicates after recovery", Count(lb, "during outage") == 1, All(lb));
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.text" }, { "body", "> <@x:y> quoted\n\nreply text" }, { "m.relates_to", new Json { { "m.in_reply_to", new Json { { "event_id", "$1" } } } } } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.text" }, { "body", "* edited" }, { "m.relates_to", new Json { { "rel_type", "m.replace" } } } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", 5 }, { "body", new object[0] } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.image" }, { "body", "car.png" } }, null, null);
      Check("replies, edits, images and malformed messages", Until(() => Has(lb, "[image] car.png")) && Has(lb, "Hosty: reply text") && !Has(lb, "edited") && !Has(lb, "quoted"), All(lb));
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.image" }, { "body", "look at this" }, { "filename", "map.png" }, { "url", "mxc://localhost/new" }, { "info", new Json { { "w", 1920 }, { "h", 1080 } } } }, null, null);
      Check("pictures arrive with name, size and caption", Until(() => Has(lb, "Hosty: look at this<map.png 1920x1080>")), All(lb));
      Func<string, string> load = u => { try { return Encoding.UTF8.GetString(b.Fetch(new Picture { Url = u })); } catch (Exception e) { return "ERR " + e.Message; } };
      Check("pictures load from new and old servers, and unshrinkable ones", load("mxc://localhost/new") == "new" && load("mxc://localhost/old") == "old" && load("mxc://localhost/vector") == "vector", load("mxc://localhost/new") + load("mxc://localhost/old") + load("mxc://localhost/vector"));
      Check("a moved picture is followed without sending the login", load("mxc://localhost/moved") == "moved", load("mxc://localhost/moved"));
      Check("missing, huge and odd picture addresses are refused", new[] { "mxc://localhost/none", "mxc://localhost/huge", "https://evil.example/x.png", "mxc://localhost/../x", null }.All(u => load(u).StartsWith("ERR")), load("mxc://localhost/huge"));
      Message[] pa = null, pb = null; a.Pinned += x => pa = x; b.Pinned += x => pb = x;
      a.Send("meet at the garage"); Until(() => Has(lb, "meet at the garage")); Message mine = null; Until(() => (mine = Find(x => x.Text == "meet at the garage" && x.Id != null)) != null); a.TogglePin(mine);
      Check("a pin reaches everyone", Until(() => pb != null && pb.Length == 1 && pb[0].Text == "meet at the garage" && pa != null && pa.Length == 1) && Until(() => Has(lb, "Hosty pinned a message")), All(lb));
      var other = Find(x => x.Text == "reply text"); var no = Throws(() => b.TogglePin(other)); Check("pinning without permission is explained", no != null && no.Contains("Let everyone pin"), no);
      a.SetAllCanPin(true); Check("the owner can let everyone pin", Until(() => b.AllCanPin) && Throws(() => b.TogglePin(other)) == null && Until(() => pa.Length == 2) && ((Json)levels(s)["users"]).ContainsKey("@host:localhost"), "");
      Message[] pl = null; var late = new Matrix(fb, browser); late.Pinned += x => pl = x; var ll = Listen(late); late.Resume(); Check("pins are there after a restart, quietly", Until(() => pl != null && pl.Length == 2) && !Has(ll, "pinned a message"), All(ll)); late = null;
      a.TogglePin(mine); Check("unpinning works", Until(() => pb.Length == 1 && pb[0].Text == "reply text"), "");
      a.SetOpen(false); var c = new Matrix(new Memory(), browser); c.SignIn(s.Url, CancellationToken.None); Check("locked room refuses new people", Throws(() => c.JoinRoom(a.InviteLink())) != null && !c.InRoom, "");
      a.SetOpen(true); s.Encrypted.Add("!enc:localhost"); var why = Throws(() => c.JoinRoom("!enc:localhost")); Check("encrypted room refused and left again", why != null && why.Contains("encrypted") && !c.InRoom && s.Left.Any(x => x.Contains("!enc")), why);
      Check("bad link explained", Throws(() => c.JoinRoom("https://discord.gg/abc")) == "That is not a room invite link.", "");
      var again = new Matrix(fa, browser); var lg = Listen(again); again.Resume(); Check("restart stays signed in and reconnects", Until(() => again.Status == "Connected to Car club"), again.Status);
      s.Members.Remove(b.User); Check("being removed is reported", Until(() => Has(lb, "no longer in this room")) && !b.InRoom && b.SignedIn, b.Status);
      lock (s.Tokens) s.Tokens.Remove("SECRET-@host:localhost"); Check("expired login signs out cleanly", Until(() => !again.SignedIn && Has(lg, "expired")) && fa.Value == null, again.Status);
      b.SignOut(); Check("sign out ends the login and deletes it", s.LoggedOut == "@friend2:localhost" && fb.Value == null, s.LoggedOut);
    } catch (Exception e) { Console.WriteLine("FAIL  crashed: " + e); fails++; }
    Data();
    Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
  }
}
