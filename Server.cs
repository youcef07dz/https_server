using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

// Minimal HTTPS static file server: GET/HEAD only, one request per connection.
// shortcut: no Range or keep-alive; TLS uses a self-signed certificate with a fixed key.
class FileServer
{
    static readonly Dictionary<string, string> Mime = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { ".html", "text/html; charset=utf-8" },
        { ".htm", "text/html; charset=utf-8" },
        { ".css", "text/css; charset=utf-8" },
        { ".js", "text/javascript; charset=utf-8" },
        { ".mjs", "text/javascript; charset=utf-8" },
        { ".json", "application/json; charset=utf-8" },
        { ".txt", "text/plain; charset=utf-8" },
        { ".md", "text/plain; charset=utf-8" },
        { ".svg", "image/svg+xml" },
        { ".png", "image/png" },
        { ".jpg", "image/jpeg" },
        { ".jpeg", "image/jpeg" },
        { ".gif", "image/gif" },
        { ".webp", "image/webp" },
        { ".ico", "image/x-icon" },
        { ".mp4", "video/mp4" },
        { ".webm", "video/webm" },
        { ".mp3", "audio/mpeg" },
        { ".ogg", "audio/ogg" },
        { ".wav", "audio/wav" },
        { ".pdf", "application/pdf" },
        { ".wasm", "application/wasm" },
        { ".zip", "application/zip" }
    };

    readonly string root;
    readonly int port;
    TcpListener listener;
    X509Certificate2 certificate;
    volatile bool running;

    public event Action<string> Log;

    public string CertificateExpiry
    {
        get
        {
            X509Certificate2 c = certificate;
            return c == null ? "?" : c.NotAfter.ToString("yyyy-MM-dd");
        }
    }

    public FileServer(string folder, int port)
    {
        string full = Path.GetFullPath(folder);
        root = full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar) : full;
        this.port = port;
    }

    public void Start()
    {
        X509Certificate2 cert = ServerCert.Load();
        if (!cert.HasPrivateKey)
            throw new InvalidOperationException("The certificate has no private key. Run make-cert.ps1, then build.bat.");
        if (cert.NotAfter < DateTime.Now)
            Raise("Warning: the certificate expired on " + cert.NotAfter.ToString("yyyy-MM-dd") + ". Run make-cert.ps1, then build.bat.");
        certificate = cert;

        TcpListener l = new TcpListener(IPAddress.Any, port);
        try { l.Start(); }
        catch
        {
            try { l.Stop(); }
            catch { }
            throw;
        }
        listener = l;
        running = true;
        Thread accept = new Thread(AcceptLoop);
        accept.IsBackground = true;
        accept.Start();
    }

    public void Stop()
    {
        running = false;
        TcpListener l = listener;
        listener = null;
        if (l != null)
        {
            try { l.Stop(); }
            catch { }
        }
        // Left to the GC on purpose: a handshake on another thread may still use it.
        certificate = null;
    }

    void AcceptLoop()
    {
        while (running)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch { if (!running) return; Thread.Sleep(100); continue; }
            if (client == null) continue;
            try { ThreadPool.QueueUserWorkItem(Handle, client); }
            catch (Exception ex)
            {
                try { client.Close(); }
                catch { }
                Raise("  could not hand off a connection: " + ex.Message);
            }
        }
    }

    void Handle(object state)
    {
        TcpClient client = (TcpClient)state;
        string who = "?";
        using (client)
        {
            SslStream ssl = null;
            try
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 60000;
                IPEndPoint remote = client.Client.RemoteEndPoint as IPEndPoint;
                if (remote != null) who = remote.Address.ToString();

                ssl = new SslStream(client.GetStream(), false);
                ssl.AuthenticateAsServer(certificate, false, SslProtocols.Tls12, false);
                Serve(ssl, who);
            }
            catch (AuthenticationException ex)
            {
                Raise(who + "  TLS handshake failed: " + ex.Message);
            }
            catch (IOException ex)
            {
                Raise(who + "  " + ex.Message);
            }
            catch (Exception ex)
            {
                Raise(who + "  error: " + ex.Message);
            }
            finally
            {
                if (ssl != null)
                {
                    try { ssl.Dispose(); }
                    catch { }
                }
            }
        }
    }

    void Serve(Stream stream, string who)
    {
        string head = ReadHead(stream);
        if (head == null) return;

        string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
        string[] parts = lines[0].Split(' ');
        if (parts.Length < 3)
        {
            SendStatus(stream, "400 Bad Request", "Bad request");
            Raise(who + "  400  bad request line");
            return;
        }

        string method = parts[0].ToUpperInvariant();
        string path = parts[1];

        if (method != "GET" && method != "HEAD")
        {
            SendStatus(stream, "405 Method Not Allowed", "Only GET and HEAD are supported.");
            Raise(who + "  405  " + method + " " + path);
            return;
        }

        int query = path.IndexOf('?');
        if (query >= 0) path = path.Substring(0, query);
        if (path.Length == 0 || path[0] != '/' || path.IndexOf('\0') >= 0)
        {
            SendStatus(stream, "400 Bad Request", "Bad path");
            Raise(who + "  400  " + path);
            return;
        }
        try { path = Uri.UnescapeDataString(path); }
        catch (Exception)
        {
            SendStatus(stream, "400 Bad Request", "Bad path");
            Raise(who + "  400  " + path);
            return;
        }

        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        }
        catch
        {
            SendStatus(stream, "400 Bad Request", "Bad path");
            Raise(who + "  400  " + path);
            return;
        }

        if (full != root && !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            SendStatus(stream, "403 Forbidden", "Forbidden");
            Raise(who + "  403  " + path);
            return;
        }

        if (Directory.Exists(full))
        {
            if (!path.EndsWith("/"))
            {
                SendRedirect(stream, path + "/");
                Raise(who + "  301  " + path + " -> " + path + "/");
                return;
            }
            string index = Path.Combine(full, "index.html");
            if (!File.Exists(index))
            {
                SendListing(stream, method, full, path, who);
                return;
            }
            full = index;
        }

        if (!File.Exists(full))
        {
            SendStatus(stream, "404 Not Found", "Not found: " + path);
            Raise(who + "  404  " + path);
            return;
        }

        FileInfo info;
        FileStream file;
        try
        {
            info = new FileInfo(full);
            file = File.OpenRead(full);
        }
        catch (UnauthorizedAccessException)
        {
            SendStatus(stream, "403 Forbidden", "No permission to read this file.");
            Raise(who + "  403  " + path);
            return;
        }
        catch (Exception ex)
        {
            SendStatus(stream, "500 Internal Server Error", "Cannot read this file.");
            Raise(who + "  500  " + path + "  " + ex.Message);
            return;
        }

        using (file)
        {
            string header = "HTTP/1.1 200 OK\r\nContent-Type: " + MimeType(full) +
                "\r\nContent-Length: " + info.Length +
                "\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (method == "GET") file.CopyTo(stream, 81920);
        }
        Raise(who + "  200  " + method + " " + path + "  (" + info.Length + " B)");
    }

    static string ReadHead(Stream stream)
    {
        List<byte> buffer = new List<byte>();
        while (true)
        {
            int b = stream.ReadByte();
            if (b < 0) return null;
            buffer.Add((byte)b);
            int n = buffer.Count;
            if (n >= 4 && buffer[n - 1] == '\n' && buffer[n - 2] == '\r' && buffer[n - 3] == '\n' && buffer[n - 4] == '\r')
                break;
            if (n > 65536) return null;
        }
        return Encoding.ASCII.GetString(buffer.ToArray());
    }

    static void SendStatus(Stream stream, string status, string message)
    {
        byte[] body = Encoding.UTF8.GetBytes(message + "\r\n");
        string head = "HTTP/1.1 " + status + "\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: " +
            body.Length + "\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
        byte[] header = Encoding.ASCII.GetBytes(head);
        stream.Write(header, 0, header.Length);
        stream.Write(body, 0, body.Length);
    }

    static void SendRedirect(Stream stream, string location)
    {
        string head = "HTTP/1.1 301 Moved Permanently\r\nLocation: " + location +
            "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
        byte[] header = Encoding.ASCII.GetBytes(head);
        stream.Write(header, 0, header.Length);
    }

    void SendListing(Stream stream, string method, string dir, string urlPath, string who)
    {
        StringBuilder html = new StringBuilder();
        html.Append("<!doctype html><meta charset=\"utf-8\">");
        html.Append("<title>Index of ").Append(Html(urlPath)).Append("</title>");
        html.Append("<style>body{font:15px system-ui,sans-serif;margin:24px;background:#131010;color:#e8e2e0}");
        html.Append("a{color:#7fb2ff;text-decoration:none}a:hover{text-decoration:underline}li{margin:5px 0}</style>");
        html.Append("<h3>Index of ").Append(Html(urlPath)).Append("</h3><ul>");
        if (urlPath != "/") html.Append("<li><a href=\"../\">../</a></li>");

        string[] dirs;
        string[] files;
        try
        {
            dirs = Directory.GetDirectories(dir);
            files = Directory.GetFiles(dir);
        }
        catch (Exception ex)
        {
            SendStatus(stream, "500 Internal Server Error", "Cannot list this folder.");
            Raise(who + "  500  " + urlPath + "  " + ex.Message);
            return;
        }
        Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string d in dirs)
        {
            string name = Path.GetFileName(d);
            html.Append("<li><a href=\"").Append(Html(Uri.EscapeDataString(name))).Append("/\">")
                .Append(Html(name)).Append("/</a></li>");
        }
        foreach (string f in files)
        {
            string name = Path.GetFileName(f);
            html.Append("<li><a href=\"").Append(Html(Uri.EscapeDataString(name))).Append("\">")
                .Append(Html(name)).Append("</a></li>");
        }
        html.Append("</ul>");

        byte[] body = Encoding.UTF8.GetBytes(html.ToString());
        string head = "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: " +
            body.Length + "\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n";
        byte[] header = Encoding.ASCII.GetBytes(head);
        stream.Write(header, 0, header.Length);
        if (method == "GET") stream.Write(body, 0, body.Length);
        Raise(who + "  200  " + method + " " + urlPath + "  (listing)");
    }

    static string MimeType(string file)
    {
        string type;
        if (Mime.TryGetValue(Path.GetExtension(file), out type)) return type;
        return "application/octet-stream";
    }

    static string Html(string s)
    {
        return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }

    void Raise(string line)
    {
        Action<string> handler = Log;
        if (handler == null) return;
        try { handler(line); }
        catch { }
    }
}
