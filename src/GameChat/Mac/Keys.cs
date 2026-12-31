using System;
using System.Collections.Generic;
using System.Linq;

namespace GameChat.Mac
{
    // Which key is which. Everything else in the app knows keys by their Windows numbers.
    internal class Keys
    {
        public delegate string Writer(int code, int with);   // what a key writes with Shift 2, CapsLock 4 and Option 8, without waiting for accents. Command is 1
        public const int Command = 0x37, RightCommand = 0x36, Shift = 0x38, RightShift = 0x3C, Option = 0x3A, RightOption = 0x3D, Control = 0x3B, RightControl = 0x3E, CapsLock = 0x39;
        const string letters = "\u0000A\u0001S\u0002D\u0003F\u0004H\u0005G\u0006Z\u0007X\u0008C\u0009V\u000BB\u000CQ\u000DW\u000EE\u000FR\u0010Y\u0011T\u001FO\u0020U\u0022I\u0023P\u0025L\u0026J\u0028K\u002DN\u002EM";
        static readonly Dictionary<int, int> places = new Dictionary<int, int>
        {
            { 0x12, '1' }, { 0x13, '2' }, { 0x14, '3' }, { 0x15, '4' }, { 0x17, '5' }, { 0x16, '6' }, { 0x1A, '7' }, { 0x1C, '8' }, { 0x19, '9' }, { 0x1D, '0' },
            { 0x0A, 0xE2 }, { 0x32, 0xC0 }, { 0x18, 0xBB }, { 0x1B, 0xBD }, { 0x21, 0xDB }, { 0x1E, 0xDD }, { 0x2A, 0xDC }, { 0x29, 0xBA }, { 0x27, 0xDE }, { 0x2B, 0xBC }, { 0x2F, 0xBE }, { 0x2C, 0xBF },
            { 0x24, 0x0D }, { 0x4C, 0x0D }, { 0x30, 0x09 }, { 0x31, 0x20 }, { 0x33, 0x08 }, { 0x35, 0x1B }, { 0x72, 0x2D }, { 0x73, 0x24 }, { 0x74, 0x21 }, { 0x75, 0x2E }, { 0x77, 0x23 }, { 0x79, 0x22 }, { 0x7B, 0x25 }, { 0x7C, 0x27 }, { 0x7D, 0x28 }, { 0x7E, 0x26 },
            { 0x7A, 0x70 }, { 0x78, 0x71 }, { 0x63, 0x72 }, { 0x76, 0x73 }, { 0x60, 0x74 }, { 0x61, 0x75 }, { 0x62, 0x76 }, { 0x64, 0x77 }, { 0x65, 0x78 }, { 0x6D, 0x79 }, { 0x67, 0x7A }, { 0x6F, 0x7B }, { 0x69, 0x7C }, { 0x6B, 0x7D }, { 0x71, 0x7E }, { 0x6A, 0x7F }, { 0x40, 0x80 }, { 0x4F, 0x81 }, { 0x50, 0x82 }, { 0x5A, 0x83 },
            { 0x52, 0x60 }, { 0x53, 0x61 }, { 0x54, 0x62 }, { 0x55, 0x63 }, { 0x56, 0x64 }, { 0x57, 0x65 }, { 0x58, 0x66 }, { 0x59, 0x67 }, { 0x5B, 0x68 }, { 0x5C, 0x69 }, { 0x41, 0x6E }, { 0x43, 0x6A }, { 0x45, 0x6B }, { 0x4E, 0x6D }, { 0x4B, 0x6F }
        };
        readonly Dictionary<int, int> to = new Dictionary<int, int>(), back = new Dictionary<int, int>(); Writer write;

        // European keyboards swap the codes of the key above Tab and the one next to the left Shift.
        public Keys(Writer write, bool european) { Read(write, european); }
        public void Read(Writer write, bool european)
        {
            this.write = write; to.Clear(); back.Clear(); foreach (var p in places) to[p.Key] = p.Value; if (european) { to[0x0A] = 0xC0; to[0x32] = 0xE2; }
            // Letters go by what is printed on them, which another layout can put on any key.
            var plain = new HashSet<int>(); var spots = Enumerable.Range(0, letters.Length / 2).ToDictionary(i => (int)letters[i * 2], i => (int)letters[i * 2 + 1]);
            foreach (var c in spots.Keys.Concat(new[] { 0x29, 0x27, 0x2B, 0x2F, 0x2C, 0x21, 0x1E, 0x2A })) { int l = Letter(c); if (l != 0 && plain.Add(l)) to[c] = l; }
            foreach (var s in spots) if (!to.ContainsKey(s.Key)) to[s.Key] = plain.Add(s.Value) ? s.Value : 0x100 + s.Key;
            foreach (var t in to.OrderBy(t => t.Key)) if (!back.ContainsKey(t.Value)) back[t.Value] = t.Key;
        }
        int Letter(int c) { foreach (var with in new[] { 0, 1 }) { var s = write(c, with); if (s != null && s.Length == 1 && (s[0] >= 'a' && s[0] <= 'z' || s[0] >= 'A' && s[0] <= 'Z')) return char.ToUpperInvariant(s[0]); } return 0; }

        public int From(int code) { int v; return to.TryGetValue(code, out v) ? v : 0x100 + code; }
        public int Code(int vk) { int c; return back.TryGetValue(vk, out c) ? c : -1; }

