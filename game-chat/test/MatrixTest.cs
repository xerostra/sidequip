// Two real clients talk through a pretend Matrix server on this PC. No window, no internet.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Threading; using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;
class FakeServer {
  public string Url; public volatile bool Down; public volatile int Limit; public int Sends, Limited; public string LoggedOut, Created;
  public HashSet<string> Tokens = new HashSet<string>(), Members = new HashSet<string>(), Encrypted = new HashSet<string>(), Left = new HashSet<string>();
  readonly List<Json> events = new List<Json>(); readonly HashSet<string> txns = new HashSet<string>(); readonly HttpListener l = new HttpListener(); public const string Room = "!abc/1:localhost"; string rule = "public"; int logins;
  public FakeServer() { var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); int p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); Url = "http://localhost:" + p; l.Prefixes.Add(Url + "/"); l.Start();
    new Thread(() => { while (true) { var c = l.GetContext(); new Thread(() => { try { Serve(c); } catch (Exception e) { Console.WriteLine("server: " + e.Message); try { c.Response.Abort(); } catch { } } }) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start(); }
  public void Add(string sender, string type, object content, string state, string txn) { var e = new Json { { "type", type }, { "sender", sender }, { "content", content }, { "unsigned", txn == null ? new Json() : new Json { { "transaction_id", txn } } } }; if (state != null) e["state_key"] = state; lock (events) events.Add(e); }
  static void Reply(HttpListenerContext c, int s, object o) { var b = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(o)); c.Response.StatusCode = s; c.Response.ContentType = "application/json"; c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); }
  static object Err(string code) { return new Json { { "errcode", code }, { "error", code } }; }
  void Serve(HttpListenerContext c) {
    var raw = c.Request.RawUrl; var path = raw.Split('?')[0]; var q = c.Request.QueryString; var m = c.Request.HttpMethod; var body = new JavaScriptSerializer().DeserializeObject(new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd()) as Json;
    if (Down) { Reply(c, 502, "down"); return; }
    if (path == "/.well-known/matrix/client") { Reply(c, 200, new Json { { "m.homeserver", new Json { { "base_url", Url + "/" } } } }); return; }
    path = path.Substring("/_matrix/client/v3".Length);
    if (path == "/login" && m == "GET") { Reply(c, 200, new Json { { "flows", new[] { new Json { { "type", "m.login.sso" } } } } }); return; }
    if (path == "/login/sso/redirect") { c.Response.Redirect(q["redirectUrl"] + "?loginToken=one%2Btime"); c.Response.Close(); return; }
    if (path == "/login") { if ((string)body["token"] != "one+time") { Reply(c, 403, Err("M_FORBIDDEN")); return; } var u = ++logins == 1 ? "@host:localhost" : "@friend" + logins + ":localhost"; lock (Tokens) Tokens.Add("SECRET-" + u); Reply(c, 200, new Json { { "user_id", u }, { "access_token", "SECRET-" + u } }); return; }
    var token = (c.Request.Headers["Authorization"] ?? "").Replace("Bearer ", ""); lock (Tokens) if (!Tokens.Contains(token)) { Reply(c, 401, Err("M_UNKNOWN_TOKEN")); return; }
    var me = token.Substring(7); var rp = "/rooms/" + Uri.EscapeDataString(Room);
    if (path == "/createRoom") { Created = new JavaScriptSerializer().Serialize(body); Members.Add(me); Add(me, "m.room.name", new Json { { "name", body["name"] } }, "", null); Add(me, "m.room.join_rules", new Json { { "join_rule", "public" } }, "", null); Add(me, "m.room.member", new Json { { "displayname", "Hosty" } }, me, null); Reply(c, 200, new Json { { "room_id", Room } }); return; }
    if (path.StartsWith("/join/")) { var id = Uri.UnescapeDataString(path.Substring(6)); if (rule != "public") { Reply(c, 403, Err("M_FORBIDDEN")); return; } if (id == Room) { Members.Add(me); Add(me, "m.room.member", new Json { { "displayname", "Pal\u202E\n" } }, me, null); } Reply(c, 200, new Json { { "room_id", id } }); return; }
    if (path.EndsWith("/state/m.room.encryption")) { bool enc = Encrypted.Contains(Uri.UnescapeDataString(path.Split('/')[2])); Reply(c, enc ? 200 : 404, enc ? new Json() : Err("M_NOT_FOUND")); return; }
    if (path.EndsWith("/leave")) { lock (Left) Left.Add(me + " " + Uri.UnescapeDataString(path.Split('/')[2])); Members.Remove(me); Reply(c, 200, new Json()); return; }
    if (path == rp + "/state/m.room.join_rules") { rule = (string)body["join_rule"]; Add(me, "m.room.join_rules", body, "", null); Reply(c, 200, new Json()); return; }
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
static class MatrixTest {
  static int fails; static void Check(string n, bool ok, string got) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + (ok ? "" : "   got: " + got)); if (!ok) fails++; }
  static bool Until(Func<bool> f) { var end = DateTime.UtcNow.AddSeconds(8); while (DateTime.UtcNow < end) { if (f()) return true; Thread.Sleep(20); } return f(); }
  static List<string> Listen(Matrix m) { var l = new List<string>(); m.Received += (n, t, old) => { lock (l) l.Add((old ? "old " : "") + (n ?? "(notice)") + ": " + t); }; return l; }
  static bool Has(List<string> l, string s) { lock (l) return l.Any(x => x.Contains(s)); } static string All(List<string> l) { lock (l) return string.Join(" | ", l); } static int Count(List<string> l, string s) { lock (l) return l.Count(x => x.Contains(s)); }
  static string Throws(Action a) { try { a(); return null; } catch (Exception e) { return Matrix.Friendly(e); } }
  static int Main() {
    var dir = Path.Combine(Path.GetTempPath(), "gamechat-test-" + Guid.NewGuid().ToString("N")); var fa = Path.Combine(dir, "a.dat"); var fb = Path.Combine(dir, "b.dat"); int forged = 0;
    try {
      var s = new FakeServer(); var web = new System.Net.Http.HttpClient();
      Action<string> browser = url => new Thread(() => { var back = Uri.UnescapeDataString(url.Split(new[] { "redirectUrl=" }, StringSplitOptions.None)[1]); forged = (int)web.GetAsync(new Uri(new Uri(back), "/guess?loginToken=evil")).Result.StatusCode; web.GetAsync(url).Wait(); }) { IsBackground = true }.Start();
      var a = new Matrix(fa, browser); var la = Listen(a); var b = new Matrix(fb, browser); var lb = Listen(b);
      a.Send("x"); Check("sending while signed out explains itself", Has(la, "sign in"), All(la));
      Check("plain http servers are refused", Throws(() => a.SignIn("http://example.com", CancellationToken.None)) == "That is not a valid server address.", "");
      a.SignIn(s.Url, CancellationToken.None); b.SignIn(s.Url, CancellationToken.None);
      Check("browser sign-in works, forged login ignored", a.User == "@host:localhost" && b.SignedIn && forged == 404, a.User + " " + forged);
      Check("saved login is encrypted", !Encoding.UTF8.GetString(File.ReadAllBytes(fa)).Contains("SECRET"), "");
      a.CreateRoom("Car club"); Check("room is unlisted, link-joinable, unencrypted", s.Created.Contains("\"visibility\":\"private\"") && s.Created.Contains("public_chat") && !s.Created.Contains("encryption"), s.Created);
      Check("connects and shows room name", Until(() => a.Status == "Connected to Car club") && a.RoomOpen, a.Status);
      a.Send("before you joined"); Until(() => s.Sends == 1);
      b.JoinRoom(a.InviteLink()); Check("friend joins by link and gets history quietly", Until(() => Has(lb, "old Hosty: before you joined")), All(lb));
      b.Send("hello \"host\" \u00e9\u4f60"); Check("message arrives, odd characters cleaned from names", Until(() => Has(la, "Pal: hello \"host\" \u00e9\u4f60")), All(la));
      Thread.Sleep(300); Check("own message shown once", Count(lb, "hello \"host\"") == 1, All(lb));
      s.Limit = 2; a.Send("one"); a.Send("two"); Check("rate limit: retried, in order", Until(() => Has(lb, "Hosty: two")) && s.Limited == 2 && All(lb).IndexOf("Hosty: one") < All(lb).IndexOf("Hosty: two") && Has(lb, "Hosty: one"), All(lb));
      s.Down = true; a.Send("during outage"); Check("outage is noticed", Until(() => b.Status.StartsWith("Reconnecting")), b.Status); s.Down = false; Check("recovers and delivers", Until(() => Has(lb, "Hosty: during outage")), All(lb)); Thread.Sleep(300); Check("no duplicates after recovery", Count(lb, "during outage") == 1, All(lb));
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.text" }, { "body", "> <@x:y> quoted\n\nreply text" }, { "m.relates_to", new Json { { "m.in_reply_to", new Json { { "event_id", "$1" } } } } } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.text" }, { "body", "* edited" }, { "m.relates_to", new Json { { "rel_type", "m.replace" } } } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", 5 }, { "body", new object[0] } }, null, null);
      s.Add("@host:localhost", "m.room.message", new Json { { "msgtype", "m.image" }, { "body", "car.png" } }, null, null);
      Check("replies, edits, images and malformed messages", Until(() => Has(lb, "[image] car.png")) && Has(lb, "Hosty: reply text") && !Has(lb, "edited") && !Has(lb, "quoted"), All(lb));
      a.SetOpen(false); var c = new Matrix(Path.Combine(dir, "c.dat"), browser); c.SignIn(s.Url, CancellationToken.None); Check("locked room refuses new people", Throws(() => c.JoinRoom(a.InviteLink())) != null && !c.InRoom, "");
      a.SetOpen(true); s.Encrypted.Add("!enc:localhost"); var why = Throws(() => c.JoinRoom("!enc:localhost")); Check("encrypted room refused and left again", why != null && why.Contains("encrypted") && !c.InRoom && s.Left.Any(x => x.Contains("!enc")), why);
      Check("bad link explained", Throws(() => c.JoinRoom("https://discord.gg/abc")) == "That is not a room invite link.", "");
      var again = new Matrix(fa, browser); var lg = Listen(again); again.Resume(); Check("restart stays signed in and reconnects", Until(() => again.Status == "Connected to Car club"), again.Status);
      s.Members.Remove(b.User); Check("being removed is reported", Until(() => Has(lb, "no longer in this room")) && !b.InRoom && b.SignedIn, b.Status);
      lock (s.Tokens) s.Tokens.Remove("SECRET-@host:localhost"); Check("expired login signs out cleanly", Until(() => !again.SignedIn && Has(lg, "expired")) && !File.Exists(fa), again.Status);
      b.SignOut(); Check("sign out ends the login and deletes it", s.LoggedOut == "@friend2:localhost" && !File.Exists(fb), s.LoggedOut);
    } catch (Exception e) { Console.WriteLine("FAIL  crashed: " + e); fails++; } finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
  }
}
