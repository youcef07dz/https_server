# Regenerates Cert.cs: one self-signed certificate for this machine, valid 397 days.
# Chrome/Android reject certificates longer than 398 days (NET::ERR_CERT_VALIDITY_TOO_LONG).
# Run again when the certificate expires or this machine's IPs change, then run build.bat.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$t = Join-Path $env:TEMP 'nightcam-cert.pfx'
$password = 'nightcam'

$ips = Get-NetIPAddress -AddressFamily IPv4 |
    Where-Object { $_.IPAddress -ne '127.0.0.1' -and $_.AddressState -eq 'Preferred' } |
    Select-Object -ExpandProperty IPAddress

$san = "DNS=localhost&DNS=nightcam&DNS=$env:COMPUTERNAME&IPAddress=127.0.0.1"
foreach ($ip in $ips) { $san += "&IPAddress=$ip" }

$ext = @("2.5.29.17={text}$san", "2.5.29.37={text}1.3.6.1.5.5.7.3.1")
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=nightCam' -KeyAlgorithm RSA -KeyLength 2048 `
    -KeyUsage DigitalSignature,KeyEncipherment -TextExtension $ext `
    -NotAfter (Get-Date).AddDays(397) -CertStoreLocation 'Cert:\CurrentUser\My'

$secure = ConvertTo-SecureString -String $password -Force -AsPlainText
Export-PfxCertificate -Cert $cert -FilePath $t -Password $secure | Out-Null
Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)"
$b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($t))
Remove-Item $t

$code = @"
using System;
using System.Security.Cryptography.X509Certificates;

// Self-signed certificate for the LAN server, made by make-cert.ps1, valid until $($cert.NotAfter.ToString('yyyy-MM-dd')).
// The private key is embedded on purpose so the exe stays self-contained and every run presents the same certificate.
// shortcut: shared key plus a browser warning until the user trusts it; enough for a private LAN.
static class ServerCert
{
    const string Password = "$password";
    const string Pfx = "$b64";

    public static X509Certificate2 Load()
    {
        return new X509Certificate2(Convert.FromBase64String(Pfx), Password, X509KeyStorageFlags.Exportable);
    }
}
"@
Set-Content (Join-Path $here 'Cert.cs') $code -Encoding UTF8
Write-Host "Cert.cs written. Valid until $($cert.NotAfter.ToString('yyyy-MM-dd')). IPs: 127.0.0.1 $($ips -join ' ')"