        public static readonly Dictionary<string, int> Names = Hotkey.Names.Concat(new[] { "Oem3", "Oem5", "Oem8", "Oem102" }).ToDictionary(n => n, Typing.CodeOf, StringComparer.OrdinalIgnoreCase);
        public static int Place(string name) { int vk; return !Names.TryGetValue(name, out vk) ? 0 : vk == 0xDF ? 0xC0 : vk; }   // left of 1 on every keyboard
        public string Label(string name)
        {
            int vk = Place(name); if (vk == 0 || !name.StartsWith("Oem", StringComparison.OrdinalIgnoreCase)) return name; int c = Code(vk); var s = c < 0 ? null : write(c, 0); if (string.IsNullOrWhiteSpace(s)) return name; return s == "`" ? "` (above Tab)" : s;
        }
    }

    // Typing on a Mac: Command works like Ctrl does elsewhere, and Option writes the extra letters.
    internal class KeyTaker : Typing
    {
        public Keys Keys; public Func<bool> Away = () => false; public Func<IEnumerable<int>> Pressed = () => new int[0]; public Func<bool> Locked = () => false; public Func<int, int, string> Write = (c, w) => ""; public Action Opened = () => { };
        public event Action<int, bool, bool, bool> Hot;   // a key while the chat is closed: number, ctrl, alt, shift
        public Func<int, bool, bool, bool, bool> IsHot = (vk, c, a, s) => false;
        bool taken, lifted; readonly HashSet<int> hidden = new HashSet<int>(), down = new HashSet<int>(); readonly Dictionary<int, int> sent = new Dictionary<int, int>();
        public KeyTaker(Action<Action> post) : base(post) { }

        public bool Busy { get { return taken && !draining; } }
        public bool Open(int chatKey, IntPtr front) { Opened(); sent.Clear(); if (!Start(chatKey, front)) return false; if (lifted) LetUp(); return true; }
        protected override bool Taken { get { return taken; } }
        protected override bool Take() { return taken = true; }
        protected override void Release() { taken = false; }
        protected override IEnumerable<int> Down() { foreach (var c in Pressed()) if (Group(c) < 0) { sent[c] = Keys.From(c); yield return Keys.From(c); } for (int g = 0; g < 3; g++) if (on[g]) yield return mod[g]; }
        protected override bool CapsOn { get { return Locked(); } }
        protected override bool Elsewhere() { return Away(); }
        protected override string Translate(int vk, uint code, bool shift, bool altGr) { return new string(Write((int)code, (shift ? 2 : 0) | (caps ? 4 : 0) | (altGr ? 8 : 0)).Where(c => !char.IsControl(c)).ToArray()); }

        // ---- Shift, Command, Control and Option. A Mac only says which one changed, and which kinds are held now.

        static readonly int[] mod = { LCtrl, RAlt, LShift }; static readonly uint[] flag = { 0x140000, 0x80000, 0x20000 }; readonly bool[] on = new bool[3];
        static int Group(int code) { switch (code) { case Keys.Command: case Keys.RightCommand: case Keys.Control: case Keys.RightControl: return 0; case Keys.Option: case Keys.RightOption: return 1; case Keys.Shift: case Keys.RightShift: return 2; } return -1; }

        // True to hide it from the game.
        public bool Changed(int code, uint flags)
        {
            if (code == Keys.CapsLock) { caps = (flags & 0x10000) != 0; return false; } int k = Group(code); if (k < 0) return false; bool now = (flags & flag[k]) != 0, press = now && down.Add(code); if (!press) down.Remove(code); if (!now) down.RemoveWhere(c => Group(c) == k);
            for (int g = 0; g < 3; g++) { bool is_ = (flags & flag[g]) != 0; if (is_ == on[g]) continue; on[g] = is_; if (taken) OnKey(mod[g], 0, is_); }
            // Command is never hidden, or Command+Tab would hang halfway.
            if (!press) return hidden.Remove(code); if (!Busy || code == Keys.Command || code == Keys.RightCommand || Away()) return false; hidden.Add(code); return true;
        }

        public bool Key(int code, bool press, bool again, uint flags)
        {
            bool command = (flags & 0x100000) != 0, ctrl = (flags & flag[0]) != 0, option = (flags & flag[1]) != 0, shift = (flags & flag[2]) != 0; int vk = Keys.From(code);
            if (!Busy)
            {
                if (press && again && hidden.Contains(code)) return true;
                if (press && !again && !taken && IsHot(vk, ctrl, option, shift)) { hidden.Add(code); lifted = false; if (Hot != null) Hot(vk, ctrl, option, shift); return true; }
            }
            if (!press) { bool ours = hidden.Remove(code); if (ours && !taken) lifted = true; int was; if (sent.TryGetValue(code, out was)) { sent.Remove(code); vk = was; } bool mine = taken && OnKey(vk, (uint)code, false); return ours || mine; }
            if (!taken) return false;
            // The app switcher, Spotlight, force quit and screenshots stay the system's.
            if (command && !swallowed.Contains(vk) && (vk == Tab || vk == 0x20 || vk == Esc || shift && vk >= '3' && vk <= '6')) return false;

            int with = 0, without = 0;   // the way text is edited on a Mac, told the way the rest of the app knows it
            if (vk == chatKey && option) { with = LAlt; without = RAlt; }
            else if (command && (vk == Left || vk == Right)) { vk = vk == Left ? Home : End; without = LCtrl; }
            else if (option && (vk == Left || vk == Right || vk == Back || vk == Delete)) { with = LCtrl; without = RAlt; }
            bool added = with != 0 && mods.Add(with), gone = without != 0 && mods.Remove(without); sent[code] = vk;
            try { return OnKey(vk, (uint)code, true); } finally { if (added) mods.Remove(with); if (gone) mods.Add(without); }
        }
    }
}
