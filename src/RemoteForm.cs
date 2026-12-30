using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

public class CodeForm : Form
{
    private TextBox tb = new TextBox();

    public CodeForm(string ip, string preset)
    {
        Text = "Uzak ekran";
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(360, 132);

        Label lb = new Label();
        lb.Text = ip + " için erişim kodu:";
        lb.AutoSize = true;
        lb.SetBounds(16, 16, 10, 16);
        Controls.Add(lb);

        tb.SetBounds(16, 40, 200, 26);
        tb.MaxLength = 12;
        tb.Text = preset ?? "";
        tb.Font = new Font("Consolas", 12f);
        Controls.Add(tb);

        Button ok = new Button();
        ok.Text = "Bağlan";
        ok.SetBounds(232, 38, 112, 28);
        ok.FlatStyle = FlatStyle.Flat;
        ok.BackColor = Color.FromArgb(0, 140, 96);
        ok.ForeColor = Color.White;
        ok.Click += delegate { if (tb.Text.Trim().Length > 0) { DialogResult = DialogResult.OK; Close(); } };
        Controls.Add(ok);

        Label hint = new Label();
        hint.Text = "Kod, karşı makinedeki Uzak Ekran penceresinde yazar.";
        hint.AutoSize = true;
        hint.ForeColor = Color.DimGray;
        hint.SetBounds(16, 82, 10, 16);
        Controls.Add(hint);

        AcceptButton = ok;
        Shown += delegate { tb.Focus(); };
    }

    public string Value { get { return tb.Text.Trim(); } }
}

public class RemoteForm : Form
{
    private RemotePrefs prefs;
    private Form owner;

    private CheckBox ckEnable = new CheckBox();
    private CheckBox ckAsk = new CheckBox();
    private NumericUpDown nudPort = new NumericUpDown();
    private TextBox tbCode = new TextBox();
    private Label lbStatus = new Label();
    private TextBox tbLog = new TextBox();

    public static Dictionary<string, string> Codes = new Dictionary<string, string>();

    public RemoteForm(Form mainForm)
    {
        owner = mainForm;
        prefs = Remote.Prefs ?? RemotePrefs.Load();
        Build();
        RefreshView();
        Load += delegate { Hook(); };
        FormClosing += delegate { Unhook(); };
    }

    private void Build()
    {
        Text = "Uzak Ekran";
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.White;
        ClientSize = new Size(560, 452);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        GroupBox gb = new GroupBox();
        gb.Text = "Bu bilgisayar";
        gb.SetBounds(12, 10, 536, 148);
        Controls.Add(gb);

        ckEnable.Text = "Uzak bağlantıya izin ver (bu makine dinlensin)";
        ckEnable.AutoSize = true;
        ckEnable.SetBounds(16, 24, 10, 20);
        ckEnable.CheckedChanged += delegate { EnableChanged(); };
        gb.Controls.Add(ckEnable);

        Label lp = new Label();
        lp.Text = "Port";
        lp.AutoSize = true;
        lp.SetBounds(16, 56, 10, 16);
        gb.Controls.Add(lp);

        nudPort.SetBounds(56, 52, 84, 24);
        nudPort.Minimum = 1024;
        nudPort.Maximum = 65535;
        nudPort.Value = 48100;
        nudPort.Validated += delegate { PortChanged(); };
        gb.Controls.Add(nudPort);

        Label lc = new Label();
        lc.Text = "Erişim kodu";
        lc.AutoSize = true;
        lc.SetBounds(156, 56, 10, 16);
        gb.Controls.Add(lc);

        tbCode.SetBounds(240, 52, 96, 24);
        tbCode.ReadOnly = true;
        tbCode.BackColor = Color.White;
        tbCode.Font = new Font("Consolas", 11f);
        gb.Controls.Add(tbCode);

        Button btNew = new Button();
        btNew.Text = "Yeni kod";
        btNew.SetBounds(344, 50, 84, 26);
        btNew.FlatStyle = FlatStyle.Flat;
        btNew.BackColor = Color.FromArgb(240, 241, 243);
        btNew.Click += delegate { prefs.Code = RemotePrefs.NewCode(); prefs.Save(); RefreshView(); };
        gb.Controls.Add(btNew);

        Button btCopy = new Button();
        btCopy.Text = "Kopyala";
        btCopy.SetBounds(434, 50, 84, 26);
        btCopy.FlatStyle = FlatStyle.Flat;
        btCopy.BackColor = Color.FromArgb(240, 241, 243);
        btCopy.Click += delegate { try { Clipboard.SetText(prefs.Code); } catch { } };
        gb.Controls.Add(btCopy);

        ckAsk.Text = "Bağlanmak isteyeni her seferinde onayla";
        ckAsk.AutoSize = true;
        ckAsk.SetBounds(16, 92, 10, 20);
        ckAsk.CheckedChanged += delegate { prefs.AskFirst = ckAsk.Checked; prefs.Save(); };
        gb.Controls.Add(ckAsk);

        Label lh = new Label();
        lh.Text = "Kapalı bırakılırsa kodu bilen anında bağlanır (makinenin başında biri olmayabilir).";
        lh.AutoSize = true;
        lh.ForeColor = Color.DimGray;
        lh.SetBounds(32, 114, 10, 16);
        gb.Controls.Add(lh);

        Button btFire = new Button();
        btFire.Text = "Güvenlik duvarı izni ekle";
        btFire.SetBounds(12, 168, 200, 26);
        btFire.FlatStyle = FlatStyle.Flat;
        btFire.BackColor = Color.FromArgb(240, 241, 243);
        btFire.Click += delegate { Firewall(); };
        Controls.Add(btFire);

        Label lf = new Label();
        lf.Text = "İlk kurulumda bir kez gerekir (yönetici onayı ister).";
        lf.AutoSize = true;
        lf.ForeColor = Color.DimGray;
        lf.SetBounds(220, 173, 10, 16);
        Controls.Add(lf);

        lbStatus.AutoSize = false;
        lbStatus.SetBounds(12, 206, 376, 22);
        lbStatus.ForeColor = Color.FromArgb(0, 100, 170);
        lbStatus.Text = "";
        Controls.Add(lbStatus);

        Button btKick = new Button();
        btKick.Text = "Bağlantıyı kes";
        btKick.SetBounds(400, 202, 148, 26);
        btKick.FlatStyle = FlatStyle.Flat;
        btKick.BackColor = Color.FromArgb(240, 241, 243);
        btKick.Click += delegate { if (Remote.Server != null) Remote.Server.Disconnect(); };
        Controls.Add(btKick);

        tbLog.SetBounds(12, 238, 536, 170);
        tbLog.Multiline = true;
        tbLog.ReadOnly = true;
        tbLog.ScrollBars = ScrollBars.Vertical;
        tbLog.BackColor = Color.White;
        tbLog.Font = new Font("Consolas", 8.5f);
        tbLog.WordWrap = false;
        Controls.Add(tbLog);

        Button btClose = new Button();
        btClose.Text = "Kapat";
        btClose.SetBounds(448, 418, 100, 26);
        btClose.FlatStyle = FlatStyle.Flat;
        btClose.BackColor = Color.FromArgb(240, 241, 243);
        btClose.Click += delegate { Close(); };
        Controls.Add(btClose);

        CancelButton = btClose;
    }

