param(
    [string]$BinDir = "build/bin/Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not [IO.Path]::IsPathRooted($BinDir)) {
    $BinDir = Join-Path $root $BinDir
}

$launcher = Join-Path $BinDir "slb_launch.exe"
$dll = Join-Path $BinDir "SteamLanBridge.dll"
$target = Join-Path $BinDir "slb_test_target.exe"
foreach ($required in @($launcher, $dll, $target)) {
    if (-not (Test-Path -LiteralPath $required)) {
        throw "Missing smoke-test file: $required"
    }
}

function Get-FreeTcpPort {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    try { return $listener.LocalEndpoint.Port } finally { $listener.Stop() }
}

function Get-FreeUdpPort {
    $client = [System.Net.Sockets.UdpClient]::new(0, [System.Net.Sockets.AddressFamily]::InterNetwork)
    try { return $client.Client.LocalEndPoint.Port } finally { $client.Dispose() }
}

function Wait-Status([scriptblock]$Predicate, [int]$TimeoutSeconds = 12) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $last = ""
    while ((Get-Date) -lt $deadline) {
        if (Test-Path -LiteralPath $statusFile) {
            try { $last = Get-Content -LiteralPath $statusFile -Raw } catch { $last = "" }
            if ($last -and (& $Predicate $last)) { return $last }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out waiting for status. Last status:`n$last"
}

$tcpTarget = Get-FreeTcpPort
$tcpListen = Get-FreeTcpPort
$udpTarget = Get-FreeUdpPort
$allPorts = @($tcpTarget, $tcpListen, $udpTarget)
if (($allPorts | Select-Object -Unique).Count -ne $allPorts.Count) {
    throw "Generated duplicate ports: $($allPorts -join ', ')"
}

$tempDir = Join-Path $env:RUNNER_TEMP ("slb_smoke_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
$configFile = Join-Path $tempDir "slb_config.ini"
$statusFile = Join-Path $tempDir "slb_status.txt"
$logFile = Join-Path $tempDir "slb.log"
$config = @"
[bridge]
role=host
log_level=debug
log_file=$($logFile -replace '\\','/')
status_file=$($statusFile -replace '\\','/')

[tcp]
enabled=true
listen_host=127.0.0.1
listen_port=$tcpListen

[steam]
enabled=true
prompt_on_join=true

[detect]
enabled=true
interval_ms=200
min_port=1024
max_port=65535
"@
Set-Content -LiteralPath $configFile -Value $config -Encoding utf8

try {
    & $launcher --game $target --config $configFile -- --tcp $tcpTarget --udp $udpTarget --seconds 30
    # slb_launch.exe is a Windows GUI-subsystem process; PowerShell does not
    # wait for it or set LASTEXITCODE. It either starts the injected game or
    # exits after reporting an error (suppressed by SLB_LAUNCHER_SILENT).
    # The status-file deadline below is the authoritative success check.

    $status = Wait-Status {
        param($text)
        $text -match "(?m)^tunnel\.listen=127\.0\.0\.1:$tcpListen$" -and
        $text -match "(?m)^tunnel\.address=127\.0\.0\.1:$tcpListen$" -and
        $text -match "(?m)^bridge\.mode=p2p$" -and
        $text -match "(?m)^steam\.adapter=host$" -and
        $text -match "(?m)^steam\.adapter\.connections=0$" -and
        $text -match "(?m)^detected\.tcp=yes$" -and
        $text -match "(?m)^detected\.tcp_listeners=.*\b$tcpTarget\b" -and
        $text -match "(?m)^detected\.udp=yes$" -and
        $text -match "(?m)^detected\.udp_ports=.*\b$udpTarget\b"
    }
    Write-Output "Injected bridge status detected TCP and UDP sockets."

    if ($status -match '(?m)^(direct\.|udp\.|tcp\.|forwarded\.)') { throw "Obsolete forwarding status" }
    if ($status -match "(?m)^detected\.tcp_listeners=.*\b$tcpListen\b") { throw "Tunnel listed as game port" }
    Write-Output "Smoke test passed for the P2P host, tunnel address and game socket detection."
} catch {
    if (Test-Path -LiteralPath $statusFile) {
        Write-Output "--- Last status ---"
        Get-Content -LiteralPath $statusFile
    }
    if (Test-Path -LiteralPath $logFile) {
        Write-Output "--- Last log ---"
        Get-Content -LiteralPath $logFile -Tail 80
    }
    throw
} finally {
    Get-Process -Name "slb_test_target" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
