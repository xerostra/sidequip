using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace GameChat
{
    // Looks for a new version once after every start, and says so. Nothing is fetched or changed until you ask.
    public class Updates
    {
        static string Built(string name) { return typeof(Updates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Where(a => a.Key == name).Select(a => a.Value).FirstOrDefault() ?? ""; }
        public static Version Now { get { var v = typeof(Updates).Assembly.GetName().Version; return new Version(v.Major, v.Minor, v.Build); } }
        public static string Program { get { return OperatingSystem.IsWindows() ? "Timpa.exe" : "Timpa"; } }
        static string File { get { return OperatingSystem.IsWindows() ? "Timpa-windows.zip" : OperatingSystem.IsLinux() ? "Timpa-linux.tar.gz" : RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "Timpa-mac-apple-chip.tar.gz" : "Timpa-mac-intel.tar.gz"; } }
        // A copy someone built themselves, without the key or under another name, is theirs to keep up to date.
        public static bool Possible { get { return Built("UpdateKey") != "" && string.Equals(Path.GetFileName(Environment.ProcessPath), Program, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); } }
        // A Mac would ask for its permissions all over again, so there you fetch it yourself.
        static bool Swaps { get { return !OperatingSystem.IsMacOS(); } }

        readonly Config cfg; readonly Updater updater; bool answered, looking, working;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        public Update Found; public string Words = ""; public string Button = ""; public bool Busy { get { return working; } }
        public event Action Changed;

        public Updates(Config cfg)
        {
            this.cfg = cfg; updater = new Updater(Built("UpdateFeed"), Built("UpdateKey"), Now, File, AppContext.BaseDirectory, Program);
            timer.Tick += delegate { timer.Interval = TimeSpan.FromMinutes(10); if (answered) timer.Stop(); else if (cfg.Updates) _ = Look();   /* again later when there was no connection */ };
        }
        public void Begin() { timer.Start(); }

        // What came of it, in words. Only shown when you asked.
        public async Task<string> Look()
        {
            if (Found != null) return ""; if (looking) return "Already looking."; looking = true;
            try
            {
                var u = await Task.Run(updater.Look); answered = true; if (u == null) return "You have the newest version.";
                Found = u; Say("Timpa " + u.Version + " is ready", Swaps ? "Update" : "Download"); return "";
            }
            catch (Exception e) { return "Couldn't look for a new version: " + Matrix.Friendly(e) + "."; }
            finally { looking = false; }
        }

        void Say(string words, string button) { Words = words; Button = button; if (Changed != null) Changed(); }
        // Made from the signed number, not from what the server says.
        public void Page() { Process.Start(new ProcessStartInfo("https://github.com/xerostra/project-timpa/releases/tag/v" + Found.Version) { UseShellExecute = true }); }

        bool byHand;
        public async void Start()
        {
            if (Found == null || working) return; if (!Swaps || byHand) { Page(); return; }
            working = true; bool swapped = false; var folder = AppContext.BaseDirectory; int shown = -1;
            try
            {
                Say("Downloading Timpa " + Found.Version, "Update");
                await Task.Run(() => updater.Fetch(Found, p => { int n = (int)(p * 100); if (n == shown) return; shown = n; Dispatcher.UIThread.Post(() => { if (working && !swapped) Say("Downloading Timpa " + Found.Version + ", " + n + "%", "Update"); }); }));
                swapped = true; Say("Starting Timpa " + Found.Version, "Update");
                await Task.Run(updater.Swap);
                // The new one asks this one to close, as any other version does. If it stops before that, this one stays.
                var start = new ProcessStartInfo(Path.Combine(folder, Program)) { WorkingDirectory = folder }; if (App.Own) { start.ArgumentList.Add("--data"); start.ArgumentList.Add(App.Data); }
                bool gone; try { using (var p = Process.Start(start)) gone = await Task.Run(() => p.WaitForExit(20000)); } catch (System.ComponentModel.Win32Exception) { gone = true; }
                if (gone) { await Task.Run(() => Updater.Restore(folder)); Fail("The new version didn't start, so you still have the one from before."); } else Fail("Quit Timpa and start it again to finish the update.");
            }
            catch (UnauthorizedAccessException) { byHand = true; working = false; Say("Timpa can't change the folder it is in. Download version " + Found.Version + " yourself.", "Download"); }
            catch (Exception e) { Fail("Couldn't update: " + Matrix.Friendly(e).TrimEnd('.') + "."); }
        }
        void Fail(string why) { working = false; Say(why, "Try again"); }
    }
}
