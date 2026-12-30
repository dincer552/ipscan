using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

public class Adapter
{
    public string Name;
    public IPAddress Ip;
    public IPAddress Mask;

    public Adapter(string name, IPAddress ip, IPAddress mask)
    {
        Name = name;
        Ip = ip;
        Mask = mask;
    }

    public static uint U(IPAddress a)
    {
        return BitConverter.ToUInt32(a.GetAddressBytes(), 0);
    }

    public string Prefix
    {
        get
        {
            byte[] b = Ip.GetAddressBytes();
            return b[0] + "." + b[1] + "." + b[2];
        }
    }

    public bool Contains(IPAddress a)
    {
        uint m = U(Mask);
        return (U(a) & m) == (U(Ip) & m);
    }

    public bool IsBroadcast(IPAddress a)
    {
        uint m = ~U(Mask);
        return (U(a) & m) == m && (U(a) & U(Mask)) == (U(Ip) & U(Mask));
    }

    public override string ToString()
    {
        return Ip.ToString() + "  -  " + Name;
    }
}

public class Result
{
    public int Host;
    public string Ip;
    public bool Found;
    public string Status;
    public string Ms;
    public string Mac;
    public string Name;
    public string Ports;
    public string Shares;

    public Result(int host)
    {
        Host = host;
        Ip = "";
        Found = false;
        Status = "Boş";
        Ms = "";
        Mac = "";
        Name = "";
        Ports = "";
        Shares = "";
    }
}

public static class Net
{
    public static KeyValuePair<int, string>[] Ports = new KeyValuePair<int, string>[]
    {
        P(22, "SSH"),
        P(80, "Web"),
        P(102, "S7"),
        P(443, "HTTPS"),
        P(445, "Windows"),
        P(502, "Modbus TCP"),
        P(3389, "Uzak Masaüstü"),
        P(4840, "OPC UA"),
        P(8080, "Web"),
        P(9100, "Yazıcı"),
        P(48100, "Uzak Ekran")
    };

    private static KeyValuePair<int, string> P(int p, string n)
    {
        return new KeyValuePair<int, string>(p, n);
    }

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(uint destIp, uint srcIp, byte[] mac, ref int macLen);

    public static List<Adapter> Adapters()
    {
        List<Adapter> list = new List<Adapter>();
        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            IPInterfaceProperties ip = ni.GetIPProperties();
            foreach (UnicastIPAddressInformation ua in ip.UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                list.Add(new Adapter(ni.Name, ua.Address, ua.IPv4Mask));
            }
        }
        return list;
    }

    public static string Arp(IPAddress ip)
    {
        byte[] mac = new byte[6];
        int len = mac.Length;
        if (SendARP(NetUtil.U(ip), 0, mac, ref len) != 0) return "";
        if (len < 6) return "";
        string s = mac[0].ToString("X2") + "-" + mac[1].ToString("X2") + "-" + mac[2].ToString("X2") + "-"
                 + mac[3].ToString("X2") + "-" + mac[4].ToString("X2") + "-" + mac[5].ToString("X2");
        if (s == "00-00-00-00-00-00") return "";
        if (s == "FF-FF-FF-FF-FF-FF") return "";
        return s;
    }

    public static bool PortOpen(IPAddress ip, int port)
    {
        try
        {
            using (TcpClient c = new TcpClient())
            {
                IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(500, true)) return false;
                c.EndConnect(ar);
                return c.Connected;
            }
        }
        catch
        {
            return false;
        }
    }

    public static string HostName(IPAddress ip)
    {
        string name = "";
        Thread t = new Thread(delegate()
        {
            try { name = Dns.GetHostEntry(ip).HostName; }
            catch { }
        });
        t.IsBackground = true;
        t.Start();
        t.Join(1200);
        return name;
    }

    public static Result Probe(string prefix, int host, List<Adapter> adapters, bool ports, bool shares, Func<bool> stop)
    {
        string text = prefix + "." + host;
        IPAddress ip;
        Result r = new Result(host);
        r.Ip = text;

        if (!IPAddress.TryParse(text, out ip)) return r;

        foreach (Adapter a in adapters)
        {
            if (a.IsBroadcast(ip))
            {
                r.Status = "Yayın adresi";
                return r;
            }
        }

        PingReply reply = null;
        try
        {
            using (Ping ping = new Ping())
            {
                reply = ping.Send(ip, 1000);
            }
        }
        catch { }

        string mac = Arp(ip);
        bool local = false;
        foreach (Adapter a in adapters)
        {
            if (a.Ip.Equals(ip)) { local = true; break; }
        }

        if (local)
        {
            r.Found = true;
            r.Status = "Bu bilgisayar";
        }
        else if (reply != null && reply.Status == IPStatus.Success)
        {
            r.Found = true;
            r.Status = "Cihaz var";
            double rt = reply.RoundtripTime;
            r.Ms = rt < 1 ? "<1" : ((long)rt).ToString();
        }
        else if (mac.Length > 0)
        {
            r.Found = true;
            r.Status = "Cihaz var (ping kapalı)";
        }

        r.Mac = mac;
        if (!r.Found) return r;
        if (stop != null && stop()) return r;

        r.Name = HostName(ip);

        if (ports)
        {
            List<string> open = new List<string>();
            foreach (KeyValuePair<int, string> kv in Ports)
            {
                if (stop != null && stop()) break;
                if (PortOpen(ip, kv.Key)) open.Add(kv.Key + " " + kv.Value);
            }
            r.Ports = string.Join(", ", open.ToArray());
        }

        if (shares && (r.Ports.Contains("445 ") || r.Ports.Contains("139 ") || PortOpen(ip, 445)))
        {
            r.Shares = Smb.Summary(text);
        }

        return r;
    }
}

public static class NetUtil
{
    public static uint U(IPAddress a)
    {
        return BitConverter.ToUInt32(a.GetAddressBytes(), 0);
    }
}
