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

    // Minimal Matrix client: one account, one unencrypted room at a time, and a private one per person you whisper with; text and pictures.
    public class Matrix : ITransport
    {
        class Session { public string Server, User, Token, Room, Main; public readonly Dictionary<string, string> Direct = new Dictionary<string, string>(); public readonly HashSet<string> Ignored = new HashSet<string>(); public readonly Dictionary<string, bool> Untold = new Dictionary<string, bool>(); }   // Room: where you are now. Main: where you are in programs without a room of their own. Direct: private rooms and who is in them with you. Untold: changes to Ignored the server doesn't have yet
        class Outgoing { public string Room, Txn, Peer; public bool Again; public Message Message; public Session By; public Json Content; }

        public event Action<Message> Received; public event Action Moved;
        readonly HttpClient http, discovery;
        readonly ISecretStore store;
        readonly Action<string> openBrowser;
        readonly BlockingCollection<Outgoing> outbox = new BlockingCollection<Outgoing>();
        readonly HashSet<string> sent = new HashSet<string>();
        readonly Dictionary<string, string> names = new Dictionary<string, string>();
        readonly Dictionary<string, string> likes = new Dictionary<string, string>(); readonly HashSet<string> people = new HashSet<string>();   // names without spaces and capitals; who is in the room
        readonly object gate = new object(), raising = new object(); CancellationTokenSource waiting;   // raising: held while news is shown, so nothing from the last room comes after a move. Never take it inside gate
        volatile RoomInfo[] rooms = new RoomInfo[0]; bool listed; int changes;
        Session session;
        CancellationTokenSource syncing;

        public string Status { get; private set; }
        public string RoomName { get; private set; }
        public bool RoomOpen { get; private set; }
        public bool SignedIn { get { return session != null; } }
        public bool InRoom { get { var s = session; return s != null && s.Room != null; } }
        public string User { get { var s = session; return s == null ? null : s.User; } }

        public string Self { get { var u = User; return u == null ? null : NameOf(u); } }
        public string Hint
        {
            get
            {
                if (!InRoom) return "Not in a room yet. Open Sidequip to join one.";
                if (!Status.StartsWith("Connected")) return "Reconnecting. You can still type.";
                return "Message " + (RoomName ?? "your room");
            }
        }

        public Matrix(ISecretStore store, Action<string> openBrowser)
        {
            this.store = store; this.openBrowser = openBrowser;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 32 * 1024 * 1024 };
            discovery = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 65536 };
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
                session = new Session { Server = Str(j, "Server"), User = Str(j, "User"), Token = Str(j, "Token"), Room = Str(j, "Room"), Main = Str(j, "Room") };
                foreach (var d in Obj(j, "Direct")) if (d.Value is string) session.Direct[d.Key] = (string)d.Value;
                session.Ignored.UnionWith(List(j, "Ignored").OfType<string>()); foreach (var d in Obj(j, "Untold")) if (d.Value is bool) session.Untold[d.Key] = (bool)d.Value;
                if (session.Server == null || session.User == null || session.Token == null) throw new Exception();
            }
            catch (Exception) { session = null; Note("Your saved login could not be read. Please sign in again."); return; }
            StartSync();
        }

        void Save()
        {
            var s = session; string all = null;
            if (s != null) lock (gate) all = MiniJson.Write(new Json { { "Server", s.Server }, { "User", s.User }, { "Token", s.Token }, { "Room", s.Main }, { "Direct", s.Direct.ToDictionary(d => d.Key, d => (object)d.Value) }, { "Ignored", s.Ignored.ToArray() }, { "Untold", s.Untold.ToDictionary(d => d.Key, d => (object)d.Value) } });
            store.Save(all);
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

            var r = Call(baseUrl, null, "POST", "/login", new Json { { "type", "m.login.token" }, { "token", loginToken }, { "initial_device_display_name", "Sidequip" } }, cancel);
            var user = Str(r, "user_id"); var token = Str(r, "access_token"); if (user == null || token == null || !Regex.IsMatch(user, @"^@[^:\s]*:\S+$")) throw new Exception("The server's answer to the sign-in made no sense.");
            StopSync(); Unlist();
            session = new Session { Server = baseUrl, User = user, Token = token };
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
                        var line = FirstLine(stream);
                        // Only our own one-time address counts, so other pages cannot inject a login.
                        var m = Regex.Match(line, "^GET /" + nonce + @"\?(?:[^ ]*&)?loginToken=([^& ]+)");
                        var page = m.Success ? "<h2>You're signed in</h2><p>You can close this tab and go back to your game.</p>" : "Not found";
                        var body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Sidequip</title><body style='font-family:sans-serif;margin:3em'>" + page);
                        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (m.Success ? "200 OK" : "404 Not Found") + "\r\nContent-Type: text/html\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(head, 0, head.Length); stream.Write(body, 0, body.Length);
                        if (m.Success) return Uri.UnescapeDataString(m.Groups[1].Value);
                    }
                    catch (IOException) { }   // browsers open spare connections; ignore them
                }
            }
        }

        // Any program on this PC can connect here, so take only a little, and not for long.
        static string FirstLine(Stream s)
        {
            var b = new StringBuilder(); var until = DateTime.UtcNow.AddSeconds(5); int c;
            // The rest of the request has to be read too: closing before that cuts the browser off from our answer.
            while (b.Length < 32768 && DateTime.UtcNow < until && !(b.Length > 3 && b[b.Length - 1] == '\n' && b[b.Length - 3] == '\n') && (c = s.ReadByte()) >= 0) b.Append((char)c);
            return b.ToString().Split('\n')[0];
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
                using (var r = discovery.GetAsync(origin + "/.well-known/matrix/client").Result)
                if (r.IsSuccessStatusCode)
                {
                    var url = Str(Obj(Parse(r.Content.ReadAsStringAsync().Result), "m.homeserver"), "base_url");
                    Uri b;
                    if (url != null && Uri.TryCreate(url, UriKind.Absolute, out b) && (b.Scheme == "https" || b.Scheme == "http" && b.IsLoopback)) return b.GetLeftPart(UriPartial.Path).TrimEnd('/');
                }
            }
            catch (AggregateException) { }   // no discovery file: the address itself is the server
            return origin;
        }

        public void SignOut()
        {
            var s = session; StopSync(); session = null; Unlist(); Save();
            Status = "Not signed in"; RoomName = null;
            if (s == null) return;
            try { Call(s.Server, s.Token, "POST", "/logout", new Json(), CancellationToken.None); }
            catch (MatrixError e) when (e.Status == 401) { }   // it had already ended
            catch (Exception) { throw new Exception("You're signed out on this PC, but the server couldn't be told. To end this login there too, remove \"Sidequip\" (or \"Game chat overlay\", its first name) from your devices in another Matrix app."); }
        }

        // ---- Rooms

        public RoomInfo[] Rooms { get { return rooms; } }
        public string Main { get { var s = session; return s == null ? null : s.Main; } }
        RoomInfo Info(string id) { return rooms.FirstOrDefault(r => r.Id == id); }
        void Unlist() { lock (gate) { rooms = new RoomInfo[0]; listed = false; changes++; } }
        static RoomInfo[] Sorted(IEnumerable<RoomInfo> all) { return all.OrderBy(r => r.Name ?? "", StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray(); }

        // Everything the account is in, also from other Matrix apps. Blocking.
        public void LoadRooms()
        {
            var s = session; if (s == null) return; var kinds = new[] { "m.room.name", "m.room.canonical_alias", "m.room.encryption", "m.room.join_rules", "m.room.create", "m.room.tombstone" };
            Func<string> filter = () => Uri.EscapeDataString(MiniJson.Write(new Json { { "presence", NothingNew }, { "account_data", new Json { { "types", new[] { "m.direct" } } } }, { "room", new Json { { "ephemeral", Nothing }, { "account_data", Nothing }, { "timeline", new Json { { "types", kinds }, { "limit", 20 } } }, { "state", new Json { { "types", kinds }, { "lazy_load_members", true } } } } } }));
            for (int tries = 0; tries < 3; tries++)
            {
                int before; lock (gate) before = changes;
                var r = Call(s.Server, s.Token, "GET", "/sync?timeout=0&filter=" + filter(), null, CancellationToken.None); if (Str(r, "next_batch") == null) throw new Exception("the server sent an odd answer");
                var direct = new HashSet<string>(); lock (gate) direct.UnionWith(s.Direct.Keys); var people1 = List(Obj(r, "account_data"), "events").OfType<Json>().LastOrDefault(e => Str(e, "type") == "m.direct"); if (people1 != null) foreach (var p in Obj(people1, "content").Values.OfType<object[]>()) direct.UnionWith(p.OfType<string>());
                var all = new List<RoomInfo>();
                foreach (var j in Obj(Obj(r, "rooms"), "join"))
                {
                    var room = j.Value as Json; if (room == null || direct.Contains(j.Key) && j.Key != s.Main) continue; var events = List(Obj(room, "state"), "events").Concat(List(Obj(room, "timeline"), "events")).OfType<Json>().ToArray();
                    if (Said(events, "m.room.tombstone") != null || Str(Said(events, "m.room.create"), "type") == "m.space") continue;   // replaced by another room, or a folder of rooms
                    var name = Titled(events); if (name == null) { var with = List(Obj(room, "summary"), "m.heroes").OfType<string>().Where(u => u != s.User).Take(3).ToArray(); name = with.Length == 0 ? "Unnamed room" : "Room with " + string.Join(", ", with.Select(u => Clean(u.TrimStart('@').Split(':')[0], 20))); }
                    all.Add(new RoomInfo { Id = j.Key, Name = name, Open = Str(Said(events, "m.room.join_rules"), "join_rule") == "public", Encrypted = Said(events, "m.room.encryption") != null });
                }
                foreach (var i in Obj(Obj(r, "rooms"), "invite"))
                {
                    var events = List(Obj(i.Value as Json, "invite_state"), "events").OfType<Json>().ToArray(); var me = events.LastOrDefault(e => Str(e, "type") == "m.room.member" && Str(e, "state_key") == s.User); var from = Str(me, "sender");
                    if (from == null || Get(Obj(me, "content"), "is_direct") is true || Unwanted(s, from) || Str(Said(events, "m.room.create"), "type") == "m.space" || all.Count(x => x.Asked) >= 20) continue;
                    all.Add(new RoomInfo { Id = i.Key, Name = Titled(events) ?? "Unnamed room", From = Clean(from, 80), Encrypted = Said(events, "m.room.encryption") != null, Asked = true });
                }
                lock (gate) { if (session != s) return; if (changes != before) continue; rooms = Sorted(all); listed = true; }   // you joined or left one meanwhile: ask again
                return;
            }
        }
        static Json Said(Json[] events, string type) { var e = events.LastOrDefault(x => Str(x, "type") == type); return e == null ? null : Obj(e, "content"); }
        static string Titled(Json[] events) { var n = Clean(Str(Said(events, "m.room.name"), "name") ?? "", 60); if (n == "") n = Clean(Str(Said(events, "m.room.canonical_alias"), "alias") ?? "", 60); return n == "" ? null : n; }

        // The first room is where you chat. Later ones wait until you choose them.
        void Arrived(RoomInfo r) { if (string.IsNullOrEmpty(r.Id)) throw new Exception("The server didn't say which room that is."); lock (gate) { rooms = Sorted(rooms.Where(x => x.Id != r.Id).Concat(new[] { r })); changes++; } if (Main == null) Choose(r.Id); }

        public void Choose(string id)
        {
            lock (raising) { var s = session; if (s == null) return; var was = s.Main; s.Main = id; Save(); if (s.Room != id && (s.Room == null || s.Room == was)) Go(s, id); }   // a program's own room stays until you leave that program
        }

        public void Follow(string room)
        {
            var s = session; if (s == null) return; if (room != null) lock (gate) if (listed && !rooms.Any(r => r.Id == room && r.Usable)) room = null;
            if ((room ?? s.Main) != s.Room) lock (raising) if (session == s) Go(s, room ?? s.Main);
        }

        // Whatever is still being sent goes on to the room it was written in.
        void Go(Session s, string room) { StopSync(); lock (gate) sent.Clear(); s.Room = room; var h = Moved; if (h != null) h(); StartSync(); }

        void Gone(Session s, string id) { lock (raising) { lock (gate) { rooms = rooms.Where(r => r.Id != id).ToArray(); changes++; } if (s.Main == id) { s.Main = null; Save(); } if (s.Room == id) Go(s, s.Main); } }

        public string CreateRoom(string name)
        {
            // Unlisted, joinable by link, and never encrypted (so bridges and this app can read it).
            var r = Api("POST", "/createRoom", new Json { { "name", name }, { "preset", "public_chat" }, { "visibility", "private" } });
            var id = Str(r, "room_id"); Arrived(new RoomInfo { Id = id, Name = Clean(name, 60), Open = true }); return id;
        }

        public void JoinRoom(string link)
        {
            string room; List<string> via; ParseLink(link, out room, out via);
            var q = string.Join("&", via.SelectMany(v => new[] { "via=" + Uri.EscapeDataString(v), "server_name=" + Uri.EscapeDataString(v) }));
            var already = List(Api("GET", "/joined_rooms", null), "joined_rooms");
            var id = Str(Api("POST", "/join/" + Uri.EscapeDataString(room) + (q == "" ? "" : "?" + q), new Json()), "room_id");
            if (Encrypted(id))
            {
                if (!already.Contains(id)) Api("POST", RoomPath(id) + "/leave", new Json());   // one you use in another app stays yours
                throw new Exception("That room is encrypted, which this app can't read yet. Create a room from this app instead.");
            }
            Arrived(new RoomInfo { Id = id, Name = (Info(id) ?? new RoomInfo()).Name }); try { LoadRooms(); } catch (Exception) { }   // its name; the list is asked for again later
        }

        bool Encrypted(string id) { try { Api("GET", RoomPath(id) + "/state/m.room.encryption", null); return true; } catch (MatrixError e) { if (e.Status != 404) throw; return false; } }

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

        public string InviteLink(string id = null)
        {
            var s = session;
            return "https://matrix.to/#/" + Uri.EscapeDataString(id ?? s.Room) + "?via=" + Uri.EscapeDataString(s.User.Substring(s.User.IndexOf(':') + 1));
        }

        public void SetOpen(bool open, string id = null)
        {
            var s = session; if (id == null) id = s.Room; Api("PUT", RoomPath(id) + "/state/m.room.join_rules", new Json { { "join_rule", open ? "public" : "invite" } });
            var r = Info(id); if (r != null) r.Open = open; if (s.Room == id) RoomOpen = open;
        }

        // ---- Pictures: a reduced copy from our own server, so senders never see who looked.

        const int MaxPicture = 10 * 1024 * 1024, MaxClip = 100 * 1024 * 1024;

        public byte[] Fetch(Picture p, bool full)
        {
            if (p.Data != null) return p.Data;
            var id = MediaId(p.Url); var s = session;
            if (id == null || s == null) throw new Exception("not a picture this app can load");
            const string size = "?width=800&height=600&method=scale";
            // Newer servers want a login for pictures, older ones only know the second address. Some can't shrink every format.
            var urls = new[] { "/_matrix/client/v1/media/thumbnail/" + id + size, "/_matrix/media/v3/thumbnail/" + id + size, "/_matrix/client/v1/media/download/" + id };   // reversed when the full picture is wanted, so the others are the fallback
            if (full) Array.Reverse(urls);
            Exception last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(1500 * attempt);
                bool again = false;
                foreach (var url in urls)
                {
                    try { return Download(s, url); }
                    catch (TooBig e) { last = e; }
                    catch (MatrixError e) { last = e; if (e.Status == 429 || e.Status >= 500) again = true; }
                    catch (HttpRequestException e) { last = e; again = true; break; }
                    catch (TaskCanceledException e) { last = e; again = true; break; }
                }
                if (!again) break;
            }
            throw last;
        }

        // A video or a sound, whole. Only when someone asked to play it.
        public byte[] Fetch(Clip c)
        {
            if (c.Data != null) return c.Data; var id = MediaId(c.Url); var s = session; if (id == null || s == null) throw new Exception("not something this app can load");
            try { return Download(s, "/_matrix/client/v1/media/download/" + id, MaxClip, 300000); }
            catch (MatrixError e) when (e.Status == 400 || e.Status == 404) { return Download(s, "/_matrix/media/v3/download/" + id, MaxClip, 300000); }
        }
        static string MediaId(string url) { var m = Regex.Match(url ?? "", @"^mxc://([A-Za-z0-9\[][A-Za-z0-9.:\-\[\]]{0,254})/([A-Za-z0-9_\-]{1,255})$"); return m.Success ? Uri.EscapeDataString(m.Groups[1].Value) + "/" + m.Groups[2].Value : null; }

        class TooBig : Exception { public TooBig() : base("it is too big") { } }

        byte[] Download(Session s, string url, int most = MaxPicture, int ms = 60000)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, s.Server + url); req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + s.Token);
            using var limit = new CancellationTokenSource(ms);   // for all of it, so a trickle can't go on forever
            var r = http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token).GetAwaiter().GetResult();
            try
            {
                if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400 && r.Headers.Location != null)
                {
                    var to = new Uri(req.RequestUri, r.Headers.Location); r.Dispose();
                    if (to.Scheme != "https" && !(to.Scheme == "http" && to.IsLoopback && req.RequestUri.IsLoopback)) throw new Exception("unsafe picture address");
                    r = http.GetAsync(to, HttpCompletionOption.ResponseHeadersRead, limit.Token).GetAwaiter().GetResult();   // never with our login
                }
                if (!r.IsSuccessStatusCode) throw new MatrixError((int)r.StatusCode, "", "server error " + (int)r.StatusCode, 0);
                using (var from = r.Content.ReadAsStream()) using (var to = new MemoryStream())
                {
                    var part = new byte[65536]; int n;
                    while ((n = from.ReadAsync(part, 0, part.Length, limit.Token).GetAwaiter().GetResult()) > 0) { to.Write(part, 0, n); if (to.Length > most) throw new TooBig(); }
                    return to.ToArray();
                }
            }
            catch (IOException e) { throw new HttpRequestException("interrupted", e); }
            finally { r.Dispose(); }
        }

        public void LeaveRoom(string id = null)
        {
            var s = session; if (id == null) id = s.Room;
            Api("POST", RoomPath(id) + "/leave", new Json()); Gone(s, id);
        }

        static string RoomPath(string id) { return "/rooms/" + Uri.EscapeDataString(id); }

        // ---- Sending: in order, retried through short outages.

        public string Room { get { var s = session; return s == null ? null : s.Room; } }

        public void Send(string text, Picture picture = null, DateTime? plan = null, string to = null)
        {
            var s = session; string peer = null;
            if (s == null || s.Room == null) { Note("Not sent. Open Sidequip to " + (s == null ? "sign in." : "join a room.")); return; }
            if (to != null && (peer = Find(to)) == null) { Note("Not sent. There is nobody called " + to + " here."); return; }   // never to the room instead
            text = Emoji.Expand(text);
            var o = new Outgoing { Room = peer == null ? s.Room : null, Peer = peer, Txn = Guid.NewGuid().ToString("N"), Message = new Message { Name = NameOf(s.User), Text = text, Picture = picture, Own = true, Whisper = peer == null ? null : NameOf(peer) }, By = s };
            if (plan != null) Widget.Tell(o.Message, text, plan.Value);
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
                    if (s == null || o.By != s) break;   // signed out
                    string why;
                    try
                    {
                        if (o.Room == null) o.Room = DirectRoom(s, o.Peer);
                        var p = o.Content != null ? null : o.Message.Picture; var content = new Json { { "msgtype", "m.text" }, { "body", o.Message.Text } };
                        // Readable in every Matrix app; ours also understands the time and shows it in your own.
                        if (o.Message.Plan != null) { var at = o.Message.At.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture); content["body"] = o.Message.Plan + ": " + at + " UTC"; content["gamechat.plan"] = new Json { { "name", o.Message.Plan }, { "time", at } }; }
                        if (p != null)
                        {
                            if (p.Url == null) p.Url = Upload(s, p);   // kept, so a retry doesn't upload it twice
                            content = new Json { { "msgtype", "m.image" }, { "body", o.Message.Text == "" ? p.Name : o.Message.Text }, { "filename", p.Name }, { "url", p.Url }, { "info", new Json { { "mimetype", p.Mime }, { "size", p.Data.Length }, { "w", (int)p.W }, { "h", (int)p.H } } } };
                        }
                        if (o.Content != null) content = o.Content;
                        o.Message.Id = Str(Call(s.Server, s.Token, "PUT", RoomPath(o.Room) + "/send/m.room.message/" + o.Txn, content, CancellationToken.None), "event_id");
                        break;
                    }
                    catch (MatrixError e)
                    {
                        why = e.Message; if (e.Status == 403 && o.Peer != null && o.Room != null && !o.Again) { o.Again = true; Forget(s, o.Room); o.Room = null; continue; }   // they or you left it: start a new one
                        if (e.Status != 429 && e.Status < 500) { Note("Not sent (" + why + "): " + (o.Message.Text == "" ? "your picture" : o.Message.Text)); break; }
                        if (e.RetryMs > 0) wait = e.RetryMs;
                    }
                    catch (Exception e) { why = Friendly(e); }
                    if (DateTime.UtcNow.AddMilliseconds(wait) > giveUp) { Note("Not sent (" + why + "): " + (o.Message.Text == "" ? "your picture" : o.Message.Text)); break; }
                    Thread.Sleep(wait); wait = Math.Min(wait * 2, 15000);
                }
            }
        }

        // ---- Things from the gallery. The pictures go up first, beside the chat, so talking goes on meanwhile.

        public void Share(Bundle b)
        {
            var s = session; if (s == null || s.Room == null) { Note("Not shared. Open Sidequip to " + (s == null ? "sign in." : "join a room.")); return; } var room = s.Room;
            new Thread(() =>
            {
                try
                {
                    int lost = 0, size = 0; var part = new List<Post>(); var items = new List<Json>(); Action flush = () =>
                    {
                        if (part.Count == 0 || session != s) return; var m = new Message { Name = NameOf(s.User), Own = true }; Bundle.Tell(m, new Bundle { Game = b.Game, Section = b.Section, Posts = part }); var c = new Json { { "msgtype", "m.text" }, { "body", m.Text } }; var one = part.Count == 1 ? part[0].Picture : null;
                        if (one != null) c = new Json { { "msgtype", "m.image" }, { "body", m.Text == "" ? one.Name : m.Text }, { "filename", one.Name }, { "url", one.Url }, { "info", items[0]["info"] } };
                        else if (part.Count > 1) c["body"] = m.Text + ":\n" + string.Join("\n", part.Select(p => "- " + (p.Text == "" ? "a picture" : Clean(p.Text, 100))));
                        c["gamechat.gallery"] = new Json { { "game", b.Game }, { "section", b.Section }, { "items", items.ToArray() } };
                        var o = new Outgoing { Room = room, Txn = Guid.NewGuid().ToString("N"), Message = m, By = s, Content = c }; lock (raising) if (s.Room == room) { lock (gate) sent.Add(o.Txn); Raise(m); } outbox.Add(o); part = new List<Post>(); items = new List<Json>(); size = 0;
                    };
                    foreach (var p in b.Posts)
                    {
                        var j = new Json { { "text", p.Text }, { "tab", p.Tab } }; if (p.Open != null) try { p.Picture = p.Open(); } catch (Exception) { lost++; continue; }   // its file is gone
                        if (p.Picture != null)
                        {
                            j["info"] = new Json { { "mimetype", p.Picture.Mime }, { "size", p.Picture.Data.Length }, { "w", (int)p.Picture.W }, { "h", (int)p.Picture.H } }; if (!Give(s, p.Picture)) { lost++; continue; }
                            j["url"] = p.Picture.Url; j["name"] = p.Picture.Name; if (b.Posts.Count > 1) p.Picture.Data = null;   // a hundred pictures needn't stay in memory
                        }
                        // One message can hold 64 KB, with the words in it twice.
                        int more = Encoding.UTF8.GetByteCount(MiniJson.Write(j)) + 450; if (size + more > 48000 || part.Count == 50) flush(); part.Add(p); items.Add(j); size += more;
                    }
                    flush(); if (lost > 0 && session == s) Note((lost == 1 ? "One picture" : lost + " pictures") + " couldn't be shared: missing, or too big for the server.");
                }
                catch (Exception e) { if (session == s) Note("Not everything was shared (" + Friendly(e) + "). Try again."); }
            }) { IsBackground = true }.Start();
        }

        // False when the server doesn't want this one. Throws when it can't be reached for long.
        bool Give(Session s, Picture p)
        {
            var giveUp = DateTime.UtcNow.AddMinutes(2); int wait = 1000;
            while (true)
            {
                if (session != s) throw new Exception("you signed out");
                try { p.Url = Upload(s, p); return true; }
                catch (MatrixError e) { if (e.Status == 401) throw; if (e.Status != 429 && e.Status < 500) return false; if (e.RetryMs > 0) wait = e.RetryMs; if (DateTime.UtcNow.AddMilliseconds(wait) > giveUp) throw; }
                catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException) { if (DateTime.UtcNow.AddMilliseconds(wait) > giveUp) throw; }
                Thread.Sleep(wait); wait = Math.Min(wait * 2, 15000);
            }
        }

        static Bundle ReadBundle(Json g)
        {
            var b = new Bundle { Game = Clean(Str(g, "game") ?? "", 60), Section = Clean(Str(g, "section") ?? "", 60) };
            foreach (var i in List(g, "items").OfType<Json>().Take(50))
            {
                var p = new Post { Text = Clean(Str(i, "text") ?? "", 1000), Tab = Clean(Str(i, "tab") ?? "", 60) }; var url = Str(i, "url"); var info = Obj(i, "info"); if (url != null) p.Picture = new Picture { Url = url, Name = Clean(Str(i, "name") ?? "", 80), W = Num(info, "w"), H = Num(info, "h") };
                if (p.Text != "" || url != null) b.Posts.Add(p);
            }
            return b.Posts.Count == 0 ? null : b;
        }

        // ---- Whispers: a private room for two, so nobody else in the room ever receives them.

        public string[] People
        {
            get { var s = session; if (s == null) return new string[0]; return Around(s).Select(NameOf).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray(); }
        }
        string Find(string name)
        {
            var s = session; if (s == null) return null; return Among(Around(s), name);
        }
        string[] Around(Session s) { lock (gate) return people.Concat(s.Direct.Values).Where(u => u != s.User && !s.Ignored.Contains(u)).Distinct().ToArray(); }
        string Among(string[] ids, string name)
        {
            return ids.FirstOrDefault(u => NameOf(u) == name) ?? ids.FirstOrDefault(u => string.Equals(NameOf(u), name, StringComparison.CurrentCultureIgnoreCase));
        }

        // ---- Ignoring: by account, because names can be changed and copied. Works here at once; the account's own list makes other Matrix apps follow.

        public string[] Ignored { get { var s = session; if (s == null) return new string[0]; string[] ids; lock (gate) ids = s.Ignored.ToArray(); return ids.Select(Known).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray(); } }
        string Known(string user) { bool named; lock (gate) named = names.ContainsKey(user); return named ? NameOf(user) : user; }   // someone from another room: the whole address

        public string Ignore(string who, bool on)
        {
            var s = session; if (s == null) return null; string[] ids; lock (gate) ids = s.Ignored.ToArray(); who = (who ?? "").Trim();
            var id = Regex.IsMatch(who, @"^@[^:\s]*:\S+$") ? who == s.User || !on && !ids.Contains(who) ? null : who : on ? Among(Around(s), who) : Among(ids, who); if (id == null) return null;
            lock (gate) { if (on ? !s.Ignored.Add(id) : !s.Ignored.Remove(id)) return id; s.Untold[id] = on; } Save(); new Thread(() => TellIgnored(s)) { IsBackground = true }.Start(); return id;
        }

        readonly object telling = new object(); DateTime tellAfter;
        void TellIgnored(Session s)
        {
            lock (telling)
                try
                {
                    KeyValuePair<string, bool>[] news; lock (gate) news = s.Untold.ToArray(); if (news.Length == 0) return; tellAfter = DateTime.UtcNow.AddMinutes(1);
                    // Whoever was ignored in another app stays ignored.
                    var path = "/user/" + Uri.EscapeDataString(s.User) + "/account_data/m.ignored_user_list"; Json all; try { all = Call(s.Server, s.Token, "GET", path, null, CancellationToken.None); } catch (MatrixError e) when (e.Status == 404) { all = new Json(); }
                    var list = Obj(all, "ignored_users"); foreach (var n in news) if (n.Value) list[n.Key] = new Json(); else list.Remove(n.Key); all["ignored_users"] = list; Call(s.Server, s.Token, "PUT", path, all, CancellationToken.None);
                    lock (gate) foreach (var n in news) { bool now; if (s.Untold.TryGetValue(n.Key, out now) && now == n.Value) s.Untold.Remove(n.Key); } if (session == s) Save();
                }
                catch (Exception) { }   // tried again while connected
        }

        void HearIgnored(Session s, Json r)
        {
            var e = List(Obj(r, "account_data"), "events").OfType<Json>().LastOrDefault(x => Str(x, "type") == "m.ignored_user_list"); if (e == null) return;
            lock (gate) { var now = new HashSet<string>(Obj(Obj(e, "content"), "ignored_users").Keys); foreach (var n in s.Untold) if (n.Value) now.Add(n.Key); else now.Remove(n.Key); now.Remove(s.User); if (s.Ignored.SetEquals(now)) return; s.Ignored.Clear(); s.Ignored.UnionWith(now); }
            if (session == s) Save();
        }
        bool Unwanted(Session s, string user) { lock (gate) return user != null && s.Ignored.Contains(user); }

        string DirectRoom(Session s, string peer)
        {
            lock (gate) { var known = s.Direct.LastOrDefault(d => d.Value == peer).Key; if (known != null) return known; }
            var id = Str(Call(s.Server, s.Token, "POST", "/createRoom", new Json { { "preset", "trusted_private_chat" }, { "visibility", "private" }, { "is_direct", true }, { "invite", new[] { peer } } }, CancellationToken.None), "room_id"); if (string.IsNullOrEmpty(id)) throw new Exception("the server didn't make a private room");
            if (Encrypted(id)) { Call(s.Server, s.Token, "POST", RoomPath(id) + "/leave", new Json(), CancellationToken.None); throw new MatrixError(400, "", "your server encrypts private rooms, which this app can't do yet", 0); }
            Remember(s, id, peer); return id;
        }

        void Remember(Session s, string room, string peer)
        {
            lock (gate) { s.Direct[room] = peer; if (waiting != null) waiting.Cancel(); }   // listen there as well, right away
            if (session == s) Save();
            // So other Matrix apps also list it under people. Nothing depends on it.
            try { var path = "/user/" + Uri.EscapeDataString(s.User) + "/account_data/m.direct"; Json all; try { all = Call(s.Server, s.Token, "GET", path, null, CancellationToken.None); } catch (MatrixError e) when (e.Status == 404) { all = new Json(); } all[peer] = List(all, peer).Concat(new object[] { room }).Distinct().ToArray(); Call(s.Server, s.Token, "PUT", path, all, CancellationToken.None); } catch (Exception) { }
        }
        void Forget(Session s, string room) { lock (gate) if (!s.Direct.Remove(room)) return; if (session == s) Save(); }

        static Json Nothing { get { return new Json { { "types", new string[0] } }; } }
        // Nothing either, but different every time: servers repeat their last answer for minutes when a first /sync asks exactly the same, without what you joined or missed since.
        static Json NothingNew { get { return new Json { { "types", new string[0] }, { "not_types", new[] { Guid.NewGuid().ToString("N") } } }; } }

        // Invitations come on a line of their own, because the other one only asks about rooms we know.
        void InviteLoop(Session s, CancellationToken stop)
        {
            var filter = Uri.EscapeDataString(MiniJson.Write(new Json { { "presence", NothingNew }, { "account_data", Nothing }, { "room", new Json { { "timeline", Nothing }, { "state", Nothing }, { "ephemeral", Nothing }, { "account_data", Nothing } } } }));
            string since = null; int wait = 1000; var open = new Dictionary<string, Json>();
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var asked = DateTime.UtcNow; var r = Call(s.Server, s.Token, "GET", "/sync?filter=" + filter + (since == null ? "&timeout=0" : "&timeout=30000&since=" + Uri.EscapeDataString(since)), null, stop);
                    var next = Str(r, "next_batch"); if (next == null) throw new Exception(); var rooms = Obj(r, "rooms"); foreach (var gone in Obj(rooms, "leave").Keys) open.Remove(gone); foreach (var i in Obj(rooms, "invite")) if (open.Count < 50 && i.Value is Json) open[i.Key] = (Json)i.Value;
                    foreach (var i in open.ToArray()) if (Invited(s, i.Key, i.Value)) open.Remove(i.Key);
                    bool idle = next == since; since = next; wait = 1000; if (idle && (DateTime.UtcNow - asked).TotalSeconds < 1) stop.WaitHandle.WaitOne(1000);
                }
                catch (Exception e) { if (stop.IsCancellationRequested || e is MatrixError && ((MatrixError)e).Status == 401) return; stop.WaitHandle.WaitOne(wait); wait = Math.Min(wait * 2, 30000); }
            }
        }

        // Only private talks, and only from people who are in the room with you. Everything else is left for you to answer elsewhere. False = look again later.
        bool Invited(Session s, string id, Json invite)
        {
            var all = List(Obj(invite, "invite_state"), "events").OfType<Json>().ToArray(); var me = all.LastOrDefault(e => Str(e, "type") == "m.room.member" && Str(e, "state_key") == s.User); object direct = me == null ? null : Get(Obj(me, "content"), "is_direct"); if (!(direct is bool) || !(bool)direct) return true;
            var peer = Str(me, "sender"); lock (gate) { if (s.Direct.ContainsKey(id)) return true; if (peer == null || peer == s.User || !people.Contains(peer) || s.Ignored.Contains(peer)) return false; if (s.Direct.Count >= 200) return true; }
            try
            {
                if (!all.Any(e => Str(e, "type") == "m.room.encryption")) { Call(s.Server, s.Token, "POST", "/join/" + Uri.EscapeDataString(id), new Json(), CancellationToken.None); if (!Encrypted(id)) { Remember(s, id, peer); return true; } Call(s.Server, s.Token, "POST", RoomPath(id) + "/leave", new Json(), CancellationToken.None); }
                Note(NameOf(peer) + " wants to whisper from an app that encrypts it, which can't be shown here. Answer in that app, or whisper to them from here.");
            }
            catch (MatrixError e) when (e.Status < 500 && e.Status != 429 && e.Status != 401) { }   // taken back in the meantime
            return true;
        }

        void Whispered(Json room, string id, string peer, Session s, bool old, List<KeyValuePair<double, Message>> into, HashSet<string> seen)
        {
            foreach (var e in List(Obj(room, "timeline"), "events").OfType<Json>())
            {
                if (!seen.Add(Str(e, "event_id") ?? Guid.NewGuid().ToString())) continue; if (seen.Count > 5000) seen.Clear();
                if (e.ContainsKey("state_key")) { var how = Str(Obj(e, "content"), "membership"); if (!old && Str(e, "type") == "m.room.member" && Str(e, "state_key") == peer && (how == "leave" || how == "ban")) Forget(s, id); continue; }
                var from = Str(e, "sender"); if (from != peer && from != s.User) continue;   // whoever else got in there isn't who you think you're talking to
                var m = Mine(e) ? null : Read(e, s, old); if (m == null) continue; m.Whisper = NameOf(peer); m.Plan = null; into.Add(new KeyValuePair<double, Message>(Num(e, "origin_server_ts"), m));
            }
        }

        // ---- Receiving

        void StopSync() { lock (gate) { if (syncing != null) syncing.Cancel(); syncing = null; names.Clear(); likes.Clear(); people.Clear(); } }

        void StartSync()
        {
            StopSync();
            var s = session;
            if (s == null || s.Room == null) { RoomName = null; RoomOpen = false; if (s != null) Status = "Signed in. Create or join a room."; return; }
            var c = new CancellationTokenSource(); syncing = c; var room = s.Room; var known = Info(room); RoomName = known == null ? null : known.Name; RoomOpen = known != null && known.Open; Status = "Connecting...";
            new Thread(() => SyncLoop(s, room, c.Token)) { IsBackground = true }.Start();
        }

        void SyncLoop(Session s, string room, CancellationToken stop)
        {
            var fresh = NothingNew; Func<string[], string> filter = which => Uri.EscapeDataString(MiniJson.Write(new Json { { "presence", fresh }, { "account_data", new Json { { "types", new[] { "m.ignored_user_list" } } } },
                { "room", new Json { { "rooms", which }, { "ephemeral", Nothing }, { "account_data", Nothing }, { "timeline", new Json { { "limit", 30 } } }, { "state", new Json { { "lazy_load_members", true } } } } } }));
            string since = null; int wait = 1000; var known = new HashSet<string>(); var seen = new HashSet<string>();
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var asked = DateTime.UtcNow; KeyValuePair<string, string>[] direct; CancellationTokenSource poll; lock (gate) { direct = s.Direct.ToArray(); waiting = poll = CancellationTokenSource.CreateLinkedTokenSource(stop); }
                    // What was said in a new private room before we started listening there.
                    if (since == null) known.UnionWith(direct.Select(d => d.Key));
                    foreach (var d in direct.Where(d => !known.Contains(d.Key)))
                    {
                        Json past; try { past = Call(s.Server, s.Token, "GET", RoomPath(d.Key) + "/messages?dir=b&limit=30", null, stop); } catch (MatrixError e) when (e.Status == 403 || e.Status == 404) { past = new Json(); }
                        known.Add(d.Key); var first = new List<KeyValuePair<double, Message>>(); Whispered(new Json { { "timeline", new Json { { "events", Enumerable.Reverse(List(past, "chunk")).ToArray() } } } }, d.Key, d.Value, s, false, first, seen); lock (raising) foreach (var m in first) if (!m.Value.Own && !stop.IsCancellationRequested) Raise(m.Value);   // yours are already on the screen
                    }
                    Json r; try { r = Call(s.Server, s.Token, "GET", "/sync?filter=" + filter(new[] { room }.Concat(direct.Select(d => d.Key)).ToArray()) + (since == null ? "&timeout=0" : "&timeout=30000&since=" + Uri.EscapeDataString(since)), null, poll.Token); }
                    catch (Exception) when (poll.IsCancellationRequested && !stop.IsCancellationRequested) { continue; }   // a private room was added
                    if (stop.IsCancellationRequested) return;
                    var next = Str(r, "next_batch"); if (next == null) throw new Exception("the server sent an odd answer");   // starting over would repeat the history
                    HearIgnored(s, r); bool untold; lock (gate) untold = s.Untold.Count > 0; if (untold && DateTime.UtcNow > tellAfter) new Thread(() => TellIgnored(s)) { IsBackground = true }.Start();
                    var rooms = Obj(r, "rooms");
                    if (Obj(rooms, "leave").ContainsKey(room))
                    {
                        lock (raising) { if (stop.IsCancellationRequested) return; Gone(s, room); Note("You are no longer in this room."); } return;
                    }
                    if (since == null) LoadPeople(s, room, stop); var found = new List<KeyValuePair<double, Message>>(); bool idle = next == since;
                    lock (raising)
                    {
                        if (stop.IsCancellationRequested) return; Handle(Obj(Obj(rooms, "join"), room), s, since == null, found);
                        foreach (var d in direct) if (Obj(rooms, "leave").ContainsKey(d.Key)) Forget(s, d.Key); else Whispered(Obj(Obj(rooms, "join"), d.Key), d.Key, d.Value, s, since == null, found, seen);
                        foreach (var m in since == null ? found.OrderBy(m => m.Key) : (IEnumerable<KeyValuePair<double, Message>>)found) Raise(m.Value);
                        if (since == null) new Thread(() => InviteLoop(s, stop)) { IsBackground = true }.Start();
                        since = next; wait = 1000;
                        Status = "Connected" + (RoomName == null ? "" : " to " + RoomName);
                    }
                    if (idle && (DateTime.UtcNow - asked).TotalSeconds < 1) stop.WaitHandle.WaitOne(1000);   // a server that doesn't wait for news must not keep us busy
                }
                catch (MatrixError e)
                {
                    if (stop.IsCancellationRequested) return;
                    if (e.Status == 401) { StopSync(); session = null; Save(); Status = "Not signed in"; Note("Your login has expired. Open Sidequip to sign in again."); return; }
                    Status = "Reconnecting (" + e.Message + ")"; stop.WaitHandle.WaitOne(Math.Max(wait, e.RetryMs)); wait = Math.Min(wait * 2, 30000);
                }
                catch (Exception e)
                {
                    if (stop.IsCancellationRequested) return;
                    Status = "Reconnecting (" + Friendly(e) + ")"; stop.WaitHandle.WaitOne(wait); wait = Math.Min(wait * 2, 30000);
                }
            }
        }

        // Everyone, also those who haven't said anything yet.
        void LoadPeople(Session s, string room, CancellationToken stop)
        {
            Json all; try { all = Obj(Call(s.Server, s.Token, "GET", RoomPath(room) + "/joined_members", null, stop), "joined"); } catch (MatrixError e) when (e.Status < 500 && e.Status != 429 && e.Status != 401) { return; }
            lock (gate) if (!stop.IsCancellationRequested) foreach (var p in all) { people.Add(p.Key); SetName(p.Key, Str(p.Value as Json, "display_name")); }
        }
        void SetName(string user, string name) { var n = CleanName(name); if (n == "") { names.Remove(user); likes.Remove(user); } else { names[user] = n; likes[user] = Alike(n); } }

        bool Mine(Json e) { var txn = Str(Obj(e, "unsigned"), "transaction_id"); lock (gate) return txn != null && sent.Remove(txn); }   // already shown when it was typed

        void Handle(Json room, Session s, bool old, List<KeyValuePair<double, Message>> into)
        {
            foreach (var e in List(Obj(room, "state"), "events").OfType<Json>()) State(e);
            foreach (var e in List(Obj(room, "timeline"), "events").OfType<Json>())
            {
                if (e.ContainsKey("state_key")) { State(e); continue; }
                var m = Mine(e) ? null : Read(e, s, old); if (m != null) into.Add(new KeyValuePair<double, Message>(Num(e, "origin_server_ts"), m));
            }
        }

        // Null when there is nothing to show.
        Message Read(Json e, Session s, bool old)
        {
            if (Unwanted(s, Str(e, "sender"))) return null;
            var type = Str(e, "type"); var c = Obj(e, "content"); bool sticker = type == "m.sticker";
            if (type != "m.room.message" && !sticker) return null;
            if (Str(Obj(c, "m.relates_to"), "rel_type") == "m.replace") return null;   // edit of an earlier message
            var m = new Message { Id = Str(e, "event_id"), From = Str(e, "sender"), Name = NameOf(Str(e, "sender") ?? "?"), Own = Str(e, "sender") == s.User, Old = old, Text = Body(c) };
            var kind = Str(c, "msgtype"); bool video = kind == "m.video"; var info = Obj(c, "info");
            var url = video ? Str(info, "thumbnail_url") : kind == "m.image" || sticker ? Str(c, "url") : null;
            if (url != null)
            {
                var size = video && Obj(info, "thumbnail_info").Count > 0 ? Obj(info, "thumbnail_info") : info; var file = Str(c, "filename"); var body = Str(c, "body") ?? "";
                m.Picture = new Picture { Url = url, Video = video, Name = Clean(file ?? body, 80), W = Num(size, "w"), H = Num(size, "h") };
                m.Text = file != null && file != body ? Clean(body, 600) : "";   // a caption, when there is one
            }
            var mime = (Str(info, "mimetype") ?? "").ToLowerInvariant(); if (Str(c, "url") != null && (video || kind == "m.audio" || kind == "m.file" && (mime.StartsWith("audio/") || mime.StartsWith("video/"))))
            {
                var named = Str(c, "filename"); var said = Str(c, "body") ?? ""; m.Clip = new Clip { Url = Str(c, "url"), Video = video || mime.StartsWith("video/"), Mime = mime, Length = Math.Max(0, Math.Min(86400, Num(info, "duration") / 1000)), Name = c.ContainsKey("org.matrix.msc3245.voice") ? "Voice message" : Clean(named ?? said, 80), Said = named != null && named != said ? Clean(said, 600) : "" };
            }
            var bundle = c.ContainsKey("gamechat.gallery") ? ReadBundle(Obj(c, "gamechat.gallery")) : null; if (bundle != null) { Bundle.Tell(m, bundle); return m; }
            var plan = Obj(c, "gamechat.plan"); DateTime when; var what = Clean(Str(plan, "name") ?? "", 60);
            if (what != "" && DateTime.TryParseExact(Str(plan, "time"), "yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out when) && when > DateTime.UtcNow && when < DateTime.UtcNow.AddDays(30)) Widget.Tell(m, what, when);
            return m.Text == "" && m.Picture == null ? null : m;
        }

        void State(Json e)
        {
            var c = Obj(e, "content");
            switch (Str(e, "type"))
            {
                case "m.room.member": var who = Str(e, "state_key") ?? ""; var how = Str(c, "membership"); lock (gate) { if (how == "leave" || how == "ban") people.Remove(who); else { SetName(who, Str(c, "displayname")); if (how == "join") people.Add(who); } } break;
                case "m.room.name": RoomName = Clean(Str(c, "name") ?? "", 60); if (RoomName == "") RoomName = null; var named = Info(Room); if (named != null && RoomName != null) named.Name = RoomName; break;
                case "m.room.join_rules": RoomOpen = Str(c, "join_rule") == "public"; var ruled = Info(Room); if (ruled != null) ruled.Open = RoomOpen; break;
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
            s = Regex.Replace(s, @"[\p{Cc}\p{Zl}\p{Zp}]+", " ");
            s = Regex.Replace(s, @"[\u00AD\u061C\u180E\u200B\u200E\u200F\u202A-\u202E\u2060-\u206F\uFEFF]", "");   // invisible or changes the direction of what follows
            s = Regex.Replace(s, @"(\p{M}{4})\p{M}+", "$1").Trim();   // piles of accents that would cover other lines
            return s.Length > max ? s.Substring(0, char.IsHighSurrogate(s[max - 1]) ? max - 1 : max) + "..." : s;
        }

        // Letters that show as nothing would make a message look like it has no sender.
        static string CleanName(string s) { return Clean(Regex.Replace(s ?? "", @"[\u115F\u1160\u2800\u3164\uFFA0]|\uDB40[\uDC00-\uDFFF]", ""), 32); }
        static string Alike(string s) { return Regex.Replace(s.Normalize(NormalizationForm.FormKC), @"[\s\p{P}\p{Cf}]+", "").ToUpperInvariant(); }

        public string NameOf(string user)
        {
            string n; int colon = user.IndexOf(':'); var plain = user.StartsWith("@") && colon > 1 ? user.Substring(1, colon - 1) : user;
            lock (gate)
            {
                if (!names.TryGetValue(user, out n)) n = plain;
                if (user == User) return n;
                // Two people with the same name, or a name that pretends to be an address: say who it really is.
                var like = Alike(n); if (n.Contains('@') || likes.Any(o => o.Key != user && o.Value == like)) n += " (" + Clean(user, 80) + ")";
            }
            return n;
        }

        void Raise(Message m) { var h = Received; if (h != null) h(m); }
        void Note(string text) { Raise(new Message { Text = text }); }

        // ---- HTTP and JSON helpers

        Json Api(string method, string path, Json body)
        {
            var s = session; if (s == null) throw new Exception("Please sign in first.");
            return Call(s.Server, s.Token, method, path, body, CancellationToken.None);
        }

        string Upload(Session s, Picture p)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, s.Server + "/_matrix/media/v3/upload?filename=" + Uri.EscapeDataString(p.Name)); req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + s.Token);
            req.Content = new ByteArrayContent(p.Data); req.Content.Headers.TryAddWithoutValidation("Content-Type", p.Mime);
            return Str(Answer(req, CancellationToken.None), "content_uri") ?? throw new Exception("the server didn't keep the picture");
        }

        Json Call(string server, string token, string method, string path, Json body, CancellationToken cancel)
        {
            var req = new HttpRequestMessage(new HttpMethod(method), server + "/_matrix/client/v3" + path);
            if (token != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            if (body != null) req.Content = new StringContent(MiniJson.Write(body), Encoding.UTF8, "application/json");
            return Answer(req, cancel);
        }

        Json Answer(HttpRequestMessage req, CancellationToken cancel)
        {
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
