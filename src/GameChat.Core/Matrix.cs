using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace GameChat
{
    public class MatrixError : Exception
    {
        public readonly string Code; public readonly int Status, RetryMs;
        public MatrixError(int status, string code, string message, int retryMs) : base(message) { Status = status; Code = code; RetryMs = retryMs; }
    }

    // Minimal Matrix client: one account, one unencrypted room; text, pictures and pins.
    public class Matrix : ITransport
    {
        class Session { public string Server, User, Token, Room; }
        class Outgoing { public string Room, Txn; public Message Message; public int Epoch; }

        public event Action<Message> Received;
        public event Action<Message[]> Pinned;
        readonly HttpClient http, discovery;
        readonly ISecretStore store;
        readonly Action<string> openBrowser;
        readonly BlockingCollection<Outgoing> outbox = new BlockingCollection<Outgoing>();
        readonly HashSet<string> sent = new HashSet<string>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();
        readonly Dictionary<string, Message> known = new Dictionary<string, Message>();
        readonly object gate = new object();
        string[] pinnedIds = new string[0];
        Session session;
        CancellationTokenSource syncing;
        int epoch;

        public string Status { get; private set; }
        public string RoomName { get; private set; }
        public bool RoomOpen { get; private set; }
        public bool AllCanPin { get; private set; }
        public bool SignedIn { get { return session != null; } }
        public bool InRoom { get { var s = session; return s != null && s.Room != null; } }
        public string User { get { var s = session; return s == null ? null : s.User; } }

        public string Self { get { var u = User; return u == null ? null : NameOf(u); } }
        public string Hint
        {
            get
            {
                if (!InRoom) return "Not in a room yet. Open Game chat to join one.";
                if (!Status.StartsWith("Connected")) return "Reconnecting. You can still type.";
                return "Message " + (RoomName ?? "your room");
            }
        }

        public Matrix(ISecretStore store, Action<string> openBrowser)
        {
            this.store = store; this.openBrowser = openBrowser;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60) };
            discovery = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            Status = "Not signed in";
            new Thread(SendLoop) { IsBackground = true }.Start();
        }

        // ---- Saved login

        public void Resume()
        {
            try
            {
                var saved = store.Load();
                if (saved == null) return;
                var j = MiniJson.Read(saved);
                session = new Session { Server = Str(j, "Server"), User = Str(j, "User"), Token = Str(j, "Token"), Room = Str(j, "Room") };
                if (session.Server == null || session.User == null || session.Token == null) throw new Exception();
            }
            catch (Exception) { session = null; Note("Your saved login could not be read. Please sign in again."); return; }
            StartSync();
        }

        void Save()
        {
            var s = session;
            store.Save(s == null ? null : MiniJson.Write(new Json { { "Server", s.Server }, { "User", s.User }, { "Token", s.Token }, { "Room", s.Room } }));
        }

        // ---- Sign in through the browser. Blocking: call from a background thread.

        public void SignIn(string server, CancellationToken cancel)
        {
            var baseUrl = Discover(server);
            var login = Call(baseUrl, null, "GET", "/login", null, cancel);
            if (!List(login, "flows").OfType<Json>().Any(f => Str(f, "type") == "m.login.sso"))
                throw new Exception("This server does not offer browser sign-in, which this app needs for now.");

            var nonce = Guid.NewGuid().ToString("N");
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            string loginToken;
            try
            {
                var back = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/" + nonce;
                openBrowser(baseUrl + "/_matrix/client/v3/login/sso/redirect?redirectUrl=" + Uri.EscapeDataString(back));
                loginToken = WaitForBrowser(listener, nonce, cancel);
            }
            finally { listener.Stop(); }

            var r = Call(baseUrl, null, "POST", "/login", new Json { { "type", "m.login.token" }, { "token", loginToken }, { "initial_device_display_name", "Game chat overlay" } }, cancel);
            StopSync();
            session = new Session { Server = baseUrl, User = Str(r, "user_id"), Token = Str(r, "access_token") };
            Save(); Status = "Signed in. Create or join a room.";
        }

        static string WaitForBrowser(TcpListener listener, string nonce, CancellationToken cancel)
        {
            var until = DateTime.UtcNow.AddMinutes(10);
            while (true)
            {
                while (!listener.Pending())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow > until) throw new Exception("Sign-in timed out. Please try again.");
                    Thread.Sleep(100);
                }
                using (var client = listener.AcceptTcpClient())
                {
                    try
                    {
                        client.ReceiveTimeout = client.SendTimeout = 3000;
                        var stream = client.GetStream();
                        var line = new StreamReader(stream).ReadLine() ?? "";
                        // Only our own one-time address counts, so other pages cannot inject a login.
                        var m = Regex.Match(line, "^GET /" + nonce + @"\?(?:[^ ]*&)?loginToken=([^& ]+)");
                        var page = m.Success ? "<h2>You're signed in</h2><p>You can close this tab and go back to your game.</p>" : "Not found";
                        var body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Game chat</title><body style='font-family:sans-serif;margin:3em'>" + page);
                        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (m.Success ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(head, 0, head.Length); stream.Write(body, 0, body.Length);
                        if (m.Success) return Uri.UnescapeDataString(m.Groups[1].Value);
                    }
                    catch (IOException) { }   // browsers open spare connections; ignore them
                }
            }
        }

        string Discover(string server)
        {
            server = server.Trim().TrimEnd('/');
            Uri u;
            if (!Uri.TryCreate(server.Contains("://") ? server : "https://" + server, UriKind.Absolute, out u) || !(u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback))
                throw new Exception("That is not a valid server address.");
            var origin = u.GetLeftPart(UriPartial.Authority);
            try
            {
                var r = discovery.GetAsync(origin + "/.well-known/matrix/client").Result;
                if (r.IsSuccessStatusCode)
                {
                    var url = Str(Obj(Parse(r.Content.ReadAsStringAsync().Result), "m.homeserver"), "base_url");
                    Uri b;
                    if (url != null && Uri.TryCreate(url, UriKind.Absolute, out b) && (b.Scheme == "https" || b.Scheme == "http" && b.IsLoopback)) return url.TrimEnd('/');
                }
            }
            catch (AggregateException) { }   // no discovery file: the address itself is the server
            return origin;
        }

        public void SignOut()
        {
            var s = session; StopSync(); session = null; Save();
            Status = "Not signed in"; RoomName = null;
            if (s != null) try { Call(s.Server, s.Token, "POST", "/logout", new Json(), CancellationToken.None); } catch (Exception) { }
        }

        // ---- Rooms

        public void CreateRoom(string name)
        {
            // Unlisted, joinable by link, and never encrypted (so bridges and this app can read it).
            var r = Api("POST", "/createRoom", new Json { { "name", name }, { "preset", "public_chat" }, { "visibility", "private" },
                { "power_level_content_override", new Json { { "events", new Json { { PinEvent, 0 }, { "m.room.name", 50 }, { "m.room.avatar", 50 }, { "m.room.canonical_alias", 50 }, { "m.room.power_levels", 100 }, { "m.room.history_visibility", 100 }, { "m.room.server_acl", 100 }, { "m.room.encryption", 100 }, { "m.room.tombstone", 100 } } } } } });
            Enter(Str(r, "room_id"));
        }

        public void JoinRoom(string link)
        {
            string room; List<string> via; ParseLink(link, out room, out via);
            var q = string.Join("&", via.SelectMany(v => new[] { "via=" + Uri.EscapeDataString(v), "server_name=" + Uri.EscapeDataString(v) }));
            var id = Str(Api("POST", "/join/" + Uri.EscapeDataString(room) + (q == "" ? "" : "?" + q), new Json()), "room_id");
            bool encrypted = true;
            try { Api("GET", RoomPath(id) + "/state/m.room.encryption", null); }
            catch (MatrixError e) { if (e.Status != 404) throw; encrypted = false; }
            if (encrypted)
            {
                Api("POST", RoomPath(id) + "/leave", new Json());
                throw new Exception("That room is encrypted, which this app can't read yet. Create a room from this app instead.");
            }
            Enter(id);
        }

        public static void ParseLink(string link, out string room, out List<string> via)
        {
            link = link.Trim(); via = new List<string>();
            int hash = link.IndexOf("matrix.to/#/", StringComparison.OrdinalIgnoreCase);
            if (hash >= 0) link = link.Substring(hash + 12);
            int q = link.IndexOf('?');
            if (q >= 0)
            {
                foreach (var p in link.Substring(q + 1).Split('&')) if (p.StartsWith("via=")) via.Add(Uri.UnescapeDataString(p.Substring(4)));
                link = link.Substring(0, q);
            }
            room = Uri.UnescapeDataString(link.Split('/')[0]);   // anything after a slash points at one message
            if (!(room.StartsWith("!") || room.StartsWith("#")) || room.Length < 2) throw new Exception("That is not a room invite link.");
        }

        public string InviteLink()
        {
            var s = session;
            return "https://matrix.to/#/" + Uri.EscapeDataString(s.Room) + "?via=" + Uri.EscapeDataString(s.User.Substring(s.User.IndexOf(':') + 1));
        }

        public void SetOpen(bool open)
        {
            Api("PUT", RoomPath(session.Room) + "/state/m.room.join_rules", new Json { { "join_rule", open ? "public" : "invite" } });
            RoomOpen = open;
        }

        const string PinEvent = "m.room.pinned_events";

        // Rooms made elsewhere normally let only their moderators pin.
        public void SetAllCanPin(bool on)
        {
            var path = RoomPath(session.Room) + "/state/m.room.power_levels"; var levels = Api("GET", path, null);
            var events = Obj(levels, "events"); events[PinEvent] = on ? 0 : 50; levels["events"] = events;
            Api("PUT", path, levels); AllCanPin = on;
        }

        public void TogglePin(Message m)
        {
            if (m.Id == null) throw new Exception("That message hasn't been sent yet. Try again in a moment.");
            if (!InRoom) throw new Exception("Open Game chat to join a room.");
            var path = RoomPath(session.Room) + "/state/" + PinEvent; var ids = new List<string>();
            try { ids.AddRange(List(Api("GET", path, null), "pinned").OfType<string>()); } catch (MatrixError e) { if (e.Status != 404) throw; }
            if (!ids.Remove(m.Id)) { ids.Add(m.Id); lock (gate) known[m.Id] = m; }
            try { Api("PUT", path, new Json { { "pinned", ids } }); }
            catch (MatrixError e) { if (e.Status == 403) throw new Exception("Only the room's owner can pin. They can turn on \"Let everyone pin\" in Game chat."); throw; }
        }

        void Pins(string[] ids, string by, Session s, string room, bool old)
        {
            var added = ids.Except(pinnedIds).ToArray(); pinnedIds = ids; var pins = new List<Message>();
            foreach (var id in ids.Reverse().Take(3).Reverse())   // only the newest few are ever shown
            {
                Message m; lock (gate) known.TryGetValue(id, out m);
                if (m == null)
                    try { m = Read(Call(s.Server, s.Token, "GET", RoomPath(room) + "/event/" + Uri.EscapeDataString(id), null, CancellationToken.None), true); if (m != null) lock (gate) known[id] = m; }
                    catch (Exception) { }   // deleted, or not visible to us
                if (m != null) pins.Add(m);
            }
            var h = Pinned; if (h != null) h(pins.ToArray());
            if (!old && added.Length > 0) Note(NameOf(by) + " pinned a message");
        }

        // ---- Pictures: a reduced copy from our own server, so senders never see who looked.

        const int MaxPicture = 10 * 1024 * 1024;

        public byte[] Fetch(Picture p)
        {
            var m = Regex.Match(p.Url ?? "", @"^mxc://([A-Za-z0-9.:\-\[\]]+)/([A-Za-z0-9_\-]+)$"); var s = session;
            if (!m.Success || s == null) throw new Exception("not a picture this app can load");
            var id = Uri.EscapeDataString(m.Groups[1].Value) + "/" + m.Groups[2].Value; const string size = "?width=800&height=600&method=scale";
            // Newer servers want a login for pictures, older ones only know the second address. Some can't shrink every format.
            var urls = new[] { "/_matrix/client/v1/media/thumbnail/" + id + size, "/_matrix/media/v3/thumbnail/" + id + size, "/_matrix/client/v1/media/download/" + id };
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(1500 * attempt);
                bool again = false;
                foreach (var url in urls)
                {
                    try { return Download(s, url); }
                    catch (MatrixError e) { last = e; if (e.Status == 429 || e.Status >= 500) again = true; }
                    catch (HttpRequestException e) { last = e; again = true; break; }
                    catch (TaskCanceledException e) { last = e; again = true; break; }
                }
                if (!again) break;
            }
            throw last;
        }

        byte[] Download(Session s, string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, s.Server + url); req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + s.Token);
            var r = http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
            try
            {
                if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400 && r.Headers.Location != null)
                {
                    var to = new Uri(req.RequestUri, r.Headers.Location); r.Dispose();
                    if (to.Scheme != "https" && !(to.Scheme == "http" && to.IsLoopback)) throw new Exception("unsafe picture address");
                    r = http.GetAsync(to, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();   // never with our login
                }
                if (!r.IsSuccessStatusCode) throw new MatrixError((int)r.StatusCode, "", "server error " + (int)r.StatusCode, 0);
                using (var from = r.Content.ReadAsStream()) using (var to = new MemoryStream())
                {
                    var part = new byte[65536]; int n;
                    while ((n = from.Read(part, 0, part.Length)) > 0) { to.Write(part, 0, n); if (to.Length > MaxPicture) throw new Exception("the picture is too big"); }
                    return to.ToArray();
                }
            }
            catch (IOException e) { throw new HttpRequestException("interrupted", e); }
            finally { r.Dispose(); }
        }

        public void LeaveRoom()
        {
            var id = session.Room;
            Api("POST", RoomPath(id) + "/leave", new Json());
            StopSync(); session.Room = null; Save(); RoomName = null; Status = "Signed in. Create or join a room.";
        }

        void Enter(string room) { StopSync(); session.Room = room; Save(); StartSync(); }
        static string RoomPath(string id) { return "/rooms/" + Uri.EscapeDataString(id); }

        // ---- Sending: in order, retried through short outages.

        public void Send(string text)
        {
            var s = session;
            if (s == null || s.Room == null) { Note("Not sent. Open Game chat to " + (s == null ? "sign in." : "join a room.")); return; }
            text = Emoji.Expand(text);
            var o = new Outgoing { Room = s.Room, Txn = Guid.NewGuid().ToString("N"), Message = new Message { Name = NameOf(s.User), Text = text }, Epoch = epoch };
            lock (gate) sent.Add(o.Txn);
            Raise(o.Message);
            outbox.Add(o);
        }

        void SendLoop()
        {
            foreach (var o in outbox.GetConsumingEnumerable())
            {
                var giveUp = DateTime.UtcNow.AddMinutes(2);
                int wait = 1000;
                while (true)
                {
                    var s = session;
                    if (s == null || o.Epoch != epoch) break;   // signed out or changed rooms
                    string why;
                    try
                    {
                        var r = Call(s.Server, s.Token, "PUT", RoomPath(o.Room) + "/send/m.room.message/" + o.Txn, new Json { { "msgtype", "m.text" }, { "body", o.Message.Text } }, CancellationToken.None);
                        o.Message.Id = Str(r, "event_id"); Remember(o.Message);
                        break;
                    }
                    catch (MatrixError e)
                    {
                        why = e.Message;
                        if (e.Status != 429 && e.Status < 500) { Note("Not sent (" + why + "): " + o.Message.Text); break; }
                        if (e.RetryMs > 0) wait = e.RetryMs;
                    }
                    catch (Exception e) { why = Friendly(e); }
                    if (DateTime.UtcNow.AddMilliseconds(wait) > giveUp) { Note("Not sent (" + why + "): " + o.Message.Text); break; }
                    Thread.Sleep(wait); wait = Math.Min(wait * 2, 15000);
                }
            }
        }

        // ---- Receiving

        void StopSync() { lock (gate) { epoch++; if (syncing != null) syncing.Cancel(); syncing = null; names.Clear(); known.Clear(); pinnedIds = new string[0]; } var h = Pinned; if (h != null) h(new Message[0]); }

        void StartSync()
        {
            StopSync();
            var s = session;
            if (s == null || s.Room == null) { if (s != null) Status = "Signed in. Create or join a room."; return; }
            var c = new CancellationTokenSource(); syncing = c; RoomName = null; RoomOpen = AllCanPin = false; Status = "Connecting...";
            new Thread(() => SyncLoop(s, s.Room, c.Token)) { IsBackground = true }.Start();
        }

        void SyncLoop(Session s, string room, CancellationToken stop)
        {
            var filter = Uri.EscapeDataString(MiniJson.Write(new Json {
                { "presence", new Json { { "types", new string[0] } } }, { "account_data", new Json { { "types", new string[0] } } },
                { "room", new Json { { "rooms", new[] { room } }, { "ephemeral", new Json { { "types", new string[0] } } }, { "account_data", new Json { { "types", new string[0] } } },
                    { "timeline", new Json { { "limit", 30 } } }, { "state", new Json { { "lazy_load_members", true } } } } } }));
            string since = null; int wait = 1000;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var r = Call(s.Server, s.Token, "GET", "/sync?filter=" + filter + (since == null ? "&timeout=0" : "&timeout=30000&since=" + Uri.EscapeDataString(since)), null, stop);
                    if (stop.IsCancellationRequested) return;
                    var rooms = Obj(r, "rooms");
                    if (Obj(rooms, "leave").ContainsKey(room))
                    {
                        session.Room = null; Save(); StopSync(); RoomName = null; Status = "Signed in. Create or join a room.";
                        Note("You are no longer in this room."); return;
                    }
                    Handle(Obj(Obj(rooms, "join"), room), s, room, since == null);
                    since = Str(r, "next_batch"); wait = 1000;
                    Status = "Connected" + (RoomName == null ? "" : " to " + RoomName);
                }
                catch (MatrixError e)
                {
                    if (stop.IsCancellationRequested) return;
                    if (e.Status == 401) { StopSync(); session = null; Save(); Status = "Not signed in"; Note("Your login has expired. Open Game chat to sign in again."); return; }
                    Status = "Reconnecting (" + e.Message + ")"; stop.WaitHandle.WaitOne(Math.Max(wait, e.RetryMs)); wait = Math.Min(wait * 2, 30000);
                }
                catch (Exception e)
                {
                    if (stop.IsCancellationRequested) return;
                    Status = "Reconnecting (" + Friendly(e) + ")"; stop.WaitHandle.WaitOne(wait); wait = Math.Min(wait * 2, 30000);
                }
            }
        }

        void Handle(Json room, Session s, string id, bool old)
        {
            Json pins = null;
            foreach (var e in List(Obj(room, "state"), "events").OfType<Json>()) { State(e); if (Str(e, "type") == PinEvent) pins = e; }
            foreach (var e in List(Obj(room, "timeline"), "events").OfType<Json>())
            {
                if (e.ContainsKey("state_key")) { State(e); if (Str(e, "type") == PinEvent) pins = e; continue; }
                var txn = Str(Obj(e, "unsigned"), "transaction_id");
                lock (gate) if (txn != null && sent.Remove(txn)) continue;   // already shown when it was typed
                var m = Read(e, old); if (m == null) continue;
                Remember(m); Raise(m);
            }
            // After the messages, so what was just pinned is already known.
            if (pins != null) Pins(List(Obj(pins, "content"), "pinned").OfType<string>().Distinct().ToArray(), Str(pins, "sender") ?? "?", s, id, old);
        }

        void Remember(Message m) { if (m.Id != null) lock (gate) { if (known.Count > 1000) known.Clear(); known[m.Id] = m; } }

        // Null when there is nothing to show.
        Message Read(Json e, bool old)
        {
            var type = Str(e, "type"); var c = Obj(e, "content"); bool sticker = type == "m.sticker";
            if (type != "m.room.message" && !sticker) return null;
            if (Str(Obj(c, "m.relates_to"), "rel_type") == "m.replace") return null;   // edit of an earlier message
            var m = new Message { Id = Str(e, "event_id"), Name = NameOf(Str(e, "sender") ?? "?"), Old = old, Text = Body(c) };
            var kind = Str(c, "msgtype"); bool video = kind == "m.video"; var info = Obj(c, "info");
            var url = video ? Str(info, "thumbnail_url") : kind == "m.image" || sticker ? Str(c, "url") : null;
            if (url != null)
            {
                var size = video && Obj(info, "thumbnail_info").Count > 0 ? Obj(info, "thumbnail_info") : info; var file = Str(c, "filename"); var body = Str(c, "body") ?? "";
                m.Picture = new Picture { Url = url, Video = video, Name = Clean(file ?? body, 80), W = Num(size, "w"), H = Num(size, "h") };
                m.Text = file != null && file != body ? Clean(body, 600) : "";   // a caption, when there is one
            }
            return m.Text == "" && m.Picture == null ? null : m;
        }

        void State(Json e)
        {
            var c = Obj(e, "content");
            switch (Str(e, "type"))
            {
                case "m.room.member": var n = Clean(Str(c, "displayname") ?? "", 32); lock (gate) { if (n == "") names.Remove(Str(e, "state_key") ?? ""); else names[Str(e, "state_key") ?? ""] = n; } break;
                case "m.room.name": RoomName = Clean(Str(c, "name") ?? "", 60); if (RoomName == "") RoomName = null; break;
                case "m.room.join_rules": RoomOpen = Str(c, "join_rule") == "public"; break;
                case "m.room.power_levels": object level; AllCanPin = Obj(c, "events").TryGetValue(PinEvent, out level) && Num(Obj(c, "events"), PinEvent) <= Num(c, "users_default"); break;
                case "m.room.encryption": Note("Someone turned on encryption in this room. New messages can't be shown here."); break;
            }
        }

        static string Body(Json c)
        {
            var body = Str(c, "body") ?? "";
            if (Obj(Obj(c, "m.relates_to"), "m.in_reply_to").Count > 0 && body.StartsWith("> "))   // drop the quoted original
                body = string.Join("\n", body.Split('\n').SkipWhile(l => l.StartsWith(">")));
            body = Clean(body, 600);
            switch (Str(c, "msgtype"))
            {
                case "m.text": case "m.notice": return body;
                case "m.emote": return "*" + body + "*";
                case "m.image": return "[image] " + body;
                case "m.video": return "[video] " + body;
                case "m.audio": return "[audio] " + body;
                case "m.file": return "[file] " + body;
                default: return "";
            }
        }

        static string Clean(string s, int max)
        {
            s = Regex.Replace(s, @"[\p{Cc}\p{Zl}\p{Zp}\u202A-\u202E\u2066-\u2069]+", " ").Trim();
            return s.Length > max ? s.Substring(0, max) + "..." : s;
        }

        string NameOf(string user)
        {
            string n; lock (gate) if (names.TryGetValue(user, out n)) return n;
            int colon = user.IndexOf(':');
            return user.StartsWith("@") && colon > 1 ? user.Substring(1, colon - 1) : user;
        }

        void Raise(Message m) { var h = Received; if (h != null) h(m); }
        void Note(string text) { Raise(new Message { Text = text }); }

        // ---- HTTP and JSON helpers

        Json Api(string method, string path, Json body)
        {
            var s = session; if (s == null) throw new Exception("Please sign in first.");
            return Call(s.Server, s.Token, method, path, body, CancellationToken.None);
        }

        Json Call(string server, string token, string method, string path, Json body, CancellationToken cancel)
        {
            var req = new HttpRequestMessage(new HttpMethod(method), server + "/_matrix/client/v3" + path);
            if (token != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            if (body != null) req.Content = new StringContent(MiniJson.Write(body), Encoding.UTF8, "application/json");
            using (var r = http.SendAsync(req, cancel).GetAwaiter().GetResult())
            {
                var j = Parse(r.Content.ReadAsStringAsync().GetAwaiter().GetResult());
                if (r.IsSuccessStatusCode) return j;
                object ms; j.TryGetValue("retry_after_ms", out ms);
                int retry = ms is int ? Math.Min((int)ms, 60000) : 0;
                if (retry == 0 && r.Headers.RetryAfter != null && r.Headers.RetryAfter.Delta != null) retry = (int)Math.Min(60000, r.Headers.RetryAfter.Delta.Value.TotalMilliseconds);
                throw new MatrixError((int)r.StatusCode, Str(j, "errcode") ?? "", Clean(Str(j, "error") ?? "server error " + (int)r.StatusCode, 150), retry);
            }
        }

        public static string Friendly(Exception e)
        {
            while (e is AggregateException && e.InnerException != null) e = e.InnerException;
            if (e is TaskCanceledException) return "the server took too long to answer";
            if (e is HttpRequestException) return "can't reach the server";
            return e.Message;
        }

        static Json Parse(string s) { return MiniJson.Read(s); }
        static object Get(Json j, string k) { object v; return j != null && j.TryGetValue(k, out v) ? v : null; }
        static string Str(Json j, string k) { return Get(j, k) as string; }
        static double Num(Json j, string k) { var v = Get(j, k); return v is int ? (int)v : v is double ? (double)v : 0; }
        static Json Obj(Json j, string k) { return Get(j, k) as Json ?? new Json(); }
        static object[] List(Json j, string k) { return Get(j, k) as object[] ?? new object[0]; }
    }
}
