using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class ShareForm : Form
{
    private delegate void SharesCb(SmbShares s, int mine);
    private delegate void ListCb(SmbList l, int mine);
    private delegate void ProgCb(int value, string text);
    private delegate void DoneCb(int ok, int skip, List<string> errs);

    private static readonly Font BoldFont = new Font("Segoe UI", 9f, FontStyle.Bold);

    private string ip;
    private string current = "";
    private List<string> history = new List<string>();
    private List<Share> shares = new List<Share>();
    private List<FsItem> items = new List<FsItem>();
    private int seq;
    private int sortCol = -1;
    private bool sortAsc = true;
    private volatile bool sending;
    private volatile bool cancelSend;
    private int conflict;

    private TextBox txtPath;
    private DataGridView grid;
    private Label lbStatus;
    private Label lbSend;
    private ProgressBar pbSend;
    private CheckBox ckHidden;

    public ShareForm(string ip, string hostName)
    {
        this.ip = ip;
        Build();
        Text = "Paylaşımlar - " + ip + (string.IsNullOrEmpty(hostName) ? "" : "   (" + hostName + ")");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (current.Length == 0) LoadShares();
        else LoadDir(current);
    }

    private void Build()
    {
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        ClientSize = new Size(960, 560);
        MinimumSize = new Size(720, 380);
        StartPosition = FormStartPosition.CenterParent;

        Panel top = new Panel();
        top.SetBounds(0, 0, 960, 34);
        top.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        top.BackColor = Color.FromArgb(245, 246, 248);
        Controls.Add(top);

        Button btBack = Btn(top, "<", 8, 6, 28);
        btBack.Click += delegate { Back(); };
        Button btUp = Btn(top, "^ Yukarı", 40, 6, 70);
        btUp.Click += delegate { Up(); };
        Button btRefresh = Btn(top, "Yenile", 114, 6, 56);
        btRefresh.Click += delegate { Reload(current); };

        txtPath = new TextBox();
        txtPath.SetBounds(176, 6, 960 - 176 - 352, 23);
        txtPath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        txtPath.ReadOnly = true;
        txtPath.BackColor = Color.White;
        top.Controls.Add(txtPath);

        int right = 960 - 8;
        Button btCred = BtnR(top, "Kimlik", ref right, 6, 56);
        btCred.Click += delegate { Credentials(); };
        Button btSave = BtnR(top, "Kaydet", ref right, 6, 58);
        btSave.Click += delegate { SaveSelected(); };
        Button btCopy = BtnR(top, "Yolu Kopyala", ref right, 6, 88);
        btCopy.Click += delegate { CopyPath(); };
        Button btExp = BtnR(top, "Explorer'da Aç", ref right, 6, 98);
        btExp.Click += delegate { OpenExplorer(SelectedPath()); };

        grid = new DataGridView();
        grid.SetBounds(8, 40, 944, 484);
        grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.RowHeadersVisible = false;
        grid.MultiSelect = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.ReadOnly = true;
        grid.BackgroundColor = Color.White;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = Color.Gainsboro;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersHeight = 26;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(240, 241, 243);
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.DimGray;
        grid.ColumnHeadersDefaultCellStyle.Font = BoldFont;
        grid.CellDoubleClick += new DataGridViewCellEventHandler(OnDoubleClick);
        grid.KeyDown += new KeyEventHandler(OnKeyDown);
        grid.ColumnHeaderMouseClick += new DataGridViewCellMouseEventHandler(OnHeaderClick);

        AllowDrop = true;
        grid.AllowDrop = true;
        DragEnter += new DragEventHandler(OnDragOver);
        DragOver += new DragEventHandler(OnDragOver);
        DragDrop += new DragEventHandler(OnDragDrop);
        grid.DragEnter += new DragEventHandler(OnDragOver);
        grid.DragOver += new DragEventHandler(OnDragOver);
        grid.DragDrop += new DragEventHandler(OnDragDrop);

        Col("Ad", 360);
        Col("Tür", 110);
        Col("Boyut", 96);
        Col("Değiştirilme", 128);
        Col("Açıklama", 220);
        grid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        Controls.Add(grid);

        ContextMenu menu = new ContextMenu();
        menu.MenuItems.Add(new MenuItem("Aç", delegate(object s, EventArgs e) { OpenSelected(); }));
        menu.MenuItems.Add(new MenuItem("Explorer'da Aç", delegate(object s, EventArgs e) { OpenExplorer(SelectedPath()); }));
        menu.MenuItems.Add(new MenuItem("-"));
        menu.MenuItems.Add(new MenuItem("Seçilenleri Kaydet", delegate(object s, EventArgs e) { SaveSelected(); }));
        menu.MenuItems.Add(new MenuItem("Yolu Kopyala", delegate(object s, EventArgs e) { CopyPath(); }));
        grid.ContextMenu = menu;

        lbStatus = new Label();
        lbStatus.AutoSize = false;
        lbStatus.SetBounds(8, 530, 540, 20);
        lbStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        lbStatus.ForeColor = Color.DimGray;
        lbStatus.Text = "Hazır";
        Controls.Add(lbStatus);

        pbSend = new ProgressBar();
        pbSend.SetBounds(668, 531, 106, 16);
        pbSend.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        pbSend.Visible = false;
        Controls.Add(pbSend);

        lbSend = new Label();
        lbSend.AutoSize = false;
        lbSend.SetBounds(552, 530, 110, 18);
        lbSend.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        lbSend.ForeColor = Color.FromArgb(0, 110, 170);
        lbSend.TextAlign = ContentAlignment.MiddleRight;
        lbSend.Visible = false;
        Controls.Add(lbSend);

        ckHidden = new CheckBox();
        ckHidden.Text = "Gizli paylaşımı göster";
        ckHidden.AutoSize = true;
        ckHidden.Checked = true;
        ckHidden.SetBounds(960 - 8 - 170, 531, 170, 18);
        ckHidden.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ckHidden.CheckedChanged += delegate { Fill(); };
        Controls.Add(ckHidden);

        KeyPreview = true;
        KeyDown += new KeyEventHandler(OnKeyDown);
    }

    private Button Btn(Panel parent, string text, int x, int y, int w)
    {
        Button b = new Button();
        b.Text = text;
        b.SetBounds(x, y, w, 24);
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(200, 202, 206);
        b.BackColor = Color.White;
        parent.Controls.Add(b);
        return b;
    }

    private Button BtnR(Panel parent, string text, ref int right, int y, int w)
    {
        right -= w;
        Button b = Btn(parent, text, right, y, w);
        b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        right -= 6;
        return b;
    }

    private void Col(string title, int width)
    {
        DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
        c.HeaderText = title;
        c.Width = width;
        c.SortMode = DataGridViewColumnSortMode.NotSortable;
        grid.Columns.Add(c);
    }

    private void SetStatus(string s)
    {
        if (InvokeRequired) { BeginInvoke(new Action<string>(SetStatus), s); return; }
        lbStatus.Text = s;
    }

    private void LoadShares()
    {
        current = "";
        txtPath.Text = Smb.Root(ip);
        int mine = Begin();
        Thread t = new Thread(delegate()
        {
            SmbShares s = Smb.Shares(ip, 6000);
            try { BeginInvoke(new SharesCb(OnShares), s, mine); } catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void OnShares(SmbShares s, int mine)
    {
        if (!End(mine)) return;
        if (!s.Ok)
        {
            shares = new List<Share>();
            grid.Rows.Clear();
            SetStatus("Paylaşımlar okunamadı: " + Smb.ErrorText(s.Err) + "   -   'Kimlik' ile farklı kullanıcıyla bağlanabilirsiniz");
            return;
        }
        shares = s.Items;
        Fill();
    }

    private void Go(string path, bool push)
    {
        if (push && sending) { SetStatus("Gönderim sürüyor, biraz bekleyin"); return; }
        if (push && path != current)
        {
            history.Add(current);
            if (history.Count > 60) history.RemoveAt(0);
        }
        current = path;
        txtPath.Text = path.Length > 0 ? path : Smb.Root(ip);
        LoadDir(path);
    }

    private void LoadDir(string path)
    {
        int mine = Begin();
        Thread t = new Thread(delegate()
        {
            SmbList l = Smb.List(path, 10000);
            try { BeginInvoke(new ListCb(OnDir), l, mine); } catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void OnDir(SmbList l, int mine)
    {
        if (!End(mine)) return;
        if (!l.Ok)
        {
            items.Clear();
            grid.Rows.Clear();
            string hint = l.Err == 5 ? "   -   'Kimlik' ile farklı kullanıcıyla bağlanmayı deneyin" : "";
            SetStatus("Açılamadı: " + Smb.ErrorText(l.Err) + hint);
            return;
        }
        items = l.Items;
        Fill();
    }

    private int Begin()
    {
        seq++;
        SetStatus("Okunuyor...");
        grid.Enabled = false;
        return seq;
    }

    private bool End(int mine)
    {
        if (mine != seq) return false;
        grid.Enabled = true;
        return true;
    }

    private void Fill()
    {
        grid.Rows.Clear();

        if (current.Length == 0)
        {
            List<Share> list = new List<Share>();
            foreach (Share sh in shares)
            {
                if (!ckHidden.Checked && sh.Hidden) continue;
                list.Add(sh);
            }
            list.Sort(delegate(Share a, Share b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });

            int browsable = 0;
            foreach (Share sh in list)
            {
                if (sh.Browsable) browsable++;
                int i = grid.Rows.Add(sh.Name, sh.TypeText, sh.Browsable ? "" : "-", "", sh.Remark);
                grid.Rows[i].Tag = sh;
                if (!sh.Browsable) grid.Rows[i].Cells[0].Style.ForeColor = Color.Gray;
                else if (sh.Hidden) grid.Rows[i].Cells[0].Style.ForeColor = Color.FromArgb(150, 110, 30);
            }
            SetStatus(list.Count + " paylaşım (" + browsable + " klasör)  -  içine girmek için çift tıklayın");
            return;
        }

        List<FsItem> list2 = Sorted(items);
        long bytes = 0;
        int dirs = 0;
        foreach (FsItem it in list2)
        {
            if (it.IsDir) dirs++; else bytes += it.Size;
            int i = grid.Rows.Add(it.Name,
                it.IsDir ? "Klasör" : TypeOf(it.Name),
                it.IsDir ? "" : Smb.SizeText(it.Size),
                it.Modified.ToString("dd.MM.yyyy HH:mm"),
                "");
            grid.Rows[i].Tag = it;
            if (it.IsDir) grid.Rows[i].Cells[0].Style.Font = BoldFont;
        }
        SetStatus(list2.Count + " öğe (" + dirs + " klasör, " + Smb.SizeText(bytes) + ")  -  göndermek için sürükleyin");
    }

    private List<FsItem> Sorted(List<FsItem> src)
    {
        List<FsItem> list = new List<FsItem>(src);
        list.Sort(delegate(FsItem a, FsItem b)
        {
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            int r;
            if (sortCol == 2) r = a.Size.CompareTo(b.Size);
            else if (sortCol == 3) r = a.Modified.CompareTo(b.Modified);
            else r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            if (r == 0) r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return sortAsc ? r : -r;
        });
        return list;
    }

    private static string TypeOf(string name)
    {
        int i = name.LastIndexOf('.');
        if (i < 0 || i == name.Length - 1) return "Dosya";
        return name.Substring(i + 1).ToUpper() + " dosyası";
    }

    private void OnHeaderClick(object sender, DataGridViewCellMouseEventArgs e)
    {
        if (e.ColumnIndex < 2 || e.ColumnIndex > 3) return;
        if (sortCol == e.ColumnIndex) sortAsc = !sortAsc;
        else { sortCol = e.ColumnIndex; sortAsc = false; }
        Fill();
    }

    private void OnDoubleClick(object sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        Open(grid.Rows[e.RowIndex]);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter) { OpenSelected(); e.Handled = true; }
        else if (e.KeyCode == Keys.Back) { Back(); e.Handled = true; }
        else if (e.Alt && e.KeyCode == Keys.Up) { Up(); e.Handled = true; }
    }

    private void OpenSelected()
    {
        if (grid.SelectedRows.Count > 0) Open(grid.SelectedRows[0]);
    }

    private void Open(DataGridViewRow row)
    {
        object tag = row == null ? null : row.Tag;
        if (tag is Share)
        {
            Share sh = (Share)tag;
            if (!sh.Browsable) { SetStatus(sh.Name + " tarayıcıdan açılamıyor (" + sh.TypeText + ")"); return; }
            Go(Smb.Join(ip, sh.Name), true);
            return;
        }
        if (tag is FsItem)
        {
            FsItem it = (FsItem)tag;
            if (it.IsDir) { Go(it.Path, true); return; }
            try { Process.Start(it.Path); }
            catch (Exception e) { SetStatus("Açılamadı: " + e.Message); }
        }
    }

    private string SelectedPath()
    {
        if (grid.SelectedRows.Count > 0)
        {
            object tag = grid.SelectedRows[0].Tag;
            if (tag is FsItem) return ((FsItem)tag).Path;
            if (tag is Share) return Smb.Join(ip, ((Share)tag).Name);
        }
        return current.Length == 0 ? Smb.Root(ip) : current;
    }

    private void OpenExplorer(string path)
    {
        if (string.IsNullOrEmpty(path)) path = Smb.Root(ip);
        try { Process.Start("explorer.exe", "\"" + path + "\""); }
        catch (Exception e) { SetStatus("Explorer açılamadı: " + e.Message); }
    }

    private void CopyPath()
    {
        string p = SelectedPath();
        try { Clipboard.SetText(p); SetStatus("Kopyalandı: " + p); }
        catch { }
    }

    private void Reload(string path)
    {
        if (path.Length == 0) LoadShares();
        else Go(path, false);
    }

    private void Back()
    {
        if (history.Count == 0) return;
        string p = history[history.Count - 1];
        history.RemoveAt(history.Count - 1);
        current = p;
        txtPath.Text = p.Length > 0 ? p : Smb.Root(ip);
        if (p.Length == 0) LoadShares();
        else LoadDir(p);
    }

    private void Up()
    {
        if (current.Length == 0) return;
        string root = Smb.Root(ip);
        int cut = current.LastIndexOf('\\');
        if (cut <= root.Length) { LoadShares(); return; }
        Go(current.Substring(0, cut), true);
    }

    private void SaveSelected()
    {
        List<FsItem> pick = new List<FsItem>();
        foreach (DataGridViewRow row in grid.SelectedRows)
        {
            FsItem it = row.Tag as FsItem;
            if (it != null && !it.IsDir) pick.Add(it);
        }
        if (pick.Count == 0)
        {
            MessageBox.Show(this, "Önce en az bir dosya seçin.", "Kaydet",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using (FolderBrowserDialog fb = new FolderBrowserDialog())
        {
            fb.Description = "Dosyaların kaydedileceği klasörü seçin";
            if (fb.ShowDialog(this) != DialogResult.OK) return;

            int ok = 0;
            List<string> errs = new List<string>();
            foreach (FsItem it in pick)
            {
                string dst = Path.Combine(fb.SelectedPath, it.Name);
                try
                {
                    File.Copy(it.Path, dst, true);
                    ok++;
                    SetStatus(ok + " / " + pick.Count + " kopyalandı");
                }
                catch (Exception e) { errs.Add(it.Name + ": " + e.Message); }
            }

            if (errs.Count == 0)
            {
                SetStatus(ok + " dosya kaydedildi: " + fb.SelectedPath);
            }
            else
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(ok).Append(" dosya kopyalandı, ").Append(errs.Count).Append(" hata:\r\n");
                for (int i = 0; i < errs.Count && i < 8; i++) sb.Append(errs[i]).Append("\r\n");
                MessageBox.Show(this, sb.ToString(), "Kaydet", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private bool CanDrop(DragEventArgs e)
    {
        return !sending && current.Length > 0
            && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effect = DragDropEffects.None;
            return;
        }
        if (sending)
        {
            e.Effect = DragDropEffects.None;
            SetStatus("Gönderim sürüyor, biraz bekleyin");
            return;
        }
        if (current.Length == 0)
        {
            e.Effect = DragDropEffects.None;
            SetStatus("Göndermek için önce bir klasörün içine girin");
            return;
        }
        e.Effect = DragDropEffects.Copy;
        SetStatus("Bırakın - dosyalar " + current + " klasörüne gönderilir");
    }

    private void OnDragDrop(object sender, DragEventArgs e)
    {
        if (!CanDrop(e)) return;
        string[] paths = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (paths == null || paths.Length == 0) return;
        Send(paths);
    }

    private void Send(string[] paths)
    {
        sending = true;
        cancelSend = false;
        conflict = 0;
        grid.Enabled = false;
        pbSend.Maximum = paths.Length;
        pbSend.Value = 0;
        pbSend.Visible = true;
        lbSend.Visible = true;
        lbSend.Text = "0 / " + paths.Length;
        SetStatus("Gönderiliyor: " + current);

        string target = current;
        Thread t = new Thread(delegate()
        {
            int ok = 0, skip = 0;
            List<string> errs = new List<string>();
            foreach (string src in paths)
            {
                if (cancelSend) break;
                string name = Leaf(src);
                try
                {
                    string dst = target + @"\" + name;
                    if (Same(src, dst)) skip++;
                    else if (CopyInto(src, dst)) ok++;
                    else skip++;
                }
                catch (Exception ex) { errs.Add(name + ": " + ex.Message); }
                int count = ok + skip + errs.Count;
                try { BeginInvoke(new ProgCb(OnSendProg), count, "Gönderiliyor: " + ok + " / " + paths.Length); }
                catch { }
            }
            try { BeginInvoke(new DoneCb(OnSendDone), ok, skip, errs); }
            catch { }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void OnSendProg(int value, string text)
    {
        pbSend.Value = Math.Min(value, pbSend.Maximum);
        lbSend.Text = value + " / " + pbSend.Maximum;
        SetStatus(text);
    }

    private void OnSendDone(int ok, int skip, List<string> errs)
    {
        sending = false;
        cancelSend = false;
        grid.Enabled = true;
        pbSend.Visible = false;
        lbSend.Visible = false;
        Reload(current);

        if (errs.Count > 0)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(ok).Append(" öğe gönderildi");
            if (skip > 0) sb.Append(", ").Append(skip).Append(" atlandı");
            sb.Append(", ").Append(errs.Count).Append(" hata:\r\n");
            for (int i = 0; i < errs.Count && i < 10; i++) sb.Append(errs[i]).Append("\r\n");
            MessageBox.Show(this, sb.ToString(), "Dosya gönder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetStatus(ok + " öğe gönderildi" + (skip > 0 ? "  (" + skip + " atlandı)" : "") + "  -  " + current);
    }

    private bool CopyInto(string src, string dst)
    {
        if (Directory.Exists(src))
        {
            if (!Directory.Exists(dst)) Directory.CreateDirectory(dst);
            bool all = true;
            foreach (string f in Directory.GetFiles(src))
            {
                if (!CopyInto(f, dst + @"\" + Leaf(f))) all = false;
            }
            foreach (string d in Directory.GetDirectories(src))
            {
                if (!CopyInto(d, dst + @"\" + Leaf(d))) all = false;
            }
            return all;
        }

        if (File.Exists(dst))
        {
            AskConflict(Leaf(dst));
            if (conflict == 2) return false;
        }
        File.Copy(src, dst, true);
        return true;
    }

    private void AskConflict(string name)
    {
        if (conflict != 0) return;
        DialogResult r = DialogResult.Cancel;
        if (IsHandleCreated)
        {
            Invoke(new MethodInvoker(delegate()
            {
                r = MessageBox.Show(this,
                    "\"" + name + "\" hedefte zaten var.\r\n\r\nEvet  -  tümü üzerine yazılır\r\nHayır  -  var olanlar atlanır\r\nİptal  -  gönderim durdurulur",
                    "Dosya gönder", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            }));
        }
        else
        {
            r = MessageBox.Show(this, "\"" + name + "\" hedefte zaten var.", "Dosya gönder",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        }

        if (r == DialogResult.Yes) conflict = 1;
        else if (r == DialogResult.No) conflict = 2;
        else { cancelSend = true; throw new Exception("gönderim iptal edildi"); }
    }

    private static string Leaf(string p)
    {
        p = p.TrimEnd('\\');
        int i = p.LastIndexOf('\\');
        return i < 0 ? p : p.Substring(i + 1);
    }

    private static bool Same(string a, string b)
    {
        return a.TrimEnd('\\').Equals(b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    private void Credentials()
    {
        string target = current.Length == 0 ? Smb.Root(ip) : current;
        using (CredForm cf = new CredForm(ip, target))
        {
            if (cf.ShowDialog(this) == DialogResult.OK) Reload(current);
        }
    }

    public bool ShareFound
    {
        get { return shares.Count > 0; }
    }

    public string Summary()
    {
        return Smb.Summarize(shares);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        seq++;
        base.OnFormClosing(e);
    }
}

public class CredForm : Form
{
    private string target;
    private TextBox tbUser = new TextBox();
    private TextBox tbPass = new TextBox();
    private TextBox tbDomain = new TextBox();

    public CredForm(string ip, string target)
    {
        this.target = target;

        Text = "Kimlik bilgileri - " + ip;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(400, 208);
        StartPosition = FormStartPosition.CenterParent;

        Row("Kullanıcı", 14, tbUser);
        tbPass.UseSystemPasswordChar = true;
        Row("Şifre", 48, tbPass);
        Row("Etki alanı", 82, tbDomain);

        Label hint = new Label();
        hint.AutoSize = false;
        hint.SetBounds(14, 110, 372, 36);
        hint.ForeColor = Color.DimGray;
        hint.Text = "Alanları boş bırakırsanız geçerli Windows oturumunuz kullanılır.\r\nHedef: " + target;
        Controls.Add(hint);

        Button btOk = new Button();
        btOk.Text = "Bağlan";
        btOk.SetBounds(14, 164, 100, 28);
        btOk.FlatStyle = FlatStyle.Flat;
        btOk.BackColor = Color.FromArgb(0, 130, 90);
        btOk.ForeColor = Color.White;
        btOk.Click += delegate { ConnectNow(); };
        Controls.Add(btOk);

        Button btOff = new Button();
        btOff.Text = "Oturumu Kapat";
        btOff.SetBounds(120, 164, 110, 28);
        btOff.FlatStyle = FlatStyle.Flat;
        btOff.Click += delegate { Smb.Disconnect(target); DialogResult = DialogResult.OK; Close(); };
        Controls.Add(btOff);

        Button btCancel = new Button();
        btCancel.Text = "Kapat";
        btCancel.SetBounds(322, 164, 64, 28);
        btCancel.FlatStyle = FlatStyle.Flat;
        btCancel.DialogResult = DialogResult.Cancel;
        Controls.Add(btCancel);

        AcceptButton = btOk;
        CancelButton = btCancel;
    }

    private void Row(string label, int y, TextBox box)
    {
        Label lb = new Label();
        lb.Text = label;
        lb.AutoSize = true;
        lb.SetBounds(14, y + 3, 80, 18);
        lb.ForeColor = Color.DimGray;
        Controls.Add(lb);
        box.SetBounds(96, y, 290, 23);
        Controls.Add(box);
    }

    private void ConnectNow()
    {
        string user = tbUser.Text.Trim();
        string pass = tbPass.Text;
        string domain = tbDomain.Text.Trim();
        if (user.Length > 0 && domain.Length > 0 && user.IndexOf('\\') < 0) user = domain + "\\" + user;

        if (user.Length == 0 && pass.Length == 0)
        {
            Smb.Disconnect(target);
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        int rc = Smb.Connect(target, user, pass);
        if (rc == 0)
        {
            DialogResult = DialogResult.OK;
            Close();
        }
        else
        {
            MessageBox.Show(this, "Bağlanılamadı: " + Smb.ErrorText(rc), target,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
