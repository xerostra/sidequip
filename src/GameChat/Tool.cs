using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace GameChat
{
    // Small programs that come with Linux and macOS. Arguments go over one by one, never through a shell.
    public static class Tool
    {
        // What it said, or null when it isn't installed, fails or takes too long.
        public static string Run(string name, int ms, params string[] args) { return Run(name, ms, null, args); }
        public static string Run(string name, int ms, byte[] input, params string[] args)
        {
            var i = new ProcessStartInfo(name) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 }; foreach (var a in args) i.ArgumentList.Add(a); i.Environment["LC_ALL"] = "C.UTF-8";
            try
            {
                using (var p = Process.Start(i))
                {
                    var said = p.StandardOutput.ReadToEndAsync(); p.ErrorDataReceived += delegate { }; p.BeginErrorReadLine();
                    Task.Run(() => { try { if (input != null) p.StandardInput.BaseStream.Write(input, 0, input.Length); p.StandardInput.Close(); } catch (Exception) { } });
                    if (!p.WaitForExit(ms)) { try { p.Kill(true); } catch (Exception) { } return null; } return p.ExitCode == 0 && said.Wait(1000) ? said.Result : null;
                }
            }
            catch (Win32Exception) { return null; } catch (InvalidOperationException) { return null; }
        }
    }

    // Readable only by this user, the way other programs on these systems keep their logins.
    public class PrivateFile : ISecretStore
    {
        readonly string path; public PrivateFile(string path) { this.path = path; }
        public string Load() { return File.Exists(path) ? File.ReadAllText(path) : null; }
        public void Save(string s)
        {
            if (s == null) { File.Delete(path); return; } Directory.CreateDirectory(Path.GetDirectoryName(path)); File.Delete(path + ".new");
            var o = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }; if (!OperatingSystem.IsWindows()) o.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;   // from the first moment
            using (var f = new FileStream(path + ".new", o)) f.Write(Encoding.UTF8.GetBytes(s)); File.Move(path + ".new", path, true);
        }
    }
}
