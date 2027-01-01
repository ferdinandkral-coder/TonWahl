using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TonWahl
{
    public sealed class Config
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "TonWahl");
        public static readonly string Data = Path.Combine(Dir, "data");
        static readonly string F = Path.Combine(Dir, "config.json");
        public string Code { get; set; }
        public string Headset { get; set; }
        public string Id { get; set; }
        public static Config Load()
        {
            try { return new JavaScriptSerializer().Deserialize<Config>(File.ReadAllText(F)); } catch (Exception) { return null; }
        }
        public void Save() { Directory.CreateDirectory(Dir); File.WriteAllText(F, new JavaScriptSerializer().Serialize(this)); }
    }

    /// <summary>Läuft in jeder Benutzersitzung. Alle Sitzungen setzen denselben Zustand durch.</summary>
    public sealed class Agent
    {
        // Zwei Server: ntfy.sh zählt pro Internetanschluss und lehnt in geteilten Netzen manchmal ab.
        static readonly string[] Servers = { "https://ntfy.sh/", "https://ntfy.adminforge.de/" };
        static readonly string StateFile = Path.Combine(Config.Data, "state.json");
        static readonly string MutedFile = Path.Combine(Config.Data, "muted.json");
        readonly Config cfg; readonly Crypto crypto;
        readonly HttpClient http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        long ts; bool allowed = true, muteAll = true; int reconnects, failed;
        volatile bool stop, headsetOn; int online;

        public bool Allowed { get { lock (gate) return allowed; } }
        public bool HeadsetOn => headsetOn;
        public bool Online => Volatile.Read(ref online) > 0;
        public event Action Changed;

        public Agent(Config c)
        {
            cfg = c; crypto = new Crypto(c.Code);
            try { Apply(Parse(File.ReadAllText(StateFile)), false); } catch (Exception) { }
        }

        static Dictionary<string, object> Parse(string s) => new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(s);

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true }; t.SetApartmentState(ApartmentState.MTA); t.Start();
            foreach (var s in Servers) { var x = s; Task.Run(() => Listen(x)); }
        }

        public void Stop()
        {
            stop = true; wake.Set();
            var t = new Thread(() => { lock (MutedFile) Release(); }); t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join(4000);
        }

        bool Apply(Dictionary<string, object> m, bool live)
        {
            lock (gate)
            {
                long n = Convert.ToInt64(m["ts"]);
                if (n <= ts) return false;
                ts = n;
                var map = m["allow"] as Dictionary<string, object>; object v;
                allowed = map == null || !map.TryGetValue(cfg.Id, out v) || Convert.ToBoolean(v);
                muteAll = !m.TryGetValue("mute", out v) || Convert.ToBoolean(v);
                failed = 0;
                reconnects = live && allowed && m.TryGetValue("connect", out v) && (v as string) == cfg.Id ? 6 : 0;
            }
            wake.Set(); return true;
        }

        // ---- Durchsetzen ----
        void Loop()
        {
            while (!stop)
            {
                try { lock (MutedFile) if (!stop) Enforce(); } catch (Exception) { }
                Changed?.Invoke();
                wake.WaitOne(2000);
            }
        }

        void Enforce()
        {
            bool ok, mute; lock (gate) { ok = allowed; mute = muteAll; }
            var all = Audio.List();
            var head = all.Where(e => e.Name.IndexOf(cfg.Headset, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            headsetOn = head.Any(e => e.State == Audio.Active);
            if (ok)
            {
                Release();
                if (!headsetOn && reconnects > 0)
                {
                    reconnects--;
                    foreach (var e in head.Where(e => e.Render)) Audio.Bluetooth(e, true);
                }
                else if (headsetOn) reconnects = 0;
                return;
            }
            if (headsetOn)
            {
                failed++;
                foreach (var e in head.Where(e => e.State == Audio.Active)) Audio.Bluetooth(e, false);
            }
            else failed = 0;
            // Lautsprecher stumm; Kopfhörer selbst nur, falls Trennen mehrfach nicht klappt.
            var targets = all.Where(e => e.Render && e.State == Audio.Active && (head.Contains(e) ? failed > 4 : mute)).ToList();
            if (!mute && failed <= 4) Release();
            var mine = ReadMuted(); int before = mine.Count;
            foreach (var e in targets.Where(e => !Audio.IsMuted(e))) { if (!mine.Contains(e.Id)) mine.Add(e.Id); WriteMuted(mine); Audio.SetMute(e, true); }
        }

        static List<string> ReadMuted()
        {
            try { return new JavaScriptSerializer().Deserialize<List<string>>(File.ReadAllText(MutedFile)) ?? new List<string>(); } catch (Exception) { return new List<string>(); }
        }
        static void WriteMuted(List<string> l) { Directory.CreateDirectory(Config.Data); File.WriteAllText(MutedFile, new JavaScriptSerializer().Serialize(l)); }

        /// <summary>Hebt nur Stummschaltungen auf, die TonWahl selbst gesetzt hat.</summary>
        public static void Release()
        {
            var mine = ReadMuted(); if (mine.Count == 0) return;
            var left = new List<string>(mine);
            foreach (var e in Audio.List().Where(e => e.State == Audio.Active && mine.Contains(e.Id))) if (Audio.SetMute(e, false)) left.Remove(e.Id);
            if (left.Count != mine.Count) WriteMuted(left);
        }

        // ---- Verbindung zum Handy ----
        async Task Listen(string server)
        {
            string since = "12h"; int wait = 2; bool up = false;
            while (!stop)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(20000))
                    using (var res = await http.GetAsync(server + crypto.Topic + "-c/json?since=" + since, HttpCompletionOption.ResponseHeadersRead, cts.Token))
                    {
                        cts.CancelAfter(Timeout.Infinite); // sonst bricht .NET den laufenden Stream nach 20 s ab
                        res.EnsureSuccessStatusCode();
                        using (var rd = new StreamReader(await res.Content.ReadAsStreamAsync(), Encoding.UTF8))
                        {
                            up = true; Interlocked.Increment(ref online); wait = 2;
                            var _ = Report();
                            while (!stop)
                            {
                                var line = rd.ReadLineAsync();
                                // ntfy meldet sich alle 45 s; kommt länger nichts (z. B. nach Standby), neu verbinden.
                                if (await Task.WhenAny(line, Task.Delay(100000)) != line) { var ign = line.ContinueWith(t => t.Exception); break; }
                                var s = await line; if (s == null) break;
                                var ev = Parse(s);
                                if ((ev["event"] as string) != "message") continue;
                                since = (string)ev["id"];
                                var txt = crypto.Decrypt(ev["message"] as string ?? ""); if (txt == null) continue;
                                bool live = Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Convert.ToInt64(ev["time"])) < 120;
                                try
                                {
                                    if (!Apply(Parse(txt), live)) continue;
                                    try { Directory.CreateDirectory(Config.Data); File.WriteAllText(StateFile, txt); } catch (Exception) { }
                                    if (live) _ = ReportTwice();
                                }
                                catch (Exception) { }
                            }
                        }
                    }
                }
                catch (Exception) { }
                if (up) { up = false; Interlocked.Decrement(ref online); }
                await Task.Delay(wait * 1000); wait = Math.Min(wait * 2, 60);
            }
        }

        async Task ReportTwice()
        {
            await Task.Delay(800); await Report();
            bool re; lock (gate) re = reconnects > 0 || (!allowed && headsetOn);
            if (re) { await Task.Delay(7000); await Report(); }
        }

        async Task Report()
        {
            try
            {
                Dictionary<string, object> d;
                lock (gate) d = new Dictionary<string, object> { { "id", cfg.Id }, { "name", Environment.MachineName }, { "allowed", allowed }, { "headset", headsetOn }, { "ts", ts } };
                var body = crypto.Encrypt(new JavaScriptSerializer().Serialize(d));
                foreach (var s in Servers)
                {
                    try
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, s + crypto.Topic + "-s") { Content = new StringContent(body) };
                        req.Headers.Add("Cache", "no");
                        req.Headers.ConnectionClose = true; // ruhende Verbindungen schließt der Server
                        using (var cts = new CancellationTokenSource(6000)) using (await http.SendAsync(req, cts.Token)) { } // immer an beide: das Handy kann evtl. nur einen lesen
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
        }
    }
}
