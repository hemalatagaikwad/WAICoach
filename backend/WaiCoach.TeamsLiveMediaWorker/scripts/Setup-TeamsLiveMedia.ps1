#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Prepares a Windows VM for Teams application-hosted media (fixes Graph 500/1203002).

.DESCRIPTION
  Run once on the VM (20.219.33.93) before starting TeamsLiveMediaWorker.
  Idempotent: safe to re-run after certificate renewal or folder moves.

.EXAMPLE
  cd C:\Users\vmuser14\Documents\GitHub\WAICoach\backend\WaiCoach.TeamsLiveMediaWorker\scripts
  .\Setup-TeamsLiveMedia.ps1
#>
param(
    [string]$Fqdn = "waicoach.resourceprojects.in",
    [string]$PublicIp = "20.219.33.93",
    [string]$CertificateThumbprint = "3E48A8182DF2E54ED3D5985388E08B1EAFD4AFD1",
    [string]$GraphClientId = "08962a2a-8b01-494a-81c8-8e570173cf97",
    [int]$MediaTcpPort = 8445,
    [int]$UdpMin = 8446,
    [int]$UdpMax = 9445
)

$ErrorActionPreference = "Stop"
$thumb = ($CertificateThumbprint -replace "\s", "").ToLowerInvariant()
$ipPort = "0.0.0.0:$MediaTcpPort"

Write-Host "=== WAI Coach Teams live media setup ===" -ForegroundColor Cyan
Write-Host "FQDN=$Fqdn PublicIp=$PublicIp TCP=$MediaTcpPort UDP=$UdpMin-$UdpMax"

Write-Host "`n[1/7] Stopping duplicate TeamsLiveMediaWorker processes..."
Get-CimInstance Win32_Process |
    Where-Object { $_.CommandLine -like "*TeamsLiveMediaWorker*" } |
    ForEach-Object {
        Write-Host "  Stopping PID $($_.ProcessId)"
        Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
    }

Write-Host "`n[2/7] Installing certificate chain (Let's Encrypt YR1 + Azure TLS CAs)..."
$chainDir = "C:\temp\le-chain"
New-Item -ItemType Directory -Force -Path $chainDir | Out-Null
Invoke-WebRequest "https://letsencrypt.org/certs/gen-y/int-yr1.pem" -OutFile "$chainDir\yr1.pem"
Invoke-WebRequest "https://letsencrypt.org/certs/gen-y/root-yr-by-x1.pem" -OutFile "$chainDir\root-yr.pem"
Import-Certificate -FilePath "$chainDir\yr1.pem" -CertStoreLocation Cert:\LocalMachine\CA | Out-Null
Import-Certificate -FilePath "$chainDir\root-yr.pem" -CertStoreLocation Cert:\LocalMachine\CA | Out-Null
Write-Host "  Let's Encrypt YR1 chain installed."

$azureCas = @(
    @{ Name = "Microsoft Azure RSA TLS Issuing CA 03"; Url = "https://www.microsoft.com/pkiops/certs/Microsoft%20Azure%20RSA%20TLS%20Issuing%20CA%2003.crt" },
    @{ Name = "Microsoft Azure RSA TLS Issuing CA 04"; Url = "https://www.microsoft.com/pkiops/certs/Microsoft%20Azure%20RSA%20TLS%20Issuing%20CA%2004.crt" },
    @{ Name = "Microsoft Azure RSA TLS Issuing CA 07"; Url = "https://www.microsoft.com/pkiops/certs/Microsoft%20Azure%20RSA%20TLS%20Issuing%20CA%2007.crt" },
    @{ Name = "Microsoft Azure RSA TLS Issuing CA 08"; Url = "https://www.microsoft.com/pkiops/certs/Microsoft%20Azure%20RSA%20TLS%20Issuing%20CA%2008.crt" }
)
foreach ($ca in $azureCas) {
    $file = Join-Path $chainDir (($ca.Name -replace '\s', '-') + ".crt")
    try {
        Invoke-WebRequest $ca.Url -OutFile $file
        Import-Certificate -FilePath $file -CertStoreLocation Cert:\LocalMachine\CA | Out-Null
        Write-Host "  Installed $($ca.Name)"
    } catch {
        Write-Warning "  Could not install $($ca.Name): $($_.Exception.Message)"
    }
}

