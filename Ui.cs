using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Shared dark palette and the small QR + log window.
static class Theme
{
    public static readonly Color Bg = Color.FromArgb(18, 20, 24);
    public static readonly Color Surface = Color.FromArgb(30, 34, 40);
    public static readonly Color Field = Color.FromArgb(23, 26, 31);
    public static readonly Color Line = Color.FromArgb(52, 58, 68);
    public static readonly Color Text = Color.FromArgb(228, 232, 238);
    public static readonly Color Dim = Color.FromArgb(146, 154, 166);
    public static readonly Color Green = Color.FromArgb(44, 160, 92);
    public static readonly Color Red = Color.FromArgb(206, 68, 58);

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public static void Button(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = Line;
        button.BackColor = Surface;
        button.ForeColor = Text;
    }

    // Dark title bar on Windows 10+; older systems keep the light one.
    public static void DarkTitle(Form form)
    {
        int on = 1;
        try { DwmSetWindowAttribute(form.Handle, 20, ref on, sizeof(int)); }
        catch { }
    }
}

class DarkForm : Form
{
    public DarkForm()
    {
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9f);
        ShowIcon = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitle(this);
    }
}

class DetailsForm : DarkForm
{
    public readonly ListBox IpList = new ListBox();
    public readonly PictureBox Qr = new PictureBox();
    public readonly TextBox Log = new TextBox();
    public event Action<int> UrlSelected;
    public event Action ClearRequested;
    bool syncing;

    public DetailsForm()
    {
        Text = "httpsServer - QR & log";
        ClientSize = new Size(400, 560);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        IpList.SetBounds(12, 12, 376, 52);
        IpList.BorderStyle = BorderStyle.None;
        IpList.IntegralHeight = false;
        IpList.BackColor = Theme.Field;
        IpList.ForeColor = Theme.Text;
        IpList.Font = new Font("Consolas", 9f);
        IpList.SelectedIndexChanged += delegate
        {
            if (syncing || UrlSelected == null) return;
            UrlSelected(IpList.SelectedIndex);
        };

        Qr.SetBounds(12, 72, 376, 300);
        Qr.SizeMode = PictureBoxSizeMode.CenterImage;
        Qr.BackColor = Theme.Surface;

        Log.SetBounds(12, 380, 376, 124);
        Log.Multiline = true;
        Log.ReadOnly = true;
        Log.ScrollBars = ScrollBars.Vertical;
        Log.BorderStyle = BorderStyle.None;
        Log.BackColor = Theme.Field;
        Log.ForeColor = Theme.Text;
        Log.Font = new Font("Consolas", 8.5f);

        Button clear = new Button();
        clear.Text = "Clear log";
        clear.SetBounds(296, 512, 92, 28);
        Theme.Button(clear);
        clear.Click += delegate
        {
            Log.Clear();
            if (ClearRequested != null) ClearRequested();
        };

        Controls.Add(IpList);
        Controls.Add(Qr);
        Controls.Add(Log);
        Controls.Add(clear);
    }

    public void SetUrls(List<string> urls, int index)
    {
        syncing = true;
        IpList.BeginUpdate();
        try
        {
            IpList.Items.Clear();
            if (urls != null) foreach (string url in urls) IpList.Items.Add(url);
            if (urls != null && urls.Count > 0)
                IpList.SelectedIndex = Math.Max(0, Math.Min(index, urls.Count - 1));
        }
        finally
        {
            IpList.EndUpdate();
            syncing = false;
        }
    }
}
