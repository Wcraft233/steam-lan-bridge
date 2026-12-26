param(
    [Parameter(Mandatory)][string]$HostExe,
    [Parameter(Mandatory)][string]$JoinExe
)
$ErrorActionPreference = 'Stop'

function Start-TunnelPeer([string]$Path, [string]$Role, [int]$Port) {
    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = (Resolve-Path -LiteralPath $Path).Path
    $info.Arguments = "$Role $Port"
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardOutput = $true
    return [System.Diagnostics.Process]::Start($info)
}

$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start()
try { $port = $listener.LocalEndpoint.Port } finally { $listener.Stop() }

$server = Start-TunnelPeer $HostExe host $port
$client = $null
try {
    $ready = $server.StandardOutput.ReadLineAsync()
    if (!$ready.Wait(10000) -or $ready.Result -ne 'READY') { throw 'Tunnel host failed to start' }
    $client = Start-TunnelPeer $JoinExe join $port
    foreach ($peer in @($client, $server)) {
        if (!$peer.WaitForExit(30000)) { throw "Tunnel test timed out for $($peer.StartInfo.FileName)" }
        Write-Output $peer.StandardOutput.ReadToEnd()
        if ($peer.ExitCode -ne 0) { throw "Tunnel test failed for $($peer.StartInfo.FileName)" }
    }
} finally {
    foreach ($peer in @($client, $server)) {
        if ($null -eq $peer) { continue }
        if (!$peer.HasExited) { $peer.Kill() }
        $peer.Dispose()
    }
}
