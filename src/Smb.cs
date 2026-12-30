using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public class Share
{
    public string Name;
    public int Type;
    public string Remark;
    public bool Hidden;

    public Share(string name, int type, string remark)
    {
        Name = name;
        Type = type;
        Remark = remark;
        Hidden = name.EndsWith("$");
    }

    public bool Browsable
    {
        get { return Type == 0; }
    }

    public string TypeText
    {
        get
        {
            switch (Type)
            {
                case 0: return Hidden ? "Gizli klasör" : "Klasör";
                case 1: return "Yazıcı";
                case 2: return "Aygıt";
                case 3: return "IPC";
                default: return "Diğer";
            }
        }
    }
}

public class FsItem
{
    public string Name;
    public bool IsDir;
    public long Size;
    public DateTime Modified;
    public string Path;
    public bool Error;

    public FsItem(string name, bool isDir, long size, DateTime modified, string path)
    {
        Name = name;
        IsDir = isDir;
        Size = size;
        Modified = modified;
        Path = path;
    }
}

public class SmbList
{
    public bool Ok;
    public int Err;
    public List<FsItem> Items = new List<FsItem>();

    public SmbList(bool ok, int err)
    {
        Ok = ok;
        Err = err;
    }
}

public class SmbShares
{
    public bool Ok;
    public int Err;
    public List<Share> Items = new List<Share>();

    public SmbShares(bool ok, int err)
    {
        Ok = ok;
        Err = err;
    }
}

