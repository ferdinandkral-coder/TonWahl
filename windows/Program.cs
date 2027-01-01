using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TonWahl
{
    static class Program
    {
        static readonly string Target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "TonWahl");
        static readonly string Exe = Path.Combine(Target, "TonWahl.exe");
        const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        const string UnKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\TonWahl";

        [STAThread]
        static int Main(string[] a)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 8;
            Application.EnableVisualStyles();
            switch (a.FirstOrDefault())
            {
                case "--agent": return RunAgent();
                case "--install": return Install();
                case "--uninstall": return Elevated("--remove");
                case "--remove": return Remove();
                case "--selftest": return SelfTest(a[1]);
            }
            int r = Elevated("--install");
            if (r == 0) Process.Start(Exe, "--agent"); // ohne Adminrechte, im angemeldeten Benutzer
            return r;
        }

        static int Elevated(string arg)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, arg) { Verb = "runas", UseShellExecute = true })) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show("Zum Installieren für alle Benutzer werden einmalig Administratorrechte gebraucht.", "TonWahl"); return 2;
            }
        }

        static void KillOthers()
        {
            int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcessesByName("TonWahl").Where(p => p.Id != me))
            {
                try { if (string.Equals(p.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(4000); } } catch (Exception) { }
            }
        }

        static int Install()
        {
            var old = Config.Load() ?? new Config { Headset = "JBL", Id = Guid.NewGuid().ToString("N").Substring(0, 12) };
            using (var f = new SetupForm(old))
            {
                if (f.ShowDialog() != DialogResult.OK) return 1;
                try
                {
                    KillOthers();
                    Directory.CreateDirectory(Target);
                    if (!string.Equals(Application.ExecutablePath, Exe, StringComparison.OrdinalIgnoreCase)) File.Copy(Application.ExecutablePath, Exe, true);
                    old.Code = f.Code; old.Headset = f.Headset; old.Save();
                    Directory.CreateDirectory(Config.Data);
                    try { File.Delete(Path.Combine(Config.Data, "state.json")); } catch (Exception) { }
                    // Jeder Benutzer darf den gemeinsamen Zustand schreiben (nicht Programm oder Konfiguration).
                    Process.Start(new ProcessStartInfo("icacls", "\"" + Config.Data + "\" /grant *S-1-5-32-545:(OI)(CI)M /T /Q") { CreateNoWindow = true, UseShellExecute = false }).WaitForExit();
                    using (var k = Registry.LocalMachine.CreateSubKey(RunKey)) k.SetValue("TonWahl", "\"" + Exe + "\" --agent");
                    using (var k = Registry.LocalMachine.CreateSubKey(UnKey))
                    {
                        k.SetValue("DisplayName", "TonWahl"); k.SetValue("DisplayIcon", Exe); k.SetValue("Publisher", "Ferdinand Kral");
                        k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall");
                    }
                }
                catch (Exception e) { MessageBox.Show("Installation fehlgeschlagen:\n" + e.Message, "TonWahl"); return 3; }
            }
            return 0;
        }

        static int Remove()
        {
            KillOthers();
            var t = new Thread(() => { try { Agent.Release(); } catch (Exception) { } }); t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join(5000);
            using (var k = Registry.LocalMachine.OpenSubKey(RunKey, true)) k?.DeleteValue("TonWahl", false);
            Registry.LocalMachine.DeleteSubKeyTree(UnKey, false);
            try { Directory.Delete(Config.Dir, true); } catch (Exception) { }
            MessageBox.Show("TonWahl wurde entfernt.", "TonWahl");
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & del /q \"" + Exe + "\" & rmdir \"" + Target + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            return 0;
        }

        static int RunAgent()
        {
            var cfg = Config.Load();
            if (cfg == null || !Crypto.Valid(cfg.Code)) { MessageBox.Show("TonWahl ist noch nicht eingerichtet. Bitte TonWahl.exe starten.", "TonWahl"); return 1; }
            bool first;
            using (new Mutex(true, @"Local\TonWahlAgent", out first)) // eine Instanz je Benutzersitzung
            {
                if (!first) return 0;
                var agent = new Agent(cfg);
                var ui = new Control(); ui.CreateControl(); var h = ui.Handle;
                using (var icon = new NotifyIcon { Icon = Draw(true), Visible = true, Text = "TonWahl" })
                {
                    var info = new ToolStripMenuItem("…") { Enabled = false };
                    var menu = new ContextMenuStrip(); menu.Items.Add(info); menu.Items.Add(new ToolStripSeparator());
                    menu.Items.Add("Beenden (hebt Sperre auf)", null, (s, e) => { icon.Visible = false; agent.Stop(); Application.Exit(); });
                    icon.ContextMenuStrip = menu;
                    Icon on = icon.Icon, off = Draw(false);
                    agent.Changed += () =>
                    {
                        try
                        {
                            ui.BeginInvoke((Action)(() =>
                            {
                                var t = (agent.Allowed ? "Ton erlaubt" : "Ton gesperrt") + (agent.HeadsetOn ? ", Kopfhörer verbunden" : "") + (agent.Online ? "" : " (offline)");
                                info.Text = t; icon.Text = "TonWahl: " + t; icon.Icon = agent.Allowed ? on : off;
                            }));
                        }
                        catch (InvalidOperationException) { }
                    };
                    agent.Start();
                    Application.Run();
                }
            }
            return 0;
        }

        static Icon Draw(bool ok)
        {
            using (var b = new Bitmap(32, 32)) using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var c = ok ? Color.FromArgb(46, 196, 132) : Color.FromArgb(232, 93, 76);
                using (var p = new Pen(c, 4)) g.DrawArc(p, 5, 5, 22, 24, 180, 180);
                using (var br = new SolidBrush(c)) { g.FillRectangle(br, 3, 16, 7, 12); g.FillRectangle(br, 22, 16, 7, 12); }
                return Icon.FromHandle(b.GetHicon());
            }
        }

        /// <summary>Für GitHub Actions: prüft COM-Aufrufe und Verschlüsselung auf echtem Windows.</summary>
        static int SelfTest(string log)
        {
            try
            {
                var c = new Crypto("ABCD-EFGH-JKMN-PQRS"); var s = "Prüfung äöü";
                if (c.Decrypt(c.Encrypt(s)) != s) throw new Exception("Crypto");
                string r = "Topic " + c.Topic + "\n"; Exception err = null;
                var t = new Thread(() =>
                {
                    try { foreach (var e in Audio.List()) { bool m = Audio.IsMuted(e); r += e.Name + " | " + e.State + " | stumm=" + m + " | bt=" + Audio.Bluetooth(e, false) + "\n"; } Agent.Release(); }
                    catch (Exception e) { err = e; }
                });
                t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join();
                if (err != null) throw err;
                File.WriteAllText(log, r + "OK"); return 0;
            }
            catch (Exception e) { File.WriteAllText(log, e.ToString()); return 1; }
        }
    }

    sealed class SetupForm : Form
    {
        readonly TextBox code, head;
        public string Code => Crypto.Normalize(code.Text);
        public string Headset => head.Text.Trim();
        public SetupForm(Config c)
        {
            Text = "TonWahl einrichten"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            var p = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Padding = new Padding(16) };
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.Controls.Add(new Label { Text = "Code aus der Handy-App:", AutoSize = true });
            p.Controls.Add(code = new TextBox { Width = 340, Text = c.Code ?? "", CharacterCasing = CharacterCasing.Upper });
            p.Controls.Add(new Label { Text = "Name des Kopfhörers enthält:", AutoSize = true, Margin = new Padding(3, 12, 3, 0) });
            p.Controls.Add(head = new TextBox { Width = 340, Text = c.Headset });
            var b = new Button { Text = "Für alle Benutzer installieren", AutoSize = true, Margin = new Padding(3, 16, 3, 3) };
            b.Click += (s, e) =>
            {
                if (!Crypto.Valid(code.Text)) { MessageBox.Show("Der Code hat 16 Zeichen und steht in der App unter „Code für PC und Laptop“.", "TonWahl"); return; }
                if (Headset.Length < 2) { MessageBox.Show("Bitte einen Teil des Kopfhörernamens eingeben, z. B. JBL.", "TonWahl"); return; }
                DialogResult = DialogResult.OK;
            };
            p.Controls.Add(b); Controls.Add(p); AcceptButton = b;
        }
    }
}
