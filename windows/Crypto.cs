using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TonWahl
{
    /// <summary>Muss exakt zu Crypto.java passen. ntfy sieht nur verschlüsselte Daten.</summary>
    public sealed class Crypto
    {
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        readonly byte[] enc, mac;
        public readonly string Topic;

        public Crypto(string code)
        {
            code = Normalize(code);
            using (var k = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes("tonwahl-v1"), 100000, HashAlgorithmName.SHA256))
            {
                var b = k.GetBytes(80);
                enc = b.Take(32).ToArray();
                mac = b.Skip(32).Take(32).ToArray();
                Topic = "tw-" + string.Concat(b.Skip(64).Select(x => x.ToString("x2")));
            }
        }

        public static string Normalize(string s) => new string((s ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        public static bool Valid(string s) { var n = Normalize(s); return n.Length == 16 && n.All(c => Alphabet.IndexOf(c) >= 0); }

        public string Encrypt(string text)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = enc; aes.GenerateIV();
                byte[] ct;
                using (var t = aes.CreateEncryptor()) { var p = Encoding.UTF8.GetBytes(text); ct = t.TransformFinalBlock(p, 0, p.Length); }
                var body = aes.IV.Concat(ct).ToArray();
                using (var h = new HMACSHA256(mac)) return Convert.ToBase64String(body.Concat(h.ComputeHash(body)).ToArray());
            }
        }

        /// <summary>Liefert null, wenn die Nachricht nicht mit unserem Code erstellt wurde.</summary>
        public string Decrypt(string msg)
        {
            try
            {
                var all = Convert.FromBase64String(msg);
                if (all.Length < 64) return null;
                int n = all.Length - 32;
                using (var h = new HMACSHA256(mac))
                {
                    var want = h.ComputeHash(all, 0, n); int diff = 0;
                    for (int i = 0; i < 32; i++) diff |= want[i] ^ all[n + i];
                    if (diff != 0) return null;
                }
                using (var aes = Aes.Create())
                {
                    aes.Key = enc; aes.IV = all.Take(16).ToArray();
                    using (var t = aes.CreateDecryptor()) return Encoding.UTF8.GetString(t.TransformFinalBlock(all, 16, n - 16));
                }
            }
            catch (Exception) { return null; }
        }
    }
}
