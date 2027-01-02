using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameChat
{
    public class Update { public Version Version; public string Url, File, Hash; public long Size; }

    // Finds a newer version among the releases, fetches it and puts it in place of this one.
    // Every release has a list of its files, signed with a key that isn't on GitHub. What isn't on it is never used.
    public class Updater
    {
        public const string List = "Timpa-update.txt", Work = ".timpa-update"; const int Most = 500 * 1024 * 1024;
        readonly string feed, key, file, folder, program; readonly Version now; readonly HttpClient http;
        string Old { get { return Path.Combine(folder, Work, "old"); } } string Fresh { get { return Path.Combine(folder, Work, "new"); } }

        // file = the download for this system, program = the name of what to start in it
        public Updater(string feed, string key, Version now, string file, string folder, string program)
        {
            this.feed = feed; this.key = key; this.now = now; this.file = file; this.folder = folder; this.program = program;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 8 * 1024 * 1024 }; http.DefaultRequestHeaders.UserAgent.ParseAdd("Timpa");
        }

        // ---- The signed list: the signature, then the version, then a line for each file: name, size, SHA-256

        public static string Sign(string list, ECDsa with) { return Convert.ToBase64String(with.SignData(Encoding.UTF8.GetBytes(list), HashAlgorithmName.SHA256)) + "\n" + list; }

        // Null when it isn't signed with this key, or doesn't have this file.
        public static Update Read(string text, string key, string file)
        {
            int cut = text.IndexOf('\n'); if (cut < 0) return null; var list = text.Substring(cut + 1);
            try
            {
                using (var k = ECDsa.Create()) { k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _); if (!k.VerifyData(Encoding.UTF8.GetBytes(list), Convert.FromBase64String(text.Substring(0, cut).Trim()), HashAlgorithmName.SHA256)) return null; }
            }
            catch (Exception e) when (e is FormatException || e is CryptographicException) { return null; }
            var lines = list.Split('\n'); var version = Number(lines[0]); if (version == null) return null;
            foreach (var l in lines.Skip(1)) { var p = l.Split(' '); long size; if (p.Length == 3 && p[0] == file && long.TryParse(p[1], out size) && size > 0 && size <= Most) return new Update { Version = version, File = file, Size = size, Hash = p[2] }; }
            return null;
        }

        public static Version Number(string s) { var m = Regex.Match(s ?? "", @"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})$"); return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null; }

        // ---- Looking. Null when this is the newest. Early versions count, which is why it isn't GitHub's "latest".

        public async Task<Update> Look()
        {
            var all = MiniJson.Read("{\"all\":" + await http.GetStringAsync(feed + "?per_page=20") + "}"); object o;
            var newer = new List<KeyValuePair<Version, Dictionary<string, string>>>();
            foreach (var r in ((all.TryGetValue("all", out o) ? o as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>())
            {
                var v = Number(r.TryGetValue("tag_name", out o) ? o as string : null); if (v == null || v <= now || r.TryGetValue("draft", out o) && o is true) continue;
                var files = new Dictionary<string, string>();
                foreach (var a in ((r.TryGetValue("assets", out o) ? o as object[] : null) ?? new object[0]).OfType<Dictionary<string, object>>()) { object n, u; if (a.TryGetValue("name", out n) && a.TryGetValue("browser_download_url", out u) && n is string && u is string) files[(string)n] = (string)u; }
                if (files.ContainsKey(List) && files.ContainsKey(file)) newer.Add(new KeyValuePair<Version, Dictionary<string, string>>(v, files));
            }
            // One that isn't signed right is passed over, not reported: nothing in it can be trusted, also not its number.
            foreach (var r in newer.OrderByDescending(x => x.Key)) { var u = Read(await http.GetStringAsync(r.Value[List]), key, file); if (u != null && u.Version == r.Key) { u.Url = r.Value[file]; return u; } }
            return null;
        }

        // ---- Fetching, next to this version so that putting it in place is only renaming.

        static readonly object gate = new object(); static bool busy;

        // UnauthorizedAccessException when this folder can't be changed.
        public async Task Fetch(Update u, Action<double> progress)
        {
            var work = Path.Combine(folder, Work); lock (gate) busy = true;
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work); var pack = Path.Combine(work, u.File); var probe = Path.Combine(folder, Work + "-try"); File.WriteAllText(probe, ""); File.Delete(probe);
            try
            {
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    using (var r = await http.GetAsync(u.Url, HttpCompletionOption.ResponseHeadersRead))
                    using (var to = File.Create(pack))
                    {
                        r.EnsureSuccessStatusCode(); var b = new byte[128 * 1024]; long got = 0;
                        using (var from = await r.Content.ReadAsStreamAsync()) while (true)
                        {
                            int n; using (var stuck = new CancellationTokenSource(TimeSpan.FromSeconds(30))) n = await from.ReadAsync(b, stuck.Token);
                            if (n == 0) break; got += n; if (got > u.Size) throw Wrong();
                            hash.AppendData(b, 0, n); await to.WriteAsync(b.AsMemory(0, n)); if (progress != null) progress((double)got / u.Size);
                        }
                        if (got != u.Size) throw Wrong();
                    }
                    if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), u.Hash, StringComparison.OrdinalIgnoreCase)) throw Wrong();
                }
                Directory.CreateDirectory(Fresh);
                await Task.Run(() => { if (pack.EndsWith(".zip")) ZipFile.ExtractToDirectory(pack, Fresh); else using (var s = new GZipStream(File.OpenRead(pack), CompressionMode.Decompress)) TarFile.ExtractToDirectory(s, Fresh, false); File.Delete(pack); });
                if (!File.Exists(Path.Combine(Inside(), program))) throw Wrong();
            }
            catch { try { Directory.Delete(work, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } throw; }
        }

        static Exception Wrong() { return new InvalidDataException("The download isn't what it should be, so it wasn't used."); }
        string Inside() { return File.Exists(Path.Combine(Fresh, program)) ? Fresh : Directory.GetDirectories(Fresh).FirstOrDefault() ?? Fresh; }   // everything is in one folder

        // ---- Swapping. A running program can't be overwritten on Windows, but it can be renamed.

        // The program itself goes last. So as long as it isn't in the old folder, the swap didn't finish.
        public void Swap()
        {
            var inside = Inside(); Directory.CreateDirectory(Old);
            try
            {
                foreach (var f in Directory.GetFiles(inside, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(inside, f)).OrderBy(f => f == program))
                {
                    var here = Path.Combine(folder, f); var old = Path.Combine(Old, f); Directory.CreateDirectory(Path.GetDirectoryName(old)); Directory.CreateDirectory(Path.GetDirectoryName(here));
                    if (File.Exists(here)) File.Move(here, old); File.Move(Path.Combine(inside, f), here);
                }
            }
            catch { Restore(folder); throw; }
        }

        // Puts back whatever was moved away.
        public static void Restore(string folder)
        {
            var old = Path.Combine(folder, Work, "old"); if (!Directory.Exists(old)) return;
            foreach (var f in Directory.GetFiles(old, "*", SearchOption.AllDirectories)) File.Move(f, Path.Combine(folder, Path.GetRelativePath(old, f)), true);
        }

        // At every start: what was left behind is removed, and a swap the power went out on is undone.
        public static void Tidy(string folder, string program)
        {
            var work = Path.Combine(folder, Work); if (!Directory.Exists(work)) return;
            try { if (!File.Exists(Path.Combine(work, "old", program))) Restore(folder); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return; }
            // The version before this one may still be closing.
            Task.Run(async () => { for (int i = 0; i < 15; i++) { await Task.Delay(1000); lock (gate) { if (busy) return; try { Directory.Delete(work, true); return; } catch (DirectoryNotFoundException) { return; } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } } } });
        }
    }
}