    private void Hook()
    {
        if (Remote.Server != null)
        {
            Remote.Server.Log = Append;
            foreach (string s in Remote.Server.History) Append(s);
        }
        RefreshView();
    }

    private void Unhook()
    {
        if (Remote.Server != null) Remote.Server.Log = null;
    }

    private void Append(string line)
    {
        try
        {
            if (!IsHandleCreated) return;
            BeginInvoke(new Action<string>(delegate(string s)
            {
                tbLog.AppendText(s + "\r\n");
            }), line);
        }
        catch { }
    }

    private void RefreshView()
    {
        ckEnable.Checked = prefs.Enabled;
        ckAsk.Checked = prefs.AskFirst;
        if (nudPort.Value != prefs.Port) nudPort.Value = prefs.Port;
        tbCode.Text = prefs.Code;

        RemoteServer s = Remote.Server;
        if (!prefs.Enabled) lbStatus.Text = "Kapalı - başka bilgisayarlar bağlanamaz";
        else if (s != null && s.Listening)
        {
            lbStatus.Text = s.Peer.Length > 0
                ? "Bağlı: " + s.Peer + "   (port " + prefs.Port + ")"
                : "Dinleniyor, port " + prefs.Port + " - kodu bilen bağlanabilir";
        }
        else lbStatus.Text = "Başlatılamadı - port kullanımda olabilir";
    }

    private void EnableChanged()
    {
        prefs.Enabled = ckEnable.Checked;
        prefs.Save();
        Remote.Start(owner);
        RefreshView();
    }

    private void PortChanged()
    {
        int p = (int)nudPort.Value;
        if (p == prefs.Port) return;
        prefs.Port = p;
        prefs.Save();
        Remote.Start(owner);
        RefreshView();
    }

    private void Firewall()
    {
        string rule = "IP Tarayici - Uzak Ekran";
        string args = "advfirewall firewall add rule name=\"" + rule + "\" dir=in action=allow protocol=TCP localport="
            + prefs.Port;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("netsh", args);
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.CreateNoWindow = true;
            Process.Start(psi);
            Append(DateTime.Now.ToString("HH:mm:ss") + "  Güvenlik duvarı kuralı eklendi (port " + prefs.Port + ")");
        }
        catch (Exception e)
        {
            Append(DateTime.Now.ToString("HH:mm:ss") + "  Güvenlik duvarı kuralı eklenemedi: " + e.Message);
        }
    }
}
