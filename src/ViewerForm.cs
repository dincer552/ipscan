using System;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

public class ViewerBox : PictureBox
{
    public ViewerBox()
    {
        SetStyle(ControlStyles.Selectable, true);
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        SizeMode = PictureBoxSizeMode.Zoom;
        BackColor = Color.FromArgb(30, 30, 34);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        base.OnMouseDown(e);
    }
}

public class ViewerForm : Form
{
    private string ip;
    private int port;
    private string code;

    private TcpClient client;
    private NetworkStream ns;
    private volatile bool open;
    private object wlock = new object();

    private ViewerBox box = new ViewerBox();
    private CheckBox ckControl = new CheckBox();
    private Button btFull = new Button();
    private Button btReconnect = new Button();
    private Button btClose = new Button();
    private Label lbStatus = new Label();
    private Label lbTitle = new Label();
    private int imgW, imgH;
    private bool full;
    private Rectangle restoreBounds;

    public ViewerForm(string host, int remotePort, string accessCode)
    {
        ip = host;
        port = remotePort;
        code = accessCode;
        Build();
        Shown += delegate { Connect(); };
        FormClosing += delegate { open = false; CloseSocket(); };
    }

    private void Build()
    {
        Text = "Uzak ekran - " + ip;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.FromArgb(245, 246, 248);
        ClientSize = new Size(1000, 640);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;

        Panel top = new Panel();
        top.SetBounds(0, 0, 1000, 40);
        top.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        top.BackColor = Color.FromArgb(240, 241, 243);
        Controls.Add(top);

        lbTitle.Text = "Bağlanıyor: " + ip;
        lbTitle.AutoSize = true;
        lbTitle.ForeColor = Color.DimGray;
        lbTitle.Location = new Point(10, 12);
        top.Controls.Add(lbTitle);

        ckControl.Text = "Fare ve klavye kontrolü";
        ckControl.AutoSize = true;
        ckControl.Checked = true;
        ckControl.Location = new Point(200, 11);
        ckControl.CheckedChanged += delegate { FocusBox(); };
        top.Controls.Add(ckControl);

        // btFull
        btFull.Text = "Tam ekran";
        btFull.SetBounds(390, 8, 96, 24);
        btFull.FlatStyle = FlatStyle.Flat;
        btFull.BackColor = Color.White;
        btFull.Click += delegate { ToggleFull(); };
        top.Controls.Add(btFull);

        btReconnect.Text = "Yeniden bağlan";
        btReconnect.SetBounds(492, 8, 116, 24);
        btReconnect.FlatStyle = FlatStyle.Flat;
        btReconnect.BackColor = Color.White;
        btReconnect.Click += delegate { Reconnect(); };
        top.Controls.Add(btReconnect);

        btClose.Text = "Kapat";
        btClose.SetBounds(894, 8, 96, 24);
        btClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        btClose.FlatStyle = FlatStyle.Flat;
        btClose.BackColor = Color.White;
        btClose.Click += delegate { Close(); };
        top.Controls.Add(btClose);

        box.SetBounds(0, 40, 1000, 576);
        box.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(box);

        lbStatus.AutoSize = false;
        lbStatus.SetBounds(0, 616, 1000, 22);
        lbStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        lbStatus.BackColor = Color.FromArgb(240, 241, 243);
        lbStatus.ForeColor = Color.DimGray;
        lbStatus.Text = "Çıkmak için Ctrl+Alt+F12";
        lbStatus.Padding = new Padding(8, 4, 0, 0);
        Controls.Add(lbStatus);

        box.MouseDown += new MouseEventHandler(OnMouseDown);
        box.MouseUp += new MouseEventHandler(OnMouseUp);
        box.MouseMove += new MouseEventHandler(OnMouseMove);
        box.MouseWheel += new MouseEventHandler(OnMouseWheel);
        Activated += delegate { FocusBox(); };
    }

    private void FocusBox()
    {
        try { box.Focus(); } catch { }
    }

    private void SetStatus(string s)
    {
        lbStatus.Text = s + "     -     çıkış: Ctrl+Alt+F12";
    }

    private void ToggleFull()
    {
        if (!full)
        {
            restoreBounds = Bounds;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.PrimaryScreen.Bounds;
            topBar().Visible = false;
            full = true;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = restoreBounds;
            topBar().Visible = true;
            full = false;
        }
        FocusBox();
    }

    private Panel topBar()
    {
        foreach (Control c in Controls) if (c is Panel) return (Panel)c;
        return null;
    }

