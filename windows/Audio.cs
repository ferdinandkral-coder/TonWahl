using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TonWahl
{
    /// <summary>Windows-Audiogeräte: Kopfhörer trennen/verbinden, andere Ausgänge stummschalten. Braucht keine Adminrechte.</summary>
    public static class Audio
    {
        public const int Active = 1, Disabled = 2, Unplugged = 8;
        public sealed class Endpoint { public string Id, Name; public int State; public bool Render; internal IMMDevice Dev; }

        public static List<Endpoint> List()
        {
            var r = new List<Endpoint>();
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            foreach (int flow in new[] { 0, 1 })
            {
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(flow, Active | Unplugged, out col) != 0) continue;
                int n; col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d; if (col.Item(i, out d) != 0) continue;
                    string id; int st; d.GetId(out id); d.GetState(out st);
                    r.Add(new Endpoint { Id = id, Name = Name(d), State = st, Render = flow == 0, Dev = d });
                }
            }
            return r;
        }

        static string Name(IMMDevice d)
        {
            IPropertyStore s; if (d.OpenPropertyStore(0, out s) != 0) return "";
            var k = new PROPERTYKEY { fmt = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            PROPVARIANT v; if (s.GetValue(ref k, out v) != 0) return "";
            try { return v.vt == 31 ? Marshal.PtrToStringUni(v.p) ?? "" : ""; }
            finally { PropVariantClear(ref v); }
        }

        /// <summary>connect=false trennt die Bluetooth-Audioverbindung, true baut sie auf.</summary>
        public static bool Bluetooth(Endpoint e, bool connect)
        {
            try
            {
                var iTopo = typeof(IDeviceTopology).GUID; object o;
                if (e.Dev.Activate(ref iTopo, 23, IntPtr.Zero, out o) != 0) return false;
                IConnector c; if (((IDeviceTopology)o).GetConnector(0, out c) != 0) return false;
                string id; if (c.GetDeviceIdConnectedTo(out id) != 0 || id == null) return false;
                if (id.IndexOf("bth", StringComparison.OrdinalIgnoreCase) < 0) return false;
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice f; if (en.GetDevice(id, out f) != 0) return false;
                var iKs = typeof(IKsControl).GUID;
                if (f.Activate(ref iKs, 23, IntPtr.Zero, out o) != 0) return false;
                // KSPROPSETID_BtAudio: 0 = ONESHOT_RECONNECT, 1 = ONESHOT_DISCONNECT, Flags 1 = GET
                var p = new KSPROPERTY { Set = new Guid("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d"), Id = connect ? 0 : 1, Flags = 1 };
                int ret; return ((IKsControl)o).KsProperty(ref p, Marshal.SizeOf(typeof(KSPROPERTY)), IntPtr.Zero, 0, out ret) >= 0;
            }
            catch (Exception) { return false; }
        }

        static IAudioEndpointVolume Vol(Endpoint e)
        {
            var i = typeof(IAudioEndpointVolume).GUID; object o;
            return e.Dev.Activate(ref i, 23, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null;
        }
        public static bool IsMuted(Endpoint e) { var v = Vol(e); bool m; return v != null && v.GetMute(out m) == 0 && m; }
        public static bool SetMute(Endpoint e, bool mute) { var v = Vol(e); var g = Guid.Empty; return v != null && v.SetMute(mute, ref g) >= 0; }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    }

    [StructLayout(LayoutKind.Sequential)] public struct PROPERTYKEY { public Guid fmt; public int pid; }
    [StructLayout(LayoutKind.Sequential)] public struct PROPVARIANT { public ushort vt, a, b, c; public IntPtr p, p2; }
    [StructLayout(LayoutKind.Sequential)] public struct KSPROPERTY { public Guid Set; public int Id; public int Flags; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice d);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr par, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore s);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int st);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetAt(int i, out PROPERTYKEY k);
        [PreserveSig] int GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
    }
    [ComImport, Guid("2A07407E-6497-4A18-9787-32F79BD0D98F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceTopology
    {
        [PreserveSig] int GetConnectorCount(out int n);
        [PreserveSig] int GetConnector(int i, out IConnector c);
    }
    [ComImport, Guid("9C2C4058-23F5-41DE-877A-DF3AF236A09E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IConnector
    {
        [PreserveSig] int GetConnType(out int t);
        [PreserveSig] int GetDataFlow(out int f);
        [PreserveSig] int ConnectTo(IConnector c);
        [PreserveSig] int Disconnect();
        [PreserveSig] int IsConnected([MarshalAs(UnmanagedType.Bool)] out bool b);
        [PreserveSig] int GetConnectedTo(out IConnector c);
        [PreserveSig] int GetConnectorIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetDeviceIdConnectedTo([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KSPROPERTY p, int len, IntPtr data, int dataLen, out int ret);
    }
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int a0(IntPtr p); [PreserveSig] int a1(IntPtr p); [PreserveSig] int a2(out int n);
        [PreserveSig] int a3(float f, ref Guid g); [PreserveSig] int a4(float f, ref Guid g);
        [PreserveSig] int a5(out float f); [PreserveSig] int a6(out float f);
        [PreserveSig] int a7(int c, float f, ref Guid g); [PreserveSig] int a8(int c, float f, ref Guid g);
        [PreserveSig] int a9(int c, out float f); [PreserveSig] int a10(int c, out float f);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid g);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
    }
}
