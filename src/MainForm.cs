using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class MainForm : Form
{
    private ComboBox cbAdapter = new ComboBox();
    private TextBox tbPrefix = new TextBox();
    private NumericUpDown nFrom = new NumericUpDown();
    private NumericUpDown nTo = new NumericUpDown();
    private CheckBox ckAll = new CheckBox();
    private CheckBox ckPorts = new CheckBox();
    private CheckBox ckShares = new CheckBox();
    private Button btScan = new Button();
    private Button btCsv = new Button();
    private Button btUpdate = new Button();
    private bool updateBusy;
    private ProgressBar bar = new ProgressBar();
    private Label lbStatus = new Label();
    private DataGridView grid = new DataGridView();
    private System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

    private List<Adapter> adapters = new List<Adapter>();
    private SortedDictionary<int, Result> results = new SortedDictionary<int, Result>();
    private ConcurrentQueue<Result> queue = new ConcurrentQueue<Result>();

    private volatile bool stopping;
    private volatile bool scanning;
    private int next, last, total, done, found, alive, running;
    private string prefix = "";
    private bool usePorts, useShares;
    private Stopwatch sw = new Stopwatch();

    public MainForm()
    {
        Build();
        LoadAdapters();
        Remote.Prefs = RemotePrefs.Load();
        Remote.Start(this);
        AutoCheck();
    }

    private static int RemotePortOf(string ports)
    {
        int i = ports.IndexOf(" Uzak Ekran", StringComparison.Ordinal);
        if (i <= 0) return 0;
        int j = i;
        while (j > 0 && char.IsDigit(ports[j - 1])) j--;
        int p;
        if (int.TryParse(ports.Substring(j, i - j), out p)) return p;
        return 0;
    }

    private void OpenViewerSelected()
    {
        Result r = SelectedResult();
        if (r == null || !r.Found) return;
        int p = RemotePortOf(r.Ports);
        OpenViewer(r.Ip, p > 0 ? p : (Remote.Prefs != null ? Remote.Prefs.Port : 48100));
    }

    private void OpenViewer(string ip, int port)
    {
        string last;
        RemoteForm.Codes.TryGetValue(ip, out last);
        CodeForm cf = new CodeForm(ip, last);
        if (cf.ShowDialog(this) != DialogResult.OK) return;
        RemoteForm.Codes[ip] = cf.Value;
        ViewerForm vf = new ViewerForm(ip, port, cf.Value);
        vf.Show(this);
    }

    private void Build()
    {
        Text = "IP Tarayıcı";
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        ClientSize = new Size(1080, 566);
        MinimumSize = new Size(760, 420);
        StartPosition = FormStartPosition.CenterScreen;

        Lab("Ağ bağlantısı", 12, 14);
        cbAdapter.SetBounds(12, 34, 246, 24);
        cbAdapter.DropDownStyle = ComboBoxStyle.DropDownList;
        cbAdapter.FlatStyle = FlatStyle.Flat;
        cbAdapter.SelectedIndexChanged += delegate { AdapterChanged(); };
        Controls.Add(cbAdapter);

        Lab("Ağ (ilk 3 hane)", 268, 14);
        tbPrefix.SetBounds(268, 34, 92, 24);
        tbPrefix.Text = "192.168.1";
        Controls.Add(tbPrefix);

        Lab("Başlangıç", 368, 14);
        Num(nFrom, 368, 1);
        Controls.Add(nFrom);

        Lab("Bitiş", 434, 14);
        Num(nTo, 434, 255);
        Controls.Add(nTo);

        btScan.Text = "Tara";
        btScan.SetBounds(502, 33, 86, 26);
        btScan.FlatStyle = FlatStyle.Flat;
        btScan.FlatAppearance.BorderSize = 0;
        btScan.BackColor = Color.FromArgb(0, 140, 96);
        btScan.ForeColor = Color.White;
        btScan.Click += delegate { if (scanning) Stop(); else Start(); };
        Controls.Add(btScan);

        btCsv.Text = "Excel'e aktar (CSV)";
        btCsv.SetBounds(594, 33, 130, 26);
        btCsv.FlatStyle = FlatStyle.Flat;
        btCsv.BackColor = Color.FromArgb(240, 241, 243);
        btCsv.Click += delegate { Export(); };
        Controls.Add(btCsv);

        Button btOpen = new Button();
        btOpen.Text = "Paylaşımları Aç";
        btOpen.SetBounds(730, 33, 124, 26);
        btOpen.FlatStyle = FlatStyle.Flat;
        btOpen.BackColor = Color.FromArgb(240, 241, 243);
        btOpen.Click += delegate { OpenSelected(); };
        Controls.Add(btOpen);

        btUpdate.Text = "Güncelle";
        btUpdate.SetBounds(860, 33, 104, 26);
        btUpdate.FlatStyle = FlatStyle.Flat;
        btUpdate.FlatAppearance.BorderColor = Color.Gainsboro;
        btUpdate.BackColor = Color.FromArgb(240, 241, 243);
        btUpdate.Click += delegate { CheckUpdate(true); };
        Controls.Add(btUpdate);

        Button btRemote = new Button();
        btRemote.Text = "Uzak Ekran";
        btRemote.SetBounds(968, 33, 100, 26);
        btRemote.FlatStyle = FlatStyle.Flat;
        btRemote.FlatAppearance.BorderColor = Color.Gainsboro;
        btRemote.BackColor = Color.FromArgb(240, 241, 243);
        btRemote.Click += delegate { RemoteForm rf = new RemoteForm(this); rf.Show(this); };
        Controls.Add(btRemote);

        ckAll.Text = "Boş IP'leri de göster";
        ckAll.AutoSize = true;
        ckAll.SetBounds(12, 68, 150, 20);
        ckAll.CheckedChanged += delegate { Rebuild(); };
        Controls.Add(ckAll);

        ckPorts.Text = "Açık portları kontrol et (Modbus TCP, Web, S7, OPC UA...)";
        ckPorts.AutoSize = true;
        ckPorts.SetBounds(176, 68, 360, 20);
        Controls.Add(ckPorts);

        ckShares.Text = "Dosya paylaşımlarını tara (445)";
        ckShares.AutoSize = true;
        ckShares.SetBounds(560, 68, 200, 20);
        Controls.Add(ckShares);

        grid.SetBounds(12, 94, 1056, 434);
        grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.ReadOnly = true;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.FixedSingle;
        grid.GridColor = Color.Gainsboro;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeight = 26;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(240, 241, 243);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.DimGray;
        grid.CellDoubleClick += new DataGridViewCellEventHandler(OnDoubleClick);
        grid.CellMouseDown += new DataGridViewCellMouseEventHandler(OnCellMouseDown);

        Col("IP adresi", 92);
        Col("Durum", 142);
        Col("Yanıt (ms)", 68);
        Col("MAC adresi", 112);
        Col("Cihaz adı", 168);
        Col("Açık portlar", 158);
        Col("Dosya paylaşımları", 130);
        grid.Columns[6].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        grid.Columns[6].MinimumWidth = 130;
        Controls.Add(grid);

        bar.SetBounds(12, 534, 1056, 8);
        bar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(bar);

        lbStatus.AutoSize = false;
        lbStatus.SetBounds(12, 545, 1056, 18);
        lbStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        lbStatus.ForeColor = Color.DimGray;
        lbStatus.Text = "Tara'ya basın. Paylaşımı olan satıra çift tıklarsanız dosyalar açılır.";
        Controls.Add(lbStatus);

        timer.Interval = 120;
        timer.Tick += delegate { Drain(); };
        timer.Start();

        ContextMenu menu = new ContextMenu();
        menu.MenuItems.Add(new MenuItem("Dosya Paylaşımlarını Aç", delegate(object s, EventArgs e) { OpenSelected(); }));
        menu.MenuItems.Add(new MenuItem("Uzak Ekran (bağlan)", delegate(object s, EventArgs e) { OpenViewerSelected(); }));
        menu.MenuItems.Add(new MenuItem("Web sayfası (http)", delegate(object s, EventArgs e) { Web(false); }));
        menu.MenuItems.Add(new MenuItem("Web sayfası (https)", delegate(object s, EventArgs e) { Web(true); }));
        menu.MenuItems.Add(new MenuItem("Uzak Masaüstü (RDP)", delegate(object s, EventArgs e) { Rdp(); }));
        menu.MenuItems.Add(new MenuItem("-"));
        menu.MenuItems.Add(new MenuItem("Explorer'da Aç", delegate(object s, EventArgs e) { Explorer(); }));
        menu.MenuItems.Add(new MenuItem("IP'yi Kopyala", delegate(object s, EventArgs e) { CopyIp(); }));
        grid.ContextMenu = menu;

        AcceptButton = btScan;
        FormClosing += new FormClosingEventHandler(OnClosing);
    }

    private void Lab(string text, int x, int y)
    {
        Label lb = new Label();
        lb.Text = text;
        lb.AutoSize = true;
        lb.SetBounds(x, y, 10, 16);
        lb.ForeColor = Color.DimGray;
        Controls.Add(lb);
    }

    private void Num(NumericUpDown n, int x, int v)
    {
        n.SetBounds(x, 34, 58, 24);
        n.Minimum = 1;
        n.Maximum = 255;
        n.Value = v;
    }

    private void Col(string title, int width)
    {
        DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
        c.HeaderText = title;
        c.Width = width;
        c.SortMode = DataGridViewColumnSortMode.NotSortable;
        grid.Columns.Add(c);
    }

    private void LoadAdapters()
    {
        adapters = Net.Adapters();
        cbAdapter.Items.Clear();
        foreach (Adapter a in adapters) cbAdapter.Items.Add(a);
        if (cbAdapter.Items.Count > 0) cbAdapter.SelectedIndex = 0;
    }

    private void AdapterChanged()
    {
        Adapter a = cbAdapter.SelectedItem as Adapter;
        if (a == null) return;
        tbPrefix.Text = a.Prefix;
    }

    private bool ParsePrefix(string s, out string clean)
    {
        clean = "";
        s = s.Trim();
        if (s.Length == 0) return false;
        string[] parts = s.Split('.');
        if (parts.Length != 3) return false;
        int v;
        foreach (string p in parts)
        {
            if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out v)) return false;
            if (v < 0 || v > 255) return false;
            clean += (clean.Length > 0 ? "." : "") + v.ToString();
        }
        return true;
    }

    private void Start()
    {
        string clean;
        if (!ParsePrefix(tbPrefix.Text, out clean))
        {
            MessageBox.Show(this, "Ağ adresini 192.168.1 biçiminde yazın.", "IP Tarayıcı",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            tbPrefix.Focus();
            return;
        }

        prefix = clean;
        usePorts = ckPorts.Checked;
        useShares = ckShares.Checked;

        int from = (int)nFrom.Value;
        int to = (int)nTo.Value;
        if (to < from) { int t = from; from = to; to = t; }

        results.Clear();
        queue = new ConcurrentQueue<Result>();
        for (int h = from; h <= to; h++) results[h] = new Result(h);

        next = from - 1;
        last = to;
        total = to - from + 1;
        done = 0;
        found = 0;
        alive = 0;
        running = 0;
        stopping = false;
        scanning = true;
        bar.Maximum = total;
        bar.Value = 0;

        Rebuild();
        Busy(true);
        sw.Restart();

        int threads = useShares ? 16 : 32;
        for (int i = 0; i < threads; i++)
        {
            Interlocked.Increment(ref running);
            Thread t = new Thread(Worker);
            t.IsBackground = true;
            t.Start();
        }
    }

    private void Worker()
    {
        Func<bool> stop = delegate { return stopping; };
        try
        {
            while (!stopping)
            {
                int h = Interlocked.Increment(ref next);
                if (h > last) break;
                Result r = Net.Probe(prefix, h, adapters, usePorts, useShares, stop);
                Interlocked.Increment(ref done);
                queue.Enqueue(r);
            }
        }
        catch { }
        finally { Interlocked.Decrement(ref running); }
    }

    private void Stop()
    {
        stopping = true;
        lbStatus.Text = "Durduruluyor...";
    }

    private void Drain()
    {
        Result r;
        int n = 0;
        while (n < 500 && queue.TryDequeue(out r))
        {
            n++;
            if (r.Found)
            {
                found++;
                if (r.Ports.Length > 0) alive++;
            }
            results[r.Host] = r;
            Insert(r);
        }

        if (!scanning) return;

        bar.Value = Math.Min(done, bar.Maximum);
        lbStatus.Text = "Tarıyor: " + done + " / " + total + "   |   Bulunan cihaz: " + found;

        if (done >= total && queue.Count == 0 && Thread.VolatileRead(ref running) == 0)
        {
            scanning = false;
            sw.Stop();
            Busy(false);
            double secs = Math.Round(sw.Elapsed.TotalSeconds, 1);
            lbStatus.Text = "Tamamlandı: " + prefix + ".x ağında " + total + " adres tarandı, "
                + found + " cihaz bulundu (" + alive + " açık port, "
                + secs.ToString(CultureInfo.CurrentCulture) + " sn)";
        }
        else if (stopping && Thread.VolatileRead(ref running) == 0 && queue.Count == 0)
        {
            scanning = false;
            sw.Stop();
            Busy(false);
            lbStatus.Text = "Durduruldu";
        }
    }

    private void Busy(bool b)
    {
        scanning = b;
        btScan.Text = b ? "Durdur" : "Tara";
        btScan.BackColor = b ? Color.FromArgb(198, 48, 48) : Color.FromArgb(0, 140, 96);
        cbAdapter.Enabled = !b;
        tbPrefix.Enabled = !b;
        nFrom.Enabled = !b;
        nTo.Enabled = !b;
        ckPorts.Enabled = !b;
        ckShares.Enabled = !b;
        btCsv.Enabled = !b;
    }

    private void Insert(Result r)
    {
        if (!r.Found && !ckAll.Checked) return;

        DataGridViewRow row = null;
        foreach (DataGridViewRow g in grid.Rows)
        {
            Result t = g.Tag as Result;
            if (t != null && t.Host == r.Host) { row = g; break; }
        }

        if (row == null)
        {
            int idx = AddRow(r);
            if (idx < 0) return;
            row = grid.Rows[idx];
        }
        else FillRow(row, r);
    }

    private int AddRow(Result r)
    {
        int idx = 0;
        while (idx < grid.Rows.Count)
        {
            Result t = grid.Rows[idx].Tag as Result;
            if (t != null && t.Host > r.Host) break;
            idx++;
        }
        DataGridViewRow row = new DataGridViewRow();
        row.CreateCells(grid);
        FillRow(row, r);
        grid.Rows.Insert(idx, row);
        return idx;
    }

    private void FillRow(DataGridViewRow row, Result r)
    {
        row.Tag = r;
        row.Cells[0].Value = r.Ip;
        row.Cells[1].Value = r.Status;
        row.Cells[2].Value = r.Ms;
        row.Cells[3].Value = r.Mac;
        row.Cells[4].Value = r.Name;
        row.Cells[5].Value = r.Ports;
        row.Cells[6].Value = r.Shares;
        row.Cells[1].Style.ForeColor = r.Found ? Color.FromArgb(0, 140, 96) : Color.Gray;
        row.Cells[6].Style.ForeColor = r.Shares.Length > 0 && r.Shares != "Paylaşım yok"
            ? Color.FromArgb(0, 100, 170) : Color.Gray;
        row.Cells[6].Tag = r.Shares;
    }

    private void Rebuild()
    {
        grid.Rows.Clear();
        foreach (Result r in results.Values)
        {
            if (!r.Found && !ckAll.Checked) continue;
            DataGridViewRow row = new DataGridViewRow();
            row.CreateCells(grid);
            FillRow(row, r);
            grid.Rows.Add(row);
        }
    }

    private Result RowResult(int index)
    {
        if (index < 0 || index >= grid.Rows.Count) return null;
        return grid.Rows[index].Tag as Result;
    }

    private Result SelectedResult()
    {
        if (grid.SelectedRows.Count == 0) return null;
        return grid.SelectedRows[0].Tag as Result;
    }

    private void OnDoubleClick(object sender, DataGridViewCellEventArgs e)
    {
        Result r = RowResult(e.RowIndex);
        if (r == null || !r.Found) return;

        if (r.Ports.Contains(" Uzak Ekran") && RemotePortOf(r.Ports) > 0)
        {
            OpenViewer(r.Ip, RemotePortOf(r.Ports));
            return;
        }

        bool hasShare = r.Shares.Length > 0 && r.Shares != "Paylaşım yok";
        if (hasShare || r.Ports.Contains("445 ") || r.Ports.Contains("139 "))
        {
            OpenShares(r);
            return;
        }
        Web(r.Ports.Contains("443 "));
    }

    private void OnCellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
        grid.ClearSelection();
        grid.Rows[e.RowIndex].Selected = true;
    }

    private void OpenSelected()
    {
        Result r = SelectedResult();
        if (r == null || !r.Found)
        {
            MessageBox.Show(this, "Önce bir cihaz satırı seçin.", "Paylaşımlar",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        OpenShares(r);
    }

    private void OpenShares(Result r)
    {
        using (ShareForm sf = new ShareForm(r.Ip, r.Name))
        {
            sf.ShowDialog(this);
            if (!sf.ShareFound) return;
            r.Shares = sf.Summary();
            foreach (DataGridViewRow row in grid.Rows)
            {
                Result t = row.Tag as Result;
                if (t != null && t.Host == r.Host) { row.Cells[6].Value = r.Shares; break; }
            }
        }
    }

    private void Web(bool https)
    {
        Result r = SelectedResult();
        if (r == null || !r.Found) return;
        try { Process.Start((https ? "https://" : "http://") + r.Ip); }
        catch (Exception e) { lbStatus.Text = "Açılamadı: " + e.Message; }
    }

    private void Rdp()
    {
        Result r = SelectedResult();
        if (r == null || !r.Found) return;
        try { Process.Start("mstsc.exe", "/v:" + r.Ip); }
        catch (Exception e) { lbStatus.Text = "Açılamadı: " + e.Message; }
    }

    private void Explorer()
    {
        Result r = SelectedResult();
        if (r == null || !r.Found) return;
        try { Process.Start("explorer.exe", "\"" + Smb.Root(r.Ip) + "\""); }
        catch (Exception e) { lbStatus.Text = "Açılamadı: " + e.Message; }
    }

    private void CopyIp()
    {
        Result r = SelectedResult();
        if (r == null) return;
        try { Clipboard.SetText(r.Ip); } catch { }
    }

    private void Export()
    {
        using (SaveFileDialog sd = new SaveFileDialog())
        {
            sd.Filter = "CSV dosyası (*.csv)|*.csv";
            sd.FileName = "ip-tarama-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv";
            if (sd.ShowDialog(this) != DialogResult.OK) return;

            StringBuilder sb = new StringBuilder();
            sb.Append("IP adresi;Durum;Yanıt (ms);MAC adresi;Cihaz adı;Açık portlar;Dosya paylaşımları\r\n");
            foreach (Result r in results.Values)
            {
                if (!r.Found && !ckAll.Checked) continue;
                sb.Append(Clean(r.Ip)).Append(';');
                sb.Append(Clean(r.Status)).Append(';');
                sb.Append(Clean(r.Ms)).Append(';');
                sb.Append(Clean(r.Mac)).Append(';');
                sb.Append(Clean(r.Name)).Append(';');
                sb.Append(Clean(r.Ports)).Append(';');
                sb.Append(Clean(r.Shares)).Append("\r\n");
            }

            try
            {
                File.WriteAllText(sd.FileName, sb.ToString(), new UTF8Encoding(true));
                MessageBox.Show(this, "Kaydedildi: " + sd.FileName, "Excel'e aktar",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception e)
            {
                MessageBox.Show(this, "Kaydedilemedi: " + e.Message, "Excel'e aktar",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private static string Clean(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace(";", ",").Replace("\r", " ").Replace("\n", " ");
    }

    private void AutoCheck()
    {
        Thread t = new Thread(delegate()
        {
            try
            {
                Thread.Sleep(2000);
                UpdateInfo info = Updater.Check();
                if (info.Available)
                {
                    try { BeginInvoke(new Action<UpdateInfo>(UpdateReady), info); } catch { }
                }
            }
            catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void UpdateReady(UpdateInfo info)
    {
        btUpdate.Text = "Güncelle v" + info.Version;
        lbStatus.Text = "Yeni sürüm hazır: v" + info.Version + "  -  kurmak için Güncelle'ye basın";
    }

    private void CheckUpdate(bool manual)
    {
        if (updateBusy) return;
        updateBusy = true;
        btUpdate.Enabled = false;
        btUpdate.Text = "Kontrol ediliyor...";

        Thread t = new Thread(delegate()
        {
            try
            {
                UpdateInfo info = Updater.Check();
                try { BeginInvoke(new Action<UpdateInfo, bool>(Checked), info, manual); } catch { }
            }
            catch (Exception ex)
            {
                try { BeginInvoke(new Action<string, bool>(CheckFailed), ex.Message, manual); } catch { }
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void Checked(UpdateInfo info, bool manual)
    {
        updateBusy = false;
        btUpdate.Enabled = true;
        btUpdate.Text = info.Available ? "Güncelle v" + info.Version : "Güncelle";

        if (!info.Available)
        {
            if (manual)
                MessageBox.Show(this, "Program güncel. Sürüm: v" + Updater.Current(), "Güncelleme kontrolü",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        DialogResult r = MessageBox.Show(this,
            "Yeni sürüm bulundu: v" + info.Version + "   (kurulu: v" + Updater.Current() + ")\n" +
            "İndirilip şimdi kurulsun mu? Program kapanacak ve yeni sürümle açılacak.",
            "Güncelleme", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) ApplyUpdate(info);
        else UpdateReady(info);
    }

    private void CheckFailed(string message, bool manual)
    {
        updateBusy = false;
        btUpdate.Enabled = true;
        btUpdate.Text = "Güncelle";
        lbStatus.Text = "Güncelleme kontrolü yapılamadı";

        if (!manual) return;
        DialogResult r = MessageBox.Show(this,
            "Güncelleme kontrolü başarısız:\n" + message + "\n\nSürümler sayfası tarayıcıda açılsın mı?",
            "Güncelleme", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (r == DialogResult.Yes) OpenReleases();
    }

    private void ApplyUpdate(UpdateInfo info)
    {
        btUpdate.Enabled = false;
        btUpdate.Text = "İndiriliyor...";
        lbStatus.Text = "Güncelleme indiriliyor...";

        Thread t = new Thread(delegate()
        {
            try
            {
                string path = Updater.Download(info.Url, delegate(int pct, string text)
                {
                    try { BeginInvoke(new Action<int, string>(DownloadProgress), pct, text); } catch { }
                });
                if (!Updater.IsValid(path, info.Version))
                    throw new Exception("İndirilen dosya geçerli bir program değil. Ağ filtresi indirmeyi engellemiş olabilir.");

                Updater.Install(path);
                try { BeginInvoke(new Action<string>(DownloadDone), info.Version); } catch { }
            }
            catch (Exception ex)
            {
                try { BeginInvoke(new Action<string>(ApplyFailed), ex.Message); } catch { }
            }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void DownloadProgress(int pct, string text)
    {
        lbStatus.Text = "Güncelleme indiriliyor: %" + pct + "  (" + text + ")";
        btUpdate.Text = "%" + pct;
    }

    private void DownloadDone(string version)
    {
        btUpdate.Text = "Açılıyor...";
        lbStatus.Text = "v" + version + " indirildi, program yeni sürümle yeniden başlatılıyor...";
        Close();
    }

    private void ApplyFailed(string message)
    {
        btUpdate.Enabled = true;
        btUpdate.Text = "Güncelle";
        lbStatus.Text = "Güncelleme kurulamadı: " + message;

        DialogResult r = MessageBox.Show(this,
            "Güncelleme kurulamadı:\n" + message + "\n\nSürümler sayfası tarayıcıda açılsın mı?",
            "Güncelleme", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (r == DialogResult.Yes) OpenReleases();
    }

    private void OpenReleases()
    {
        try { Process.Start(Updater.ReleasesPage); }
        catch (Exception e) { lbStatus.Text = "Açılamadı: " + e.Message; }
    }

    private void OnClosing(object sender, FormClosingEventArgs e)
    {
        stopping = true;
        timer.Stop();
    }

    [STAThread]
    public static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
