<div align="center">

# httpsServer

**Share a folder over HTTPS on your local network — with a simple Windows app.**

<a href="https://raw.githubusercontent.com/youcef07dz/https_server/main/httpsServer.exe?download=1"><img src="https://img.shields.io/badge/Download-httpsServer.exe-2563EB?style=for-the-badge&logo=windows&logoColor=white" alt="Download httpsServer.exe"></a>

</div>

## What it does

Choose a folder and port, then press **START** to serve its contents over HTTPS. The app shows local network addresses and provides a QR code to open an address on another device.

- Windows desktop app; no separate runtime installation is needed for the provided executable.
- Defaults to the folder containing `httpsServer.exe` and port `8080`.
- Serves static files and directory listings; supports `GET` and `HEAD` requests.
- Uses HTTPS with a self-signed certificate. Browsers will show a certificate warning unless you explicitly trust the certificate.
- Includes a request log and QR codes for the server’s local addresses.

## Quick start

1. Download **httpsServer.exe** using the button above.
2. Run it. If Windows shows a security prompt, only continue if you trust the source of the executable.
3. Choose the folder you want to share and set a port if needed.
4. Press **START**. Open one of the displayed HTTPS addresses on a device connected to the same network, or scan its QR code.
5. To stop sharing, press **STOP** or close the app.

If another device cannot connect, check that both devices are on the same network and allow `httpsServer.exe` through Windows Firewall. The selected port must also be available.

## Security notes

This is intended for temporary sharing on a **trusted private network**, not as a public-facing or production web server. The server listens on all network interfaces, and the HTTPS certificate is self-signed with its private key embedded in the application. Use a dedicated folder containing only files you intend to share; do not expose sensitive files or folders, and do not forward the server port to the internet. HTTPS encryption does not make the self-signed certificate trusted automatically.

## Build from source

On Windows with the .NET Framework C# compiler available, run:

```bat
build.bat
```

The build script creates `httpsServer.exe` in the repository folder. The included certificate has an expiry date; to generate a replacement certificate and rebuild, run `make-cert.ps1` and then `build.bat`.

## Limitations

- One HTTP request per connection; no keep-alive or range requests.
- Supports static-file `GET` and `HEAD` only; it does not execute server-side code.
- The certificate is self-signed, so browsers display a warning until it is trusted.

---

<sub>For personal and trusted-LAN use. Keep the shared folder limited to content you are comfortable exposing to devices on your network.</sub>