Write-Host "`n[3/7] Binding http.sys SSL on $ipPort..."
netsh http delete sslcert ipport=$ipPort 2>$null | Out-Null
netsh http delete urlacl url="https://+:$MediaTcpPort/" 2>$null | Out-Null
netsh http add sslcert ipport=$ipPort certhash=$thumb appid="{$GraphClientId}" certstorename=MY clientcertnegotiation=enable | Out-Null
netsh http add urlacl url="https://+:$MediaTcpPort/" user=Everyone 2>$null | Out-Null
Write-Host "  http.sys binding updated."

Write-Host "`n[4/7] Windows Firewall..."
$tcpRule = Get-NetFirewallRule -DisplayName "Teams media TCP $MediaTcpPort" -ErrorAction SilentlyContinue
if (-not $tcpRule) {
    New-NetFirewallRule -DisplayName "Teams media TCP $MediaTcpPort" -Direction Inbound -Protocol TCP -LocalPort $MediaTcpPort -Action Allow | Out-Null
}
$udpRule = Get-NetFirewallRule -DisplayName "Teams media UDP $UdpMin-$UdpMax" -ErrorAction SilentlyContinue
if (-not $udpRule) {
    New-NetFirewallRule -DisplayName "Teams media UDP $UdpMin-$UdpMax" -Direction Inbound -Protocol UDP -LocalPort "$UdpMin-$UdpMax" -Action Allow | Out-Null
}
Write-Host "  Firewall rules present."

Write-Host "`n[5/7] DNS check..."
$resolved = [System.Net.Dns]::GetHostAddresses($Fqdn) |
    Where-Object { $_.AddressFamily -eq 'InterNetwork' } |
    ForEach-Object { $_.ToString() }
if ($resolved -notcontains $PublicIp) {
    Write-Warning "DNS for $Fqdn is $($resolved -join ', '), expected $PublicIp"
} else {
    Write-Host "  DNS OK: $Fqdn -> $PublicIp"
}

Write-Host "`n[6/7] Verify http.sys binding..."
netsh http show sslcert ipport=$ipPort

Write-Host "`n[7/7] Verify LocalMachine\CA contains Teams client-cert issuers..."
$required = @(
    "Microsoft Azure RSA TLS Issuing CA 03",
    "Microsoft Azure RSA TLS Issuing CA 04",
    "Microsoft Azure RSA TLS Issuing CA 07",
    "Microsoft Azure RSA TLS Issuing CA 08",
    "YR1"
)
$caSubjects = Get-ChildItem Cert:\LocalMachine\CA | ForEach-Object { $_.Subject }
foreach ($name in $required) {
    $found = $caSubjects | Where-Object { $_ -like "*$name*" }
    if ($found) {
        Write-Host "  OK: $name"
    } else {
        Write-Warning "  MISSING: $name (Teams mTLS to port $MediaTcpPort fails with 500/1203002 without this)"
    }
}

Write-Host "`nNext steps:" -ForegroundColor Green
Write-Host "  1. Confirm Azure NSG allows inbound TCP $MediaTcpPort and UDP $UdpMin-$UdpMax from 52.112.0.0/14 and 52.122.0.0/15."
Write-Host "  2. cd to the worker folder that contains WaiCoach.TeamsLiveMediaWorker.dll and appsettings.Development.local.json"
Write-Host "  3. dotnet restore && dotnet run --project WaiCoach.TeamsLiveMediaWorker.csproj"
Write-Host "  4. Join live once. Success log: 'Teams call connected (established)' — not 500/1203002."
