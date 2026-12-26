#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName="Sign")]
param(
    [Parameter(Mandatory,ParameterSetName="Sign")][string]$Checksums,
    [Parameter(Mandatory,ParameterSetName="Create")][switch]$Initialize
)
$ErrorActionPreference = 'Stop'
$homePath = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) 'CodexMonitorPublisher'
$keyPath = Join-Path $homePath "release-signing-key.dpapi"
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
try {
    if ($Initialize) {
        if (Test-Path -LiteralPath $keyPath) { throw 'A release signing key already exists. It has not been overwritten.' }
        [void][IO.Directory]::CreateDirectory($homePath)
        $raw = $key.ExportPkcs8PrivateKey()
        try {
            $wrapped = [Security.Cryptography.ProtectedData]::Protect($raw,$null,$scope)
            $target = [IO.File]::Open($keyPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write)
            try { $target.Write($wrapped) } finally { $target.Dispose() }
        } finally { [Array]::Clear($raw,0,$raw.Length) }
        Write-Output ([Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo()))
        return
    }
    $private = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyPath),$null,$scope)
    try {
        $bytesRead = 0
        $key.ImportPkcs8PrivateKey($private,[ref]$bytesRead)
    } finally { [Array]::Clear($private,0,$private.Length) }
    $public = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
    if (!([IO.File]::ReadAllText((Join-Path $PSScriptRoot "../src/Updates.cs"))).Contains($public)) { throw "Unrecognized signing key" }
    $file = (Resolve-Path -LiteralPath $Checksums).Path
    $data = [IO.File]::ReadAllBytes($file)
    $signature = $key.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256)
    if (!$key.VerifyData($data,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256)) { throw 'Signature verification failed' }
    [IO.File]::WriteAllBytes($file+".sig",$signature)
} finally { $key.Dispose() }
