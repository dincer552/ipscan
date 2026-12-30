using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class RemotePrefs
{
    public bool Enabled;
    public int Port;
    public string Code;
    public bool AskFirst;

    public RemotePrefs()
    {
        Port = 48100;
        Code = "";
    }

    public static string Folder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IP_Tarayici");
    }

    public static string FilePath()
    {
        return Path.Combine(Folder(), "uzak.txt");
    }

    public static RemotePrefs Load()
    {
        RemotePrefs p = new RemotePrefs();
        try
        {
            if (File.Exists(FilePath()))
            {
                foreach (string raw in File.ReadAllLines(FilePath(), Encoding.UTF8))
                {
                    string line = raw.Trim();
                    int i = line.IndexOf('=');
                    if (i < 1) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    int n;
                    if (k == "acik") p.Enabled = v == "1";
                    else if (k == "port" && int.TryParse(v, out n) && n > 0 && n < 65536) p.Port = n;
                    else if (k == "kod" && v.Length > 0) p.Code = v;
                    else if (k == "onay") p.AskFirst = v == "1";
                }
            }
        }
        catch { }
        if (p.Code.Length == 0) p.Code = NewCode();
        return p;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder());
            StringBuilder sb = new StringBuilder();
            sb.Append("acik=").Append(Enabled ? "1" : "0").Append("\r\n");
            sb.Append("port=").Append(Port).Append("\r\n");
            sb.Append("kod=").Append(Code).Append("\r\n");
            sb.Append("onay=").Append(AskFirst ? "1" : "0").Append("\r\n");
            File.WriteAllText(FilePath(), sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    public static string NewCode()
    {
        byte[] b = new byte[4];
        RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider();
        rng.GetBytes(b);
        int n = BitConverter.ToInt32(b, 0) % 1000000;
        if (n < 0) n = -n;
        return n.ToString("000000");
    }
}

public static class Remote
{
    public static RemotePrefs Prefs;
    public static RemoteServer Server;

    public static void Start(Form owner)
    {
        Stop();
        if (Prefs == null) Prefs = RemotePrefs.Load();
        if (!Prefs.Enabled) return;
        Server = new RemoteServer();
        Server.Start(owner, Prefs);
    }

    public static void Stop()
    {
        if (Server != null)
        {
            Server.Stop();
            Server = null;
        }
    }
}

public static class Inject
{
    private const uint MOVE = 0x0001, LEFTDOWN = 0x0002, LEFTUP = 0x0004, RIGHTDOWN = 0x0008,
        RIGHTUP = 0x0010, MIDDLEDOWN = 0x0020, MIDDLEUP = 0x0040, WHEEL = 0x0800,
        ABSOLUTE = 0x8000, VIRTUALDESK = 0x4000, KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx, dy;
        public uint mouseData, dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk, wScan;
        public uint dwFlags, time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct UNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public UNION u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    private static void Send(INPUT[] arr)
    {
        try { SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT))); } catch { }
    }

    private static INPUT Mouse(int dx, int dy, uint data, uint flags)
    {
        INPUT i = new INPUT();
        i.type = 0;
        i.u.mi.dx = dx;
        i.u.mi.dy = dy;
        i.u.mi.mouseData = data;
        i.u.mi.dwFlags = flags;
        return i;
    }

    private static INPUT KeyInput(ushort vk, uint flags)
    {
        INPUT i = new INPUT();
        i.type = 1;
        i.u.ki.wVk = vk;
        i.u.ki.dwFlags = flags;
        return i;
    }

    public static void Move(int nx, int ny)
    {
        Send(new INPUT[] { Mouse(nx, ny, 0, MOVE | ABSOLUTE | VIRTUALDESK) });
    }

    public static void Button(int button, bool down)
    {
        uint flag;
        if (button == 2) flag = down ? MIDDLEDOWN : MIDDLEUP;
        else if (button == 1) flag = down ? RIGHTDOWN : RIGHTUP;
        else flag = down ? LEFTDOWN : LEFTUP;
        Send(new INPUT[] { Mouse(0, 0, 0, flag) });
    }

    public static void Wheel(int delta)
    {
        unchecked { Send(new INPUT[] { Mouse(0, 0, (uint)delta, WHEEL) }); }
    }

    public static void Key(int vk, bool down)
    {
        Send(new INPUT[] { KeyInput((ushort)vk, down ? 0 : KEYUP) });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO
    {
        public int cbSize, flags;
        public IntPtr hCursor;
        public POINT pos;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);

    [DllImport("user32.dll")]
    private static extern bool DrawIcon(IntPtr hdc, int x, int y, IntPtr icon);

    public static void DrawCursor(Graphics g, Rectangle screen)
    {
        try
        {
            CURSORINFO ci = new CURSORINFO();
            ci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (!GetCursorInfo(ref ci)) return;
            if (ci.flags != 1 || ci.hCursor == IntPtr.Zero) return;
            IntPtr hdc = g.GetHdc();
            try { DrawIcon(hdc, ci.pos.x - screen.Left, ci.pos.y - screen.Top, ci.hCursor); }
            finally { g.ReleaseHdc(hdc); }
        }
        catch { }
    }
}