    private void Connect()
    {
        open = true;
        lbTitle.Text = "Bağlanıyor: " + ip;
        SetStatus("Bağlanıyor...");

        Thread t = new Thread(delegate()
        {
            try
            {
                client = new TcpClient();
                IAsyncResult ar = client.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(6000, false)) throw new Exception("Bağlantı zaman aşımına uğradı");
                client.EndConnect(ar);
                client.ReceiveTimeout = 15000;
                ns = client.GetStream();

                string hello = ReadLine();
                if (hello == null || !hello.StartsWith("HELLO "))
                    throw new Exception("Karşı makine uzak ekran vermiyor");

                string[] hp = hello.Split(' ');
                string nonce = hp.Length > 3 ? hp[3] : "";
                Send("AUTH " + RemoteServer.Hash(nonce, code));

                string res = ReadLine();
                if (res == null) throw new Exception("Yanıt alınamadı");
                if (res.StartsWith("ERR")) throw new Exception(res.Substring(4).Trim());

                try { BeginInvoke(new Action<string>(SetStatus), "Bağlı"); } catch { }
                try { BeginInvoke(new Action<string>(SetTitle), "Uzak ekran - " + ip); } catch { }

                ReadFrames();
            }
            catch (Exception e)
            {
                if (open)
                {
                    try { BeginInvoke(new Action<string>(Failed), e.Message); } catch { }
                }
            }
            finally { open = false; }
        });
        t.IsBackground = true;
        t.Start();
    }

    private void SetTitle(string s)
    {
        Text = s;
        lbTitle.Text = s;
    }

    private void Failed(string message)
    {
        open = false;
        CloseSocket();
        SetStatus("Bağlanamadı: " + message);
        lbTitle.Text = "Bağlanamadı: " + ip;
        MessageBox.Show(this,
            "Bağlanılamadı: " + message + "\n\n" +
            "Karşı makinede IP Tarayıcı açık ve 'Uzak bağlantıya izin ver' seçili olmalı.\n" +
            "Ayrıca güvenlik duvarında " + port + " portuna izin verilmelidir.",
            "Uzak ekran", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ReadFrames()
    {
        while (open)
        {
            string head = ReadLine();
            if (head == null) break;
            if (!head.StartsWith("FRAME ")) continue;
            int len;
            if (!int.TryParse(head.Substring(6).Trim(), out len) || len <= 0 || len > 8000000) continue;

            byte[] buf = new byte[len];
            int got = 0;
            while (got < len)
            {
                int r = ns.Read(buf, got, len - got);
                if (r <= 0) return;
                got += r;
            }

            Bitmap copy = null;
            try
            {
                using (MemoryStream ms = new MemoryStream(buf))
                using (Image img = Image.FromStream(ms))
                {
                    copy = new Bitmap(img);
                }
            }
            catch { continue; }

            imgW = copy.Width;
            imgH = copy.Height;
            try { BeginInvoke(new Action<Bitmap>(ShowFrame), copy); }
            catch { copy.Dispose(); }
        }
    }

    private void ShowFrame(Bitmap b)
    {
        Bitmap old = box.Image as Bitmap;
        box.Image = b;
        if (old != null) old.Dispose();
    }

    private string ReadLine()
    {
        StringBuilder sb = new StringBuilder();
        while (true)
        {
            int b = ns.ReadByte();
            if (b < 0) return null;
            if (b == '\n') break;
            if (b != '\r') sb.Append((char)b);
            if (sb.Length > 200) return sb.ToString();
        }
        return sb.ToString();
    }

    private void Send(string line)
    {
        if (!open || ns == null) return;
        try
        {
            byte[] b = Encoding.ASCII.GetBytes(line + "\r\n");
            lock (wlock) ns.Write(b, 0, b.Length);
        }
        catch { }
    }

    private void CloseSocket()
    {
        try { if (ns != null) ns.Close(); } catch { }
        try { if (client != null) client.Close(); } catch { }
        ns = null;
        client = null;
    }

    private void Reconnect()
    {
        open = false;
        CloseSocket();
        Connect();
    }

    private bool Map(MouseEventArgs e, out int nx, out int ny)
    {
        nx = 0;
        ny = 0;
        if (imgW == 0 || imgH == 0) return false;
        int cw = box.ClientSize.Width, ch = box.ClientSize.Height;
        double s = Math.Min((double)cw / imgW, (double)ch / imgH);
        if (s <= 0) return false;
        double dw = imgW * s, dh = imgH * s;
        double ox = (cw - dw) / 2.0, oy = (ch - dh) / 2.0;
        double fx = (e.X - ox) / dw, fy = (e.Y - oy) / dh;
        if (fx < 0 || fx > 1 || fy < 0 || fy > 1) return false;
        nx = (int)Math.Round(fx * 65535.0);
        ny = (int)Math.Round(fy * 65535.0);
        return true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        int nx, ny;
        if (!ckControl.Checked || !Map(e, out nx, out ny)) return;
        Send("MM " + nx + " " + ny);
    }

    private void OnMouseDown(object sender, MouseEventArgs e)
    {
        int nx, ny;
        if (!ckControl.Checked || !Map(e, out nx, out ny)) return;
        int btn = e.Button == MouseButtons.Right ? 1 : (e.Button == MouseButtons.Middle ? 2 : 0);
        Send("MM " + nx + " " + ny);
        Send("MD " + btn);
    }

    private void OnMouseUp(object sender, MouseEventArgs e)
    {
        if (!ckControl.Checked) return;
        int btn = e.Button == MouseButtons.Right ? 1 : (e.Button == MouseButtons.Middle ? 2 : 0);
        Send("MU " + btn);
    }

    private void OnMouseWheel(object sender, MouseEventArgs e)
    {
        if (!ckControl.Checked) return;
        Send("MW " + e.Delta);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Control && e.Alt && e.KeyCode == Keys.F12)
        {
            Close();
            e.Handled = true;
            return;
        }
        if (ckControl.Checked) Send("KD " + (int)e.KeyCode);
        e.SuppressKeyPress = false;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Control && e.Alt && e.KeyCode == Keys.F12) return;
        if (ckControl.Checked) Send("KU " + (int)e.KeyCode);
    }
}
