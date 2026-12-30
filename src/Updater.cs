using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

public class UpdateInfo
{
    public bool Available;
    public string Version = "";
    public string Url = "";
    public string Page = "";
    public long Size;

    public UpdateInfo(bool available, string version, string url, string page, long size)
    {
        Available = available;
        Version = version;
        Url = url;
        Page = page;
        Size = size;
    }
}

public static class Updater
{
    public const string Repo = "dincer552/ipscan";
    public const string AssetName = "IP_Tarayici_latest.exe";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases/latest";

    private const string Api = "https://api.github.com/repos/" + Repo + "/releases/tags/latest";
    private const string UserAgent = "IP-Tarayici-Updater";

    static Updater()
    {
        try
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
        }
        catch { }
    }

    public static string Current()
    {
        return Assembly.GetExecutingAssembly().GetName().Version.ToString();
    }

    public static int[] Numbers(string text)
    {
        Match m = Regex.Match(text ?? "", @"(\d+(?:\.\d+)+)");
        if (!m.Success) return new int[0];
        string[] parts = m.Groups[1].Value.Split('.');
        int[] res = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++) res[i] = int.Parse(parts[i]);
        return res;
    }

    public static bool Newer(string latest, string current)
    {
        int[] a = Numbers(latest);
        int[] b = Numbers(current);
        if (a.Length == 0) return false;
        int n = Math.Max(a.Length, b.Length);
        for (int i = 0; i < n; i++)
        {
            int x = i < a.Length ? a[i] : 0;
            int y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    public static UpdateInfo Check()
    {
        string json = FetchText(Api + "?t=" + DateTime.UtcNow.Ticks);
        JavaScriptSerializer ser = new JavaScriptSerializer();
        Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(json);
        if (root == null) throw new Exception("GitHub yanıtı okunamadı");

        object nameObj;
        string name = root.TryGetValue("name", out nameObj) && nameObj != null ? nameObj.ToString() : "";
        object tagObj;
        string tag = root.TryGetValue("tag_name", out tagObj) && tagObj != null ? tagObj.ToString() : "";
        object htmlObj;
        string page = root.TryGetValue("html_url", out htmlObj) && htmlObj != null ? htmlObj.ToString() : ReleasesPage;

        int[] ver = Numbers(name);
        if (ver.Length == 0) ver = Numbers(tag);
        if (ver.Length == 0) throw new Exception("Sürüm bilgisi okunamadı");

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < ver.Length; i++) sb.Append(i == 0 ? "" : ".").Append(ver[i]);
        string version = sb.ToString();

        string url = "";
        long size = 0;
        object assetsObj;
        System.Collections.IEnumerable assets = null;
        if (root.TryGetValue("assets", out assetsObj)) assets = assetsObj as System.Collections.IEnumerable;
        if (assets != null)
        {
            foreach (object item in assets)
            {
                Dictionary<string, object> a = item as Dictionary<string, object>;
                if (a == null) continue;
                object an;
                if (!a.TryGetValue("name", out an) || an == null) continue;
                if (an.ToString() != AssetName) continue;
                object au;
                url = a.TryGetValue("browser_download_url", out au) && au != null ? au.ToString() : "";
                object asz;
                long.TryParse(a.TryGetValue("size", out asz) && asz != null ? asz.ToString() : "0", out size);
                break;
            }
        }
        if (url.Length == 0) throw new Exception("Release içinde " + AssetName + " bulunamadı");

        return new UpdateInfo(Newer(version, Current()), version, url, page, size);
    }

    public static string FetchText(string url)
    {
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = UserAgent;
        req.Accept = "application/vnd.github+json";
        req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
        req.Timeout = 20000;
        req.ReadWriteTimeout = 20000;
        using (WebResponse res = req.GetResponse())
        using (Stream s = res.GetResponseStream())
        using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
        {
            return sr.ReadToEnd();
        }
    }

    public static string Download(string url, Action<int, string> progress)
    {
        string dir = Path.Combine(Path.GetTempPath(), "IP_Tarayici_guncelleme");
        try { Directory.CreateDirectory(dir); } catch { }
        string target = Path.Combine(dir, AssetName);
        try { if (File.Exists(target)) File.Delete(target); } catch { }

        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.UserAgent = UserAgent;
        req.Accept = "application/octet-stream";
        req.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
        req.Timeout = 30000;
        req.ReadWriteTimeout = 60000;

        using (WebResponse res = req.GetResponse())
        {
            long total = res.ContentLength;
            using (Stream src = res.GetResponseStream())
            using (FileStream dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buf = new byte[65536];
                long done = 0;
                int read;
                while ((read = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, read);
                    done += read;
                    if (progress != null)
                    {
                        int pct = total > 0 ? (int)(done * 100 / total) : 0;
                        progress(pct, SizeText(done, total));
                    }
                }
            }
        }
        return target;
    }

    public static bool IsValid(string path, string version)
    {
        try
        {
            AssemblyName an = AssemblyName.GetAssemblyName(path);
            if (an == null || an.Version == null) return false;
            return Newer(an.Version.ToString(), Current()) || an.Version.ToString() == version;
        }
        catch { return false; }
    }

    public static void Install(string downloaded)
    {
        string exe = Application.ExecutablePath;
        string script = Path.Combine(Path.GetTempPath(), "ip_tarayici_update_" + Guid.NewGuid().ToString("N") + ".ps1");

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("param([string]$Source,[string]$Target,[int]$ParentPid,[string]$ScriptPath)");
        sb.AppendLine("$ErrorActionPreference = 'Stop'");
        sb.AppendLine("try {");
        sb.AppendLine("  for($i=0; $i -lt 240; $i++) {");
        sb.AppendLine("    if(-not (Get-Process -Id $ParentPid -ErrorAction SilentlyContinue)) { break }");
        sb.AppendLine("    Start-Sleep -Milliseconds 250");
        sb.AppendLine("  }");
        sb.AppendLine("  if(Get-Process -Id $ParentPid -ErrorAction SilentlyContinue) { throw 'Eski program kapatilamadi.' }");
        sb.AppendLine("  for($i=0; $i -lt 60; $i++) {");
        sb.AppendLine("    try {");
        sb.AppendLine("      if(Test-Path -LiteralPath $Target) { Remove-Item -LiteralPath $Target -Force -ErrorAction Stop }");
        sb.AppendLine("      Move-Item -LiteralPath $Source -Destination $Target -Force -ErrorAction Stop");
        sb.AppendLine("      break");
        sb.AppendLine("    } catch {");
        sb.AppendLine("      if($i -eq 59) { throw }");
        sb.AppendLine("      Start-Sleep -Seconds 1");
        sb.AppendLine("    }");
        sb.AppendLine("  }");
        sb.AppendLine("  Start-Process -FilePath $Target");
        sb.AppendLine("} catch {");
        sb.AppendLine("  Add-Type -AssemblyName PresentationFramework");
        sb.AppendLine("  [System.Windows.MessageBox]::Show('Guncelleme kurulamadi: ' + $_.Exception.Message, 'IP Tarayici', 'OK', 'Error') | Out-Null");
        sb.AppendLine("} finally {");
        sb.AppendLine("  Remove-Item -LiteralPath $ScriptPath -Force -ErrorAction SilentlyContinue");
        sb.AppendLine("}");

        File.WriteAllText(script, sb.ToString(), new UTF8Encoding(true));

        ProcessStartInfo psi = new ProcessStartInfo("powershell.exe");
        psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script
            + "\" -Source \"" + downloaded + "\" -Target \"" + exe + "\" -ParentPid "
            + Process.GetCurrentProcess().Id + " -ScriptPath \"" + script + "\"";
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        Process.Start(psi);
    }

    public static string SizeText(long bytes, long total)
    {
        string a = One(bytes);
        if (total <= 0) return a;
        return a + " / " + One(total);
    }

    private static string One(long b)
    {
        if (b < 1024) return b + " B";
        if (b < 1048576) return (b / 1024.0).ToString("0.#") + " KB";
        return (b / 1048576.0).ToString("0.#") + " MB";
    }
}