public static class Grab
{
    public static byte[] Frame(int maxWidth)
    {
        Rectangle vs = SystemInformation.VirtualScreen;
        using (Bitmap full = new Bitmap(vs.Width, vs.Height, PixelFormat.Format24bppRgb))
        {
            using (Graphics g = Graphics.FromImage(full))
            {
                g.CopyFromScreen(vs.Left, vs.Top, 0, 0, full.Size, CopyPixelOperation.SourceCopy);
                Inject.DrawCursor(g, vs);
            }

            double scale = Math.Min(1.0, (double)maxWidth / vs.Width);
            int w = Math.Max(1, (int)Math.Round(vs.Width * scale));
            int h = Math.Max(1, (int)Math.Round(vs.Height * scale));
            if (w == vs.Width && h == vs.Height) return Jpeg(full, 62);

            using (Bitmap small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (Graphics g2 = Graphics.FromImage(small))
                {
                    g2.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g2.DrawImage(full, 0, 0, w, h);
                }
                return Jpeg(small, 62);
            }
        }
    }

    private static byte[] Jpeg(Bitmap bmp, long quality)
    {
        ImageCodecInfo codec = null;
        foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
        {
            if (c.MimeType == "image/jpeg") { codec = c; break; }
        }
        if (codec == null) return new byte[0];
        EncoderParameters ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using (MemoryStream ms = new MemoryStream())
        {
            bmp.Save(ms, codec, ep);
            return ms.ToArray();
        }
    }
}

public class RemoteServer
{
    public Action<string> Log;
    public List<string> History = new List<string>();

    private TcpListener listener;
    private Thread accept;
    private volatile bool running;
    private int busy;
    private volatile bool sessionOpen;
    private RemotePrefs prefs;
    private Form owner;
    private TcpClient client;
    private NetworkStream ns;
    private string peerName = "";

    public bool Listening { get { return running; } }
    public string Peer { get { return peerName; } }

    private void Add(string s)
    {
        string line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
        lock (History)
        {
            History.Add(line);
            if (History.Count > 200) History.RemoveAt(0);
        }
        Action<string> cb = Log;
        if (cb != null) { try { cb(line); } catch { } }
    }

    public void Start(Form ownerForm, RemotePrefs p)
    {
        prefs = p;
        owner = ownerForm;
        running = true;
        try
        {
            listener = new TcpListener(IPAddress.Any, p.Port);
            listener.Start();
        }
        catch (Exception e)
        {
            running = false;
            Add("Dinlenemedi (" + p.Port + "): " + e.Message);
            return;
        }
        Add("Dinleniyor, port " + p.Port);
        accept = new Thread(AcceptLoop);
        accept.IsBackground = true;
        accept.Start();
    }

    public void Stop()
    {
        running = false;
        sessionOpen = false;
        try { if (listener != null) listener.Stop(); } catch { }
        try { if (ns != null) ns.Close(); } catch { }
        try { if (client != null) client.Close(); } catch { }
    }

    public void Disconnect()
    {
        sessionOpen = false;
        try { if (ns != null) ns.Close(); } catch { }
        try { if (client != null) client.Close(); } catch { }
        Add("Bağlantı kesildi");
    }