public static class Smb
{
    private const int RESOURCETYPE_DISK = 0x00000001;
    private const int CONNECT_TEMPORARY = 0x00000004;
    private const int CONNECT_UPDATE_PROFILE = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public int dwScope;
        public int dwType;
        public int dwDisplayType;
        public int dwUsage;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpLocalName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpRemoteName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpComment;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpProvider;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string serverName, int level, out IntPtr bufPtr,
        int prefMaxLen, out int entriesRead, out int totalEntries, ref IntPtr resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buf);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NETRESOURCE nr, string password, string userName, int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetCancelConnection2(string name, int flags, bool force);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int FormatMessageW(int flags, IntPtr source, int code, int lang, out IntPtr buf,
        int size, IntPtr args);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr h);

    public static string Root(string ip)
    {
        return @"\\" + ip;
    }

    public static string Join(string ip, string share)
    {
        return @"\\" + ip + @"\" + share;
    }

    public static string ErrorText(int code)
    {
        switch (code)
        {
            case 0: return "Tamam";
            case 5: return "Erişim engellendi - yetki gerekiyor";
            case 51:
            case 52: return "Ağ adında çiftleşme";
            case 53: return "Ağ yolu bulunamadı";
            case 64: return "Ağ adı artık yok";
            case 67: return "Ağ adı bulunamadı";
            case 86: return "Şifre geçersiz";
            case 1219: return "Bu sunucuyla başka bir kullanıcıyla oturum var";
            case 1231: return "Uzak makineye ulaşılamıyor";
            case 1312: return "Belirtilen oturum bulunamadı";
            case 1326: return "Kullanıcı adı veya şifre yanlış";
            case 2250: return "Bu ağ bağlantısı yok";
        }
        try
        {
            IntPtr buf;
            if (FormatMessageW(0x00001100, IntPtr.Zero, code, 0x41F, out buf, 1024, IntPtr.Zero) != 0)
            {
                string s = Marshal.PtrToStringUni(buf);
                LocalFree(buf);
                if (!string.IsNullOrEmpty(s))
                {
                    s = s.Replace("\r\n", " ").Replace("\n", " ").Trim();
                    if (s.Length > 0) return s;
                }
            }
        }
        catch { }
        return "Hata kodu " + code;
    }

    public static SmbShares Shares(string ip)
    {
        IntPtr buf = IntPtr.Zero;
        IntPtr resume = IntPtr.Zero;
        int read = 0, total = 0;
        SmbShares res = new SmbShares(false, 0);
        int rc;
        try
        {
            rc = NetShareEnum(Root(ip), 1, out buf, 65536, out read, out total, ref resume);
        }
        catch
        {
            res.Err = Marshal.GetLastWin32Error();
            if (res.Err == 0) res.Err = -1;
            return res;
        }

        if (rc != 0)
        {
            res.Err = rc;
            return res;
        }

        int ptrSize = IntPtr.Size;
        int stride = ptrSize == 8 ? 24 : 12;
        int typeOff = ptrSize;
        int remarkOff = ptrSize == 8 ? 16 : 8;

        try
        {
            for (int i = 0; i < read; i++)
            {
                IntPtr p = IntPtr.Add(buf, i * stride);
                string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p));
                int raw = Marshal.ReadInt32(p, typeOff);
                string remark = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, remarkOff));
                if (string.IsNullOrEmpty(name)) continue;
                int type = raw & 0x0FFFFFFF;
                res.Items.Add(new Share(name, type, remark == null ? "" : remark));
            }
        }
        catch { }
        finally
        {
            NetApiBufferFree(buf);
        }

        res.Ok = true;
        return res;
    }

    public static SmbShares Shares(string ip, int timeoutMs)
    {
        return Run(delegate() { return Shares(ip); }, timeoutMs, new SmbShares(false, -2));
    }

    public static SmbList List(string unc, int timeoutMs)
    {
        return Run(delegate() { return List(unc); }, timeoutMs, new SmbList(false, -2));
    }

    public static SmbList List(string unc)
    {
        SmbList res = new SmbList(false, 0);
        try
        {
            DirectoryInfo di = new DirectoryInfo(unc);
            FileSystemInfo[] all = di.GetFileSystemInfos();
            foreach (FileSystemInfo fi in all)
            {
                bool dir = (fi.Attributes & FileAttributes.Directory) == FileAttributes.Directory;
                long size = 0;
                DateTime mt = fi.LastWriteTime;
                if (!dir)
                {
                    FileInfo f = fi as FileInfo;
                    if (f != null) size = f.Length;
                }
                res.Items.Add(new FsItem(fi.Name, dir, size, mt, unc + @"\" + fi.Name));
            }
            res.Ok = true;
        }
        catch (UnauthorizedAccessException) { res.Err = 5; }
        catch (DirectoryNotFoundException e) { res.Err = Code(e); }
        catch (FileNotFoundException e) { res.Err = Code(e); }
        catch (IOException e) { res.Err = Code(e); }
        catch (System.ComponentModel.Win32Exception e) { res.Err = e.NativeErrorCode; }
        catch (Exception) { res.Err = -1; }
        return res;
    }

    private static int Code(Exception e)
    {
        System.ComponentModel.Win32Exception w = e as System.ComponentModel.Win32Exception;
        if (w != null && w.NativeErrorCode != 0) return w.NativeErrorCode;
        int h = Marshal.GetHRForException(e);
        int code = h & 0xFFFF;
        if (code >= 2 && code <= 4000) return code;
        return -1;
    }

    public static int Connect(string unc, string user, string password)
    {
        try { WNetCancelConnection2(unc, CONNECT_UPDATE_PROFILE, true); } catch { }
        NETRESOURCE nr = new NETRESOURCE();
        nr.dwType = RESOURCETYPE_DISK;
        nr.lpLocalName = null;
        nr.lpRemoteName = unc;
        nr.lpComment = null;
        nr.lpProvider = null;
        return WNetAddConnection2(ref nr, password, user, CONNECT_TEMPORARY);
    }

    public static int Disconnect(string unc)
    {
        try { return WNetCancelConnection2(unc, CONNECT_UPDATE_PROFILE, true); }
        catch { return -1; }
    }

    public static string Summarize(List<Share> list)
    {
        List<string> names = new List<string>();
        foreach (Share sh in list)
        {
            if (sh.Type == 0) names.Add(sh.Name);
        }
        if (names.Count == 0) return "Paylaşım yok";
        if (names.Count <= 3) return string.Join(", ", names.ToArray());
        return string.Join(", ", names.GetRange(0, 3).ToArray()) + " +" + (names.Count - 3);
    }

    public static string Summary(string ip)
    {
        SmbShares s = Shares(ip, 3000);
        if (!s.Ok)
        {
            if (s.Err == 5) return "Erişim engellendi";
            if (s.Err == -2) return "Zaman aşımı";
            return "";
        }
        return Summarize(s.Items);
    }

    private static T Run<T>(Func<T> fn, int timeoutMs, T fallback)
    {
        T value = fallback;
        Thread t = new Thread(delegate()
        {
            try { value = fn(); }
            catch { }
        });
        t.IsBackground = true;
        t.Start();
        if (!t.Join(timeoutMs)) return fallback;
        return value;
    }

    public static string SizeText(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return kb.ToString("0.#") + " KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return mb.ToString("0.#") + " MB";
        return (mb / 1024.0).ToString("0.##") + " GB";
    }
}
