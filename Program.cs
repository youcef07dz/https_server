using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e) { Report("UI error", e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { Report("Background error", e.ExceptionObject as Exception); };
        Application.Run(new MainForm());
    }

    // Last line of defence: tell the user, and keep a copy next to the exe.
    static void Report(string what, Exception error)
    {
        try
        {
            File.AppendAllText(Path.Combine(Application.StartupPath, "httpsServer.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + what + Environment.NewLine +
                (error == null ? "unknown error" : error.ToString()) + Environment.NewLine + Environment.NewLine);
        }
        catch { }
        try
        {
            MessageBox.Show(what + ":" + Environment.NewLine + Environment.NewLine +
                (error == null ? "unknown error" : error.Message),
                "httpsServer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch { }
    }
}

class MainForm : DarkForm
{
    // Server state machine: Stopped --START--> Running --STOP--> Stopped.
    // Button text/colour and field enablement are derived from this one value, never tracked separately.
    enum ServerState { Stopped, Running }

    readonly TextBox folderBox = new TextBox();
    readonly TextBox portBox = new TextBox();
    readonly Button browseBtn = new Button();
    readonly Button toggleBtn = new Button();
    readonly Button detailBtn = new Button();
    readonly Label statusLabel = new Label();
    readonly List<string> urls = new List<string>();
    readonly StringBuilder logText = new StringBuilder();
    DetailsForm details;
    int urlIndex;
    FileServer server;
    ServerState state = ServerState.Stopped;

    public MainForm()
    {
        Text = "httpsServer";
        ClientSize = new Size(560, 132);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Label folderLabel = new Label();
        folderLabel.Text = "Folder";
        folderLabel.AutoSize = true;
        folderLabel.ForeColor = Theme.Dim;
        folderLabel.Location = new Point(14, 17);

        folderBox.SetBounds(66, 12, 396, 24);
        folderBox.BorderStyle = BorderStyle.FixedSingle;
        folderBox.BackColor = Theme.Field;
        folderBox.ForeColor = Theme.Text;
        folderBox.Text = Application.StartupPath;

        browseBtn.Text = "Browse...";
        browseBtn.SetBounds(468, 12, 80, 26);
        Theme.Button(browseBtn);
        browseBtn.Click += delegate { Browse(); };

        Label portLabel = new Label();
        portLabel.Text = "Port";
        portLabel.AutoSize = true;
        portLabel.ForeColor = Theme.Dim;
        portLabel.Location = new Point(14, 60);

        portBox.SetBounds(66, 55, 74, 24);
        portBox.BorderStyle = BorderStyle.FixedSingle;
        portBox.BackColor = Theme.Field;
        portBox.ForeColor = Theme.Text;
        portBox.Text = "8080";

        toggleBtn.Text = "START";
        toggleBtn.SetBounds(152, 50, 190, 36);
        toggleBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        toggleBtn.FlatStyle = FlatStyle.Flat;
        toggleBtn.FlatAppearance.BorderSize = 0;
        toggleBtn.BackColor = Theme.Green;
        toggleBtn.ForeColor = Color.White;
        toggleBtn.Click += delegate { if (state == ServerState.Running) StopServer(); else StartServer(); };

        detailBtn.Text = "QR / log";
        detailBtn.SetBounds(352, 50, 196, 36);
        Theme.Button(detailBtn);
        detailBtn.Click += delegate { ShowDetails(); };

        statusLabel.SetBounds(14, 98, 532, 22);
        statusLabel.ForeColor = Theme.Dim;
        statusLabel.AutoEllipsis = true;
        statusLabel.Text = "Ready. Choose a folder, pick a port, press START.";

        Controls.Add(folderLabel);
        Controls.Add(folderBox);
        Controls.Add(browseBtn);
        Controls.Add(portLabel);
        Controls.Add(portBox);
        Controls.Add(toggleBtn);
        Controls.Add(detailBtn);
        Controls.Add(statusLabel);

        FormClosing += delegate
        {
            try { StopServer(); }
            catch { }
        };
        Shown += delegate { folderBox.Select(folderBox.TextLength, 0); };

        AppendLog("Ready. Choose a folder, pick a port, press START.");
        AppendLog("The default folder is the one httpsServer.exe is in.");
    }

    void Browse()
    {
        try
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Folder to share";
                dialog.SelectedPath = folderBox.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK) folderBox.Text = dialog.SelectedPath;
            }
        }
        catch (Exception ex)
        {
            AppendLog("Could not open the folder picker: " + ex.Message, true);
        }
    }

    void StartServer()
    {
        if (state == ServerState.Running) return;
        string folder = folderBox.Text.Trim();
        if (folder.Length == 0)
        {
            AppendLog("Choose a folder first.", true);
            return;
        }
        if (!Directory.Exists(folder))
        {
            AppendLog("Folder not found: " + folder, true);
            return;
        }
        int port;
        if (!int.TryParse(portBox.Text.Trim(), out port) || port < 1 || port > 65535)
        {
            AppendLog("Port must be a number from 1 to 65535.", true);
            return;
        }

        FileServer candidate;
        try { candidate = new FileServer(folder, port); }
        catch (Exception ex)
        {
            AppendLog("Cannot use that folder: " + ex.Message, true);
            return;
        }

        candidate.Log += AppendLog;
        try { candidate.Start(); }
        catch (Exception ex)
        {
            candidate.Log -= AppendLog;
            AppendLog("Start failed: " + ex.Message, true);
            return;
        }
        server = candidate;

        try
        {
            urls.Clear();
            foreach (string ip in LocalIps()) urls.Add("https://" + ip + ":" + port + "/");
            urlIndex = 0;
            SyncDetails();

            string fullFolder = Path.GetFullPath(folder);
            AppendLog("Serving " + fullFolder);
            if (Path.GetDirectoryName(fullFolder) == null)
                AppendLog("Note: this shares the whole drive. Pick a subfolder to expose less.");
            AppendLog("Showing " + urls.Count + " local address" + (urls.Count == 1 ? "" : "es") + ". Open QR / log to scan one.");
            foreach (string url in urls) AppendLog("  " + url);
            AppendLog("HTTPS is self-signed (expires " + server.CertificateExpiry + "): on the phone tap Advanced > Proceed once.");
            AppendLog("To renew the certificate, run make-cert.ps1, then build.bat.");
            AppendLog("If the page does not load, allow httpsServer.exe in Windows Firewall.");
            SetStatus("Serving " + urls.Count + " address" + (urls.Count == 1 ? "" : "es") + " · " + urls[0], false);
        }
        catch (Exception ex)
        {
            AppendLog("Started, but the window could not update: " + ex.Message, true);
        }
        SetState(ServerState.Running);
    }

    void StopServer()
    {
        if (state == ServerState.Stopped) return;
        FileServer old = server;
        server = null;
        if (old != null)
        {
            old.Log -= AppendLog;
            try { old.Stop(); }
            catch (Exception ex) { AppendLog("Stop failed: " + ex.Message, true); }
            AppendLog("Stopped.");
            SetStatus("Stopped. Press START to serve again.", false);
        }
        try
        {
            urls.Clear();
            urlIndex = 0;
            SyncDetails();
        }
        catch (Exception ex)
        {
            AppendLog("Could not clear the address list: " + ex.Message, true);
        }
        SetState(ServerState.Stopped);
    }

    void ShowDetails()
    {
        try
        {
            if (details == null || details.IsDisposed)
            {
                details = new DetailsForm();
                details.UrlSelected += delegate(int index) { urlIndex = index; UpdateQr(); };
                details.ClearRequested += delegate { logText.Clear(); };
                details.Log.Text = logText.ToString();
                details.FormClosed += delegate { details = null; };
            }
            SyncDetails();
            details.Show(this);
            details.Activate();
        }
        catch (Exception ex)
        {
            details = null;
            AppendLog("Could not open the QR / log window: " + ex.Message, true);
        }
    }

    void SyncDetails()
    {
        try
        {
            if (details != null && !details.IsDisposed) details.SetUrls(urls, urlIndex);
            UpdateQr();
        }
        catch (Exception ex)
        {
            AppendLog("Could not update the QR / log window: " + ex.Message, true);
        }
    }

    void UpdateQr()
    {
        if (details == null || details.IsDisposed) return;
        try
        {
            Image old = details.Qr.Image;
            details.Qr.Image = null;
            if (old != null) old.Dispose();
            if (urlIndex < 0 || urlIndex >= urls.Count) return;
            details.Qr.Image = Qr.Render(urls[urlIndex], 260);
        }
        catch (Exception ex)
        {
            AppendLog("QR code failed: " + ex.Message, true);
        }
    }

    void SetState(ServerState next)
    {
        state = next;
        bool running = state == ServerState.Running;
        toggleBtn.Text = running ? "STOP" : "START";
        toggleBtn.BackColor = running ? Theme.Red : Theme.Green;
        folderBox.Enabled = !running;
        portBox.Enabled = !running;
        browseBtn.Enabled = !running;
    }

    void SetStatus(string text, bool error)
    {
        statusLabel.Text = text;
        statusLabel.ForeColor = error ? Theme.Red : Theme.Dim;
    }

    void AppendLog(string line)
    {
        AppendLog(line, false);
    }

    void AppendLog(string line, bool error)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action<string, bool>(AppendLog), line, error); }
            catch { }
            return;
        }
        try
        {
            string entry = DateTime.Now.ToString("HH:mm:ss") + "  " + line + "\r\n";
            if (logText.Length > 200000) logText.Clear();
            logText.Append(entry);
            if (details != null && !details.IsDisposed)
            {
                if (details.Log.TextLength > 200000) details.Log.Clear();
                details.Log.AppendText(entry);
            }
            if (error) SetStatus(line, true);
        }
        catch { }
    }

    static List<string> LocalIps()
    {
        List<string> preferred = new List<string>();
        List<string> lan = new List<string>();
        List<string> others = new List<string>();
        try
        {
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                bool isLan = ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                             ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                bool hasGateway = false;
                foreach (GatewayIPAddressInformation gw in ni.GetIPProperties().GatewayAddresses)
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork) hasGateway = true;

                foreach (UnicastIPAddressInformation info in ni.GetIPProperties().UnicastAddresses)
                {
                    if (info.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(info.Address)) continue;
                    string ip = info.Address.ToString();
                    List<string> list = hasGateway ? preferred : (isLan ? lan : others);
                    if (!list.Contains(ip)) list.Add(ip);
                }
            }
        }
        catch { }

        List<string> result = new List<string>(preferred);
        foreach (string ip in lan)
            if (!result.Contains(ip)) result.Add(ip);
        foreach (string ip in others)
            if (!result.Contains(ip)) result.Add(ip);
        if (result.Count == 0) result.Add("127.0.0.1");
        return result;
    }
}