    private void AcceptLoop()
    {
        while (running)
        {
            TcpClient c;
            try { c = listener.AcceptTcpClient(); }
            catch { break; }
            if (!running) { try { c.Close(); } catch { } break; }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                try
                {
                    byte[] m = Encoding.ASCII.GetBytes("ERR MESGUL\r\n");
                    c.GetStream().Write(m, 0, m.Length);
                    c.Close();
                }
                catch { }
                continue;
            }
            ThreadPool.QueueUserWorkItem(delegate { Session(c); });
        }
    }

    private string EndPoint(TcpClient c)
    {
        try { return ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString(); }
        catch { return "?"; }
    }

    private void Write(string line)
    {
        byte[] b = Encoding.ASCII.GetBytes(line + "\r\n");
        try { ns.Write(b, 0, b.Length); } catch { }
    }

    private void Session(TcpClient c)
    {
        client = c;
        string ip = EndPoint(c);
        try
        {
            ns = c.GetStream();
            ns.ReadTimeout = 10000;
            string nonce = Guid.NewGuid().ToString("N");
            peerName = ip;
            Write("HELLO 1 " + Dns.GetHostName() + " " + nonce);

            string line = ReadLine();
            if (line == null || !line.StartsWith("AUTH "))
            {
                Write("ERR Kod gerekli");
                Add(ip + " bağlanmadı: kod gönderilmedi");
                return;
            }
            string got = line.Substring(5).Trim();
            string want = Hash(nonce, prefs.Code);
            if (!Same(got, want))
            {
                Write("ERR Kod yanlis");
                Add(ip + " bağlanmadı: erişim kodu yanlış");
                return;
            }

            if (prefs.AskFirst && !Ask(ip))
            {
                Write("ERR Reddedildi");
                Add(ip + " bağlanmadı: karşı taraf reddetti");
                return;
            }

            Rectangle vs = SystemInformation.VirtualScreen;
            Write("OK " + vs.Width + " " + vs.Height);
            Add(ip + " bağlandı");
            sessionOpen = true;

            Thread cap = new Thread(CaptureLoop);
            cap.IsBackground = true;
            cap.Start();
            InputLoop();
            sessionOpen = false;
            try { cap.Join(1200); } catch { }
            Add(ip + " bağlantısı kapandı");
        }
        catch (Exception e)
        {
            Add(ip + " hata: " + e.Message);
        }
        finally
        {
            sessionOpen = false;
            try { if (ns != null) ns.Close(); } catch { }
            try { c.Close(); } catch { }
            peerName = "";
            Interlocked.Exchange(ref busy, 0);
        }
    }

    private bool Ask(string ip)
    {
        try
        {
            IAsyncResult ar = owner.BeginInvoke(new Func<bool>(delegate
            {
                return MessageBox.Show(owner,
                    ip + " adresi bu bilgisayara bağlanmak istiyor.\nİzin verilsin mi?",
                    "Uzak ekran", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
            }));
            if (!ar.AsyncWaitHandle.WaitOne(45000)) return false;
            return (bool)owner.EndInvoke(ar);
        }
        catch { return false; }
    }

    private static bool Same(string a, string b)
    {
        if (a.Length != b.Length) return false;
        int d = 0;
        for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
        return d == 0;
    }

    public static string Hash(string nonce, string code)
    {
        using (SHA256 s = SHA256.Create())
        {
            byte[] h = s.ComputeHash(Encoding.UTF8.GetBytes(nonce + "|" + code));
            StringBuilder sb = new StringBuilder(h.Length * 2);
            foreach (byte b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    private string ReadLine()
    {
        StringBuilder sb = new StringBuilder();
        while (true)
        {
            int b = ns.ReadByte();
            if (b < 0) return sb.Length > 0 ? sb.ToString() : null;
            if (b == '\n') break;
            if (b != '\r') sb.Append((char)b);
            if (sb.Length > 400) return sb.ToString();
        }
        return sb.ToString();
    }

    private void CaptureLoop()
    {
        while (sessionOpen)
        {
            try
            {
                byte[] jpg = Grab.Frame(1280);
                if (jpg.Length == 0 || !sessionOpen) break;
                string head = "FRAME " + jpg.Length + "\r\n";
                byte[] hb = Encoding.ASCII.GetBytes(head);
                ns.Write(hb, 0, hb.Length);
                ns.Write(jpg, 0, jpg.Length);
                ns.Flush();
            }
            catch { break; }
            Thread.Sleep(160);
        }
    }

    private void InputLoop()
    {
        try
        {
            while (sessionOpen)
            {
                string line = ReadLine();
                if (line == null) break;
                if (line.Length == 0) continue;
                string[] p = line.Split(' ');
                if (p[0] == "MM" && p.Length > 2) Inject.Move(int.Parse(p[1]), int.Parse(p[2]));
                else if (p[0] == "MD" && p.Length > 1) Inject.Button(int.Parse(p[1]), true);
                else if (p[0] == "MU" && p.Length > 1) Inject.Button(int.Parse(p[1]), false);
                else if (p[0] == "MW" && p.Length > 1) Inject.Wheel(int.Parse(p[1]));
                else if (p[0] == "KD" && p.Length > 1) Inject.Key(int.Parse(p[1]), true);
                else if (p[0] == "KU" && p.Length > 1) Inject.Key(int.Parse(p[1]), false);
                else if (p[0] == "BYE") break;
            }
        }
        catch { }
        finally { sessionOpen = false; }
    }
}
