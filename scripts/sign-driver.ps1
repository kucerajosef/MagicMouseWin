<#
.SYNOPSIS
  Test-signs MagicMouseFilter.sys with a self-signed certificate (created once, kept in
  LocalMachine\My) and trusts that certificate on this PC. For your own machine only:
  the result loads only with test signing on (bcdedit /set testsigning on).
#>
param([Parameter(Mandatory)][string]$DriverPath)

$ErrorActionPreference = 'Stop'
$subject = 'CN=MagicMouseWin Test Signing'

$cert = Get-ChildItem Cert:\LocalMachine\My | Where-Object Subject -eq $subject | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Subject $subject -Type CodeSigningCert `
        -CertStoreLocation Cert:\LocalMachine\My -KeyUsage DigitalSignature `
        -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(5)
    foreach ($store in 'Root', 'TrustedPublisher') {
        $s = New-Object Security.Cryptography.X509Certificates.X509Store $store, 'LocalMachine'
        $s.Open('ReadWrite'); $s.Add($cert); $s.Close()
    }
    Write-Host "Created and trusted test certificate $($cert.Thumbprint)"
}

$result = Set-AuthenticodeSignature -FilePath $DriverPath -Certificate $cert -HashAlgorithm SHA256
Write-Host "Signature: $($result.Status) $($result.StatusMessage)"
