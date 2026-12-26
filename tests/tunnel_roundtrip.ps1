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

function Test-TunnelGroup([string]$ServerRole, [string]$ClientRole, [bool]$Mesh) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { $port = $listener.LocalEndpoint.Port } finally { $listener.Stop() }

    $server = Start-TunnelPeer $HostExe $ServerRole $port
    $other = $null
    $client = $null
    try {
        $ready = $server.StandardOutput.ReadLineAsync()
        if (!$ready.Wait(10000) -or $ready.Result -ne 'READY') { throw 'Tunnel host failed to start' }
        $client = Start-TunnelPeer $JoinExe $ClientRole $port
        if ($Mesh) { $other = Start-TunnelPeer $HostExe mesh-b $port }
        foreach ($peer in @($client, $other, $server)) {
            if ($null -eq $peer) { continue }
            if (!$peer.WaitForExit(30000)) { throw "Tunnel test timed out for $($peer.StartInfo.FileName)" }
            Write-Output $peer.StandardOutput.ReadToEnd()
            if ($peer.ExitCode -ne 0) { throw "Tunnel test failed for $($peer.StartInfo.FileName)" }
        }
    } finally {
        foreach ($peer in @($client, $other, $server)) {
            if ($null -eq $peer) { continue }
            if (!$peer.HasExited) { $peer.Kill() }
            $peer.Dispose()
        }
    }
}

Test-TunnelGroup host join $false
Test-TunnelGroup mesh-host mesh-a $true
