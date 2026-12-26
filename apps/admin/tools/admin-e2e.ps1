param(
    [int]$Port = 5099,
    [string]$DataRoot = "",
    [string]$EvidenceDirectory = "",
    [string]$PublishDirectory = "",
    [string]$Filter = "",
    [switch]$LiveIngestion,
    [switch]$CaptureVisualBaselines,
    [switch]$NoBuild,
    [switch]$ProductionLike,
    [int]$ExpectedPassed = -1,
    [int]$ExpectedSkipped = -1
)

$ErrorActionPreference = "Stop"

function Invoke-DotNet {
    param([string[]]$Arguments, [string]$LogPath, [switch]$Append)

    $command = Get-Command "dotnet" -ErrorAction Stop
    $previous = $ErrorActionPreference
    # A failing test writes its [FAIL] line to stderr. Under "Stop" PowerShell turns that line into a
    # terminating error, so the run died here and the evidence manifest lost every count, category and
    # artifact classification - the one moment they are needed. The exit code is the verdict.
    $ErrorActionPreference = "Continue"
    try {
        $global:LASTEXITCODE = 0
        if ($Append) {
            & $command.Source @Arguments *>> $LogPath
        } else {
            & $command.Source @Arguments *> $LogPath
        }
        $commandSucceeded = $?
        $exitCode = $LASTEXITCODE
        if (-not $commandSucceeded -or $null -eq $exitCode) {
            return 1
        }
        return [int]$exitCode
    } finally {
        $ErrorActionPreference = $previous
    }
}

function Assert-FreshDirectory {
    param([string]$Path, [string]$Label)

    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if (-not $item.PSIsContainer) {
            throw "$Label must be a directory: $Path"
        }
        if (@(Get-ChildItem -LiteralPath $Path -Force).Count -ne 0) {
            throw "$Label must be empty so stale evidence cannot satisfy the gate: $Path"
        }
    } else {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }
}

function Test-PngFile {
    param([string]$Path)

    $stream = $null
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        $signature = New-Object byte[] 8
        if ($stream.Read($signature, 0, $signature.Length) -ne $signature.Length) {
            return $false
        }
        $expected = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        for ($index = 0; $index -lt $signature.Length; $index++) {
            if ($signature[$index] -ne $expected[$index]) {
                return $false
            }
        }
        return $true
    } finally {
        if ($null -ne $stream) { $stream.Dispose() }
    }
}

function Test-ParquetFile {
    param([string]$Path)

    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 12) {
        return $false
    }
    $encoding = [System.Text.Encoding]::ASCII
    return ($encoding.GetString($bytes, 0, 4) -eq "PAR1") -and
        ($encoding.GetString($bytes, $bytes.Length - 4, 4) -eq "PAR1")
}

function Test-CsvFile {
    param([string]$Path)

    $text = [System.IO.File]::ReadAllText($Path)
    return -not [string]::IsNullOrWhiteSpace($text) -and $text.Contains("source_id")
}

function Write-TestCategoryFile {
    param([string]$Path, [string[]]$Tests)

    # Set-Content receives no pipeline object for an empty array and does not create the file.
    # Evidence categories must exist even when empty, so write the text directly.
    [System.IO.File]::WriteAllText($Path, ($Tests -join "`n"))
}

function Get-TestResultSummary {
    param([string]$TrxPath)

    if (-not (Test-Path -LiteralPath $TrxPath)) {
        return $null
    }

    [xml]$trx = Get-Content -LiteralPath $TrxPath -Raw
    $namespace = New-Object System.Xml.XmlNamespaceManager($trx.NameTable)
    $namespace.AddNamespace("t", "http://microsoft.com/schemas/VisualStudio/TeamTest/2010")
    $counters = $trx.SelectSingleNode("//t:ResultSummary/t:Counters", $namespace)
    if ($null -eq $counters) {
        throw "TRX has no ResultSummary/Counters: $TrxPath"
    }

    $passedTests = New-Object 'System.Collections.Generic.List[string]'
    $failedTests = New-Object 'System.Collections.Generic.List[string]'
    $notExecutedTests = New-Object 'System.Collections.Generic.List[string]'
    $otherTests = New-Object 'System.Collections.Generic.List[string]'
    foreach ($result in $trx.SelectNodes("//t:UnitTestResult", $namespace)) {
        $name = [string]$result.GetAttribute("testName")
        $outcome = [string]$result.GetAttribute("outcome")
        switch ($outcome) {
            "Passed" { $passedTests.Add($name) }
            "Failed" { $failedTests.Add($name) }
            "NotExecuted" { $notExecutedTests.Add($name) }
            default { $otherTests.Add("$name [$outcome]") }
        }
    }

    $notExecuted = [int]$counters.GetAttribute("notExecuted")
    return [pscustomobject]@{
        Total = [int]$counters.GetAttribute("total")
        Passed = [int]$counters.GetAttribute("passed")
        Failed = [int]$counters.GetAttribute("failed")
        NotExecuted = $notExecuted
        PassedTests = @($passedTests.ToArray())
        FailedTests = @($failedTests.ToArray())
        SkippedTests = @($notExecutedTests.ToArray())
        NotExecutedTests = @($notExecutedTests.ToArray())
        OtherCount = $otherTests.Count
        OtherTests = @($otherTests.ToArray())
    }
}

if ($ExpectedPassed -lt -1 -or $ExpectedSkipped -lt -1) {
    throw "Expected counts must be -1 (unspecified) or non-negative."
}

$hasFilter = -not [string]::IsNullOrWhiteSpace($Filter)
if ($hasFilter) {
    if ($ExpectedPassed -lt 0 -or $ExpectedSkipped -lt 0) {
        throw "A filtered run requires explicit -ExpectedPassed and -ExpectedSkipped counts so a no-match run cannot pass."
    }
} else {
    if ($ExpectedPassed -lt 0) {
        $ExpectedPassed = if ($LiveIngestion) { 15 } else { 14 }
    }
    if ($ExpectedSkipped -lt 0) {
        $ExpectedSkipped = if ($LiveIngestion) { 0 } else { 1 }
    }
}

$expectedTotal = $ExpectedPassed + $ExpectedSkipped
if ($expectedTotal -le 0) {
    throw "Expected test count must be greater than zero."
}
if (-not $hasFilter -and $expectedTotal -ne 15) {
    throw "The full E2E suite must expect exactly 15 tests (14 offline passes plus 1 intentional live skip, or 15 live passes)."
}

$repo = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$runtimePrefix = if ($LiveIngestion) { "admin-live-runtime-" } else { "admin-e2e-runtime-" }
$evidencePrefix = if ($LiveIngestion) { "admin-live-evidence-" } else { "admin-e2e-evidence-" }
$publishPrefix = if ($LiveIngestion) { "admin-live-publish-" } else { "admin-e2e-publish-" }
if ([string]::IsNullOrWhiteSpace($PublishDirectory)) {
    $PublishDirectory = Join-Path $repo "scratch\admin-e2e\$publishPrefix$stamp"
}
if ([string]::IsNullOrWhiteSpace($DataRoot)) {
    $DataRoot = Join-Path $repo "scratch\admin-e2e\$runtimePrefix$stamp"
}
if ([string]::IsNullOrWhiteSpace($EvidenceDirectory)) {
    $EvidenceDirectory = Join-Path $repo "scratch\admin-e2e\$evidencePrefix$stamp"
}
$DataRoot = [System.IO.Path]::GetFullPath($DataRoot)
$EvidenceDirectory = [System.IO.Path]::GetFullPath($EvidenceDirectory)
$PublishDirectory = [System.IO.Path]::GetFullPath($PublishDirectory)
if ([string]::Equals($DataRoot, $EvidenceDirectory, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "DataRoot and EvidenceDirectory must be different directories."
}

Assert-FreshDirectory -Path $DataRoot -Label "The E2E data root"
Assert-FreshDirectory -Path $EvidenceDirectory -Label "The E2E evidence directory"
$progress = Join-Path $repo "scratch\admin-e2e"
New-Item -ItemType Directory -Path $progress -Force | Out-Null
$resultsDirectory = Join-Path $EvidenceDirectory "test-results"
New-Item -ItemType Directory -Path $resultsDirectory -Force | Out-Null
$buildLog = Join-Path $EvidenceDirectory "admin-e2e-build.log"
$hostLog = Join-Path $EvidenceDirectory "admin-e2e-host.log"
$hostErrorLog = Join-Path $EvidenceDirectory "admin-e2e-host-error.log"
$testLog = Join-Path $EvidenceDirectory "admin-e2e-tests.log"
$trxPath = Join-Path $resultsDirectory "admin-e2e.trx"
$manifestPath = Join-Path $EvidenceDirectory "artifact-manifest.json"

# Normal runs stay offline with respect to source scraping. -LiveIngestion explicitly
# enables the authorized anonymous Mostaql network test; Nafezly remains disabled.
$pollingActive = if ($LiveIngestion) { "true" } else { "false" }
$settings = "{`"global:settings_is_polling_active`":$pollingActive,`"global:settings_disabled_platforms`":`"nafezly`"}"
$settingsPath = Join-Path $DataRoot "settings.json"
Set-Content -Path $settingsPath -Value $settings -Encoding ASCII

$env:ADMIN_EMAIL = "admin@example.test"
$env:ADMIN_PASSWORD = "SyntheticOnly123!"
$env:ADMIN_E2E_EMAIL = $env:ADMIN_EMAIL
$env:ADMIN_E2E_PASSWORD = $env:ADMIN_PASSWORD
$env:EVIDENCE_DIR = $EvidenceDirectory
$env:Admin__DataRoot = $DataRoot
$env:PORT = $Port.ToString()
$env:ASPNETCORE_ENVIRONMENT = if ($ProductionLike) { "Production" } else { "Development" }
# Canonical project mode: the Production-like profile rehearses staging semantics
# (production behavior + local seeded data for the dashboard fixture); the
# development profile maps to dev. MOSTAQLK_ENV wins over the toolchain name.
$env:MOSTAQLK_ENV = if ($ProductionLike) { "staging" } else { "dev" }
$env:MOSTAQLK_LIVE_INGESTION = if ($LiveIngestion) { "1" } else { "0" }
$env:MOSTAQLK_E2E_CAPTURE_BASELINES = if ($CaptureVisualBaselines) { "1" } else { "0" }
if ($LiveIngestion) {
    [Environment]::SetEnvironmentVariable("MOSTAQLK_E2E_FIXTURE_PATH", $null, "Process")
    [Environment]::SetEnvironmentVariable("MOSTAQLK_E2E_ALLOW_FIXTURE", $null, "Process")
} else {
    $env:MOSTAQLK_E2E_FIXTURE_PATH = Join-Path $repo "tests\Fixtures\populated-dashboard.json"
    # The Production-like profile runs the app in its real environment, so the fixture seam needs
    # this explicit opt-in; the app refuses to start on the fixture path alone under Production.
    $env:MOSTAQLK_E2E_ALLOW_FIXTURE = "1"
}
$environmentName = $env:ASPNETCORE_ENVIRONMENT
$trustedProxyCidrs = @()
$httpsTermination = "none (local HTTP development profile)"
if ($ProductionLike) {
    # The app intentionally listens on HTTP behind a platform proxy. This profile starts a
    # loopback-only header-injecting proxy so ASP.NET Core sees a trusted HTTPS request. It
    # exercises Production cookies/HSTS/forwarded headers without requiring a machine certificate
    # or changing the default local HTTP development path.
    $env:Admin__TrustedProxyCidrs = "127.0.0.1/32"
    $env:ASPNETCORE_FORWARDEDHEADERS_ENABLED = "true"
    $trustedProxyCidrs = @("127.0.0.1/32")
    $httpsTermination = "simulated by trusted loopback proxy (X-Forwarded-Proto: https)"
}

# Two harness runs must never overlap: they share one backend port, so the second driver would
# exercise the first run's host and produce failures that look like product defects.
$harnessMutex = New-Object System.Threading.Mutex($false, "Global\MostaqlK-Admin-E2E-Harness")
$harnessAcquired = $false
try {
    $harnessAcquired = $harnessMutex.WaitOne([TimeSpan]::FromMinutes(2))
} catch [System.Threading.AbandonedMutexException] {
    # A killed previous run left the mutex abandoned; ownership transferred to this process.
    $harnessAcquired = $true
}
if (-not $harnessAcquired) {
    $harnessMutex.Dispose()
    throw "Another admin-e2e.ps1 run is in progress. E2E runs are serialized because they share port $Port."
}

function Exit-E2EHarness {
    param([int]$Code)
    try { $null = $harnessMutex.ReleaseMutex() } catch { }
    $harnessMutex.Dispose()
    exit $Code
}

$listener = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
if ($null -ne $listener) {
    # A leftover Admin host from an interrupted run is the usual cause; name it so the empty
    # evidence directory never becomes an unexplained gap in the delivery record.
    $owners = @($listener | Select-Object -ExpandProperty OwningProcess -Unique | ForEach-Object {
        $owner = Get-Process -Id $_ -ErrorAction SilentlyContinue
        if ($null -eq $owner) { "pid $_" } else { "pid $_ ($($owner.ProcessName))" }
    })
    $blocked = "Port $Port is already in use by $($owners -join ', '). Stop the existing Admin host or choose another -Port."
    [pscustomobject]@{
        schemaVersion     = 1
        generatedAtUtc    = (Get-Date).ToUniversalTime().ToString("O")
        status            = "blocked"
        failure           = $blocked
        port              = $Port
        evidenceDirectory = $EvidenceDirectory
        dataRoot          = $DataRoot
        publishDirectory  = $PublishDirectory
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
    Write-Host "E2E BLOCKED: $blocked" -ForegroundColor Red
    Exit-E2EHarness 1
}

$process = $null
$proxy = $null
$testExit = 1
$testSummary = $null
$failure = $null
$shutdownMode = "not-started"
$readinessStatusCode = $null
$hstsHeader = $null

try {
    if (-not $NoBuild) {
        $buildExit = Invoke-DotNet -Arguments @("publish", (Join-Path $repo "apps\admin\src\MostaqlK.Admin\MostaqlK.Admin.csproj"), "-c", "Release", "--nologo", "-v", "minimal", "-o", $PublishDirectory, "/p:UseAppHost=false") -LogPath $buildLog
        Get-Content $buildLog
        if ($buildExit -ne 0) { throw "Admin publish failed with exit code $buildExit." }
        $buildExit = Invoke-DotNet -Arguments @("build", (Join-Path $repo "apps\admin\tests\MostaqlK.E2E\MostaqlK.E2E.csproj"), "-c", "Debug", "--nologo", "-v", "minimal") -LogPath $buildLog -Append
        Get-Content $buildLog | Select-Object -Last 12
        if ($buildExit -ne 0) { throw "E2E project build failed with exit code $buildExit." }
    }

    $dll = Join-Path $PublishDirectory "MostaqlK.Admin.dll"
    if (-not (Test-Path -LiteralPath $dll)) {
        throw "Admin build output is missing: $dll"
    }

    $process = Start-Process -FilePath "dotnet" -ArgumentList @("`"$dll`"") -WorkingDirectory $PublishDirectory -PassThru -WindowStyle Hidden -RedirectStandardOutput $hostLog -RedirectStandardError $hostErrorLog
    $shutdownMode = "running"

    if ($ProductionLike) {
        $proxySource = @'
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MostaqlK.CI
{
    public sealed class LoopbackHttpsProxy : IDisposable
    {
        private readonly int _backendPort;
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
        private readonly Task _acceptLoop;

        public int Port { get; private set; }

        public LoopbackHttpsProxy(int backendPort)
        {
            _backendPort = backendPort;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(() => AcceptClientsAsync());
        }

        private async Task AcceptClientsAsync()
        {
            while (!_shutdown.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync();
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (_shutdown.IsCancellationRequested) break;
                    throw;
                }
                Task clientTask = Task.Run(() => HandleClientAsync(client));
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    NetworkStream clientStream = client.GetStream();
                    byte[] header = await ReadHeadersAsync(clientStream);
                    if (header == null) return;
                    int headerEnd = FindHeaderEnd(header);
                    if (headerEnd < 0) return;

                    string headerText = Encoding.ASCII.GetString(header, 0, headerEnd);
                    string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string host = "127.0.0.1";
                    bool upgrade = false;
                    StringBuilder request = new StringBuilder();
                    request.Append(lines[0]).Append("\r\n");
                    for (int index = 1; index < lines.Length; index++)
                    {
                        string line = lines[index];
                        if (string.IsNullOrEmpty(line)) continue;
                        int colon = line.IndexOf(':');
                        if (colon <= 0) continue;
                        string name = line.Substring(0, colon).Trim();
                        string value = line.Substring(colon + 1).Trim();
                        if (name.Equals("Host", StringComparison.OrdinalIgnoreCase)) host = value;
                        if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase) &&
                            value.IndexOf("upgrade", StringComparison.OrdinalIgnoreCase) >= 0) upgrade = true;
                        if (name.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
                            name.Equals("X-Forwarded-Proto", StringComparison.OrdinalIgnoreCase) ||
                            name.Equals("X-Forwarded-Host", StringComparison.OrdinalIgnoreCase) ||
                            name.Equals("X-Forwarded-For", StringComparison.OrdinalIgnoreCase)) continue;
                        request.Append(line).Append("\r\n");
                    }

                    request.Append("X-Forwarded-Proto: https\r\n");
                    request.Append("X-Forwarded-Host: ").Append(host).Append("\r\n");
                    request.Append("X-Forwarded-For: 127.0.0.1\r\n");
                    request.Append(upgrade ? "Connection: Upgrade\r\n" : "Connection: close\r\n");
                    request.Append("\r\n");

                    using (TcpClient backend = new TcpClient())
                    {
                        await backend.ConnectAsync(IPAddress.Loopback, _backendPort);
                        NetworkStream backendStream = backend.GetStream();
                        byte[] requestBytes = Encoding.ASCII.GetBytes(request.ToString());
                        await backendStream.WriteAsync(requestBytes, 0, requestBytes.Length);
                        int bodyOffset = headerEnd + 4;
                        if (bodyOffset < header.Length)
                        {
                            await backendStream.WriteAsync(header, bodyOffset, header.Length - bodyOffset);
                        }

                        Task upstream = CopyAsync(clientStream, backendStream);
                        Task downstream = CopyAsync(backendStream, clientStream);
                        if (upgrade)
                        {
                            await Task.WhenAny(upstream, downstream);
                        }
                        else
                        {
                            await downstream;
                        }
                    }
                }
                catch (IOException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
        }

        private static async Task<byte[]> ReadHeadersAsync(NetworkStream stream)
        {
            using (MemoryStream header = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                while (header.Length < 65536)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (read == 0) return null;
                    header.Write(buffer, 0, read);
                    byte[] current = header.ToArray();
                    if (FindHeaderEnd(current) >= 0) return current;
                }
                return null;
            }
        }

        private static int FindHeaderEnd(byte[] bytes)
        {
            for (int index = 0; index + 3 < bytes.Length; index++)
            {
                if (bytes[index] == 13 && bytes[index + 1] == 10 &&
                    bytes[index + 2] == 13 && bytes[index + 3] == 10) return index;
            }
            return -1;
        }

        private static async Task CopyAsync(NetworkStream source, NetworkStream destination)
        {
            try
            {
                byte[] buffer = new byte[16384];
                while (true)
                {
                    int read = await source.ReadAsync(buffer, 0, buffer.Length);
                    if (read == 0) return;
                    await destination.WriteAsync(buffer, 0, read);
                }
            }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            _shutdown.Cancel();
            _listener.Stop();
            try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
            _shutdown.Dispose();
        }
    }
}
'@
        Add-Type -TypeDefinition $proxySource
        $proxy = New-Object MostaqlK.CI.LoopbackHttpsProxy($Port)
        $env:ADMIN_E2E_URL = "http://localhost:$($proxy.Port)"
    } else {
        $env:ADMIN_E2E_URL = "http://127.0.0.1:$Port"
    }

    $ready = $false
    $readinessHeaders = @{}
    if ($ProductionLike) {
        # HSTS is intentionally suppressed for loopback hosts. Send a production-style Host
        # through the trusted loopback proxy so the assertion exercises the real middleware.
        $readinessHeaders["Host"] = "admin.example.test"
    }
    for ($attempt = 0; $attempt -lt 120; $attempt++) {
        if ($process.HasExited) { break }
        try {
            $readyResponse = Invoke-WebRequest -Uri "$env:ADMIN_E2E_URL/health/ready" -UseBasicParsing -TimeoutSec 5 -MaximumRedirection 0 -Headers $readinessHeaders
            if ($readyResponse.StatusCode -eq 200) {
                $ready = $true
                $readinessStatusCode = [int]$readyResponse.StatusCode
                break
            }
        } catch {
            Start-Sleep -Milliseconds 500
        }
    }
    if (-not $ready) {
        Get-Content $hostLog -ErrorAction SilentlyContinue
        Get-Content $hostErrorLog -ErrorAction SilentlyContinue
        throw "Admin did not become ready at $env:ADMIN_E2E_URL/health/ready"
    }
    if ($ProductionLike) {
        $hstsHeader = [string]$readyResponse.Headers["Strict-Transport-Security"]
        if ([string]::IsNullOrWhiteSpace($hstsHeader)) {
            throw "Production-like readiness response did not include Strict-Transport-Security."
        }
    }

    $testArguments = @(
        "test", (Join-Path $repo "apps\admin\tests\MostaqlK.E2E\MostaqlK.E2E.csproj"),
        "-c", "Debug", "--no-build", "--nologo",
        # Microsoft.Testing.Platform runner: --logger is VSTest-only; TRX comes from the
        # TrxReport extension instead.
        "--output", "normal",
        "--report-trx",
        "--report-trx-filename", "admin-e2e.trx",
        "--results-directory", $resultsDirectory
    )
    if ($hasFilter) {
        $testArguments += @("--filter", $Filter)
    }
    $testExit = Invoke-DotNet -Arguments $testArguments -LogPath $testLog
    Get-Content $testLog

    if (-not (Test-Path -LiteralPath $trxPath)) {
        throw "E2E test run did not produce required TRX output: $trxPath"
    }
    $testSummary = Get-TestResultSummary -TrxPath $trxPath
    Write-TestCategoryFile -Path (Join-Path $EvidenceDirectory "passed-tests.txt") -Tests @($testSummary.PassedTests)
    Write-TestCategoryFile -Path (Join-Path $EvidenceDirectory "failed-tests.txt") -Tests @($testSummary.FailedTests)
    Write-TestCategoryFile -Path (Join-Path $EvidenceDirectory "skipped-tests.txt") -Tests @($testSummary.SkippedTests)
    Write-TestCategoryFile -Path (Join-Path $EvidenceDirectory "not-executed-tests.txt") -Tests @($testSummary.NotExecutedTests)

    if ($testExit -ne 0) {
        throw "E2E test process exited with code $testExit."
    }
    if ($testSummary.Total -ne $expectedTotal -or
        $testSummary.Passed -ne $ExpectedPassed -or
        $testSummary.Failed -ne 0 -or
        $testSummary.NotExecuted -ne $ExpectedSkipped -or
        $testSummary.OtherCount -ne 0) {
        throw "E2E count mismatch. Expected passed=$ExpectedPassed failed=0 skipped=$ExpectedSkipped total=$expectedTotal; actual passed=$($testSummary.Passed) failed=$($testSummary.Failed) skipped=$($testSummary.NotExecuted) total=$($testSummary.Total) other=$($testSummary.OtherCount)."
    }
    if (-not $hasFilter -and -not $LiveIngestion) {
        $intentionalLiveSkip = @($testSummary.SkippedTests | Where-Object { $_ -match "Anonymous_discovery_reaches_persistence_projection_and_ui" })
        if ($intentionalLiveSkip.Count -ne 1) {
            throw "The offline run must contain exactly one intentional live Mostaql skip."
        }
    }
    if ($process.HasExited -and $process.ExitCode -ne 0) {
        throw "Admin host exited unexpectedly with code $($process.ExitCode)."
    }
} catch {
    $failure = $_
} finally {
    if ($null -ne $process) {
        try {
            if (-not $process.HasExited) {
                $shutdownMode = "graceful-requested"
                try { $null = $process.CloseMainWindow() } catch { }
                if (-not $process.WaitForExit(15000)) {
                    $shutdownMode = "forced-after-grace-timeout"
                    try {
                        Stop-Process -Id $process.Id -Force -ErrorAction Stop
                    } catch {
                        if (-not $process.HasExited) { throw }
                    }
                    $process.WaitForExit(15000) | Out-Null
                } else {
                    $shutdownMode = "closed"
                }
            } else {
                $shutdownMode = "already-exited"
            }
        } catch {
            $shutdownMode = "cleanup-error"
            if ($null -eq $failure) { $failure = $_ }
        } finally {
            $process.Dispose()
        }
    }
    if ($null -ne $proxy) {
        try { $proxy.Dispose() } catch {
            if ($null -eq $failure) { $failure = $_ }
        }
        $proxy = $null
    }

    $requiredArtifacts = New-Object 'System.Collections.Generic.List[object]'
    function Add-RequiredArtifact {
        param([string]$Path, [string]$Category, [int]$MinimumBytes = 1)
        $requiredArtifacts.Add([pscustomobject]@{ Path = $Path; Category = $Category; MinimumBytes = $MinimumBytes })
    }

    Add-RequiredArtifact "admin-e2e-host.log" "log" 1
    Add-RequiredArtifact "admin-e2e-host-error.log" "log" 0
    Add-RequiredArtifact "admin-e2e-tests.log" "log" 1
    Add-RequiredArtifact "test-results/admin-e2e.trx" "test-result" 1
    Add-RequiredArtifact "passed-tests.txt" "test-category" 0
    Add-RequiredArtifact "failed-tests.txt" "test-category" 0
    Add-RequiredArtifact "skipped-tests.txt" "test-category" 0
    Add-RequiredArtifact "not-executed-tests.txt" "test-category" 0
    if (-not $NoBuild) {
        Add-RequiredArtifact "admin-e2e-build.log" "log" 1
    }

    if (-not $hasFilter) {
        $pages = @(
            "overview", "lifecycle", "economics", "skills", "clients", "freelancers",
            "timing", "content", "scoring", "telemetry", "settings"
        )
        Add-RequiredArtifact "admin-overview.png" "screenshot" 1
        Add-RequiredArtifact "admin-hangfire.png" "screenshot" 1
        foreach ($page in $pages) {
            Add-RequiredArtifact "admin-$page-desktop.png" "screenshot" 1
            Add-RequiredArtifact "admin-$page-mobile.png" "screenshot" 1
        }
        Add-RequiredArtifact "admin-overview-export.csv" "export" 1
        Add-RequiredArtifact "admin-overview-export.parquet" "export" 12
        Add-RequiredArtifact "mockup-overview-desktop.png" "screenshot" 1
        Add-RequiredArtifact "parity-admin-overview-desktop.png" "screenshot" 1
        if ($LiveIngestion) {
            Add-RequiredArtifact "live-mostaql-telemetry.png" "screenshot" 1
            Add-RequiredArtifact "live-mostaql-overview.png" "screenshot" 1
        }
    }

    $requiredMap = @{}
    foreach ($artifact in $requiredArtifacts) {
        $requiredMap[$artifact.Path] = $true
    }
    $artifactEntries = New-Object 'System.Collections.Generic.List[object]'
    $seen = @{}
    $missingOrInvalid = New-Object 'System.Collections.Generic.List[string]'
    $evidenceRoot = $EvidenceDirectory.TrimEnd([char[]]"\/")
    foreach ($file in Get-ChildItem -LiteralPath $EvidenceDirectory -Recurse -File) {
        $relative = $file.FullName.Substring($evidenceRoot.Length).TrimStart([char[]]"\/").Replace("\", "/")
        if ($relative -eq "artifact-manifest.json") { continue }
        $seen[$relative] = $true
        $isRequired = $requiredMap.ContainsKey($relative)
        $minimumBytes = 0
        if ($isRequired) {
            $requiredArtifact = @($requiredArtifacts | Where-Object { $_.Path -eq $relative })[0]
            $minimumBytes = [int]$requiredArtifact.MinimumBytes
        }
        $validationError = ""
        if ($isRequired -and $file.Length -lt $minimumBytes) {
            $validationError = "File is smaller than required $minimumBytes bytes."
        } elseif ($file.Extension -eq ".png" -and -not (Test-PngFile -Path $file.FullName)) {
            $validationError = "Invalid PNG signature."
        } elseif ($file.Extension -eq ".parquet" -and -not (Test-ParquetFile -Path $file.FullName)) {
            $validationError = "Invalid Parquet signature."
        } elseif ($file.Extension -eq ".csv" -and -not (Test-CsvFile -Path $file.FullName)) {
            $validationError = "CSV is empty or missing source_id."
        }
        $sha256 = $null
        try { $sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash } catch { }
        $valid = [string]::IsNullOrWhiteSpace($validationError)
        if ($isRequired -and -not $valid) {
            $missingOrInvalid.Add("$relative`: $validationError")
        }
        $artifactEntries.Add([pscustomobject]@{
            path = $relative
            category = $(if ($isRequired) { $requiredArtifact.Category } else { "additional" })
            required = $isRequired
            exists = $true
            bytes = [long]$file.Length
            sha256 = $sha256
            valid = $valid
            error = $validationError
        })
    }
    foreach ($artifact in $requiredArtifacts) {
        if (-not $seen.ContainsKey($artifact.Path)) {
            $missingOrInvalid.Add("$($artifact.Path): missing")
            $artifactEntries.Add([pscustomobject]@{
                path = $artifact.Path
                category = $artifact.Category
                required = $true
                exists = $false
                bytes = 0
                sha256 = $null
                valid = $false
                error = "missing"
            })
        }
    }

    $countsMatch = $false
    if ($null -ne $testSummary) {
        $countsMatch = $testSummary.Total -eq $expectedTotal -and
            $testSummary.Passed -eq $ExpectedPassed -and
            $testSummary.Failed -eq 0 -and
            $testSummary.NotExecuted -eq $ExpectedSkipped -and
            $testSummary.OtherCount -eq 0
    }
    $failureMessage = if ($null -ne $failure) { $failure.ToString() } else { "" }
    if ([string]::IsNullOrWhiteSpace($failureMessage) -and -not $countsMatch) {
        $failureMessage = "E2E result counts did not match the required evidence contract."
    }
    if ([string]::IsNullOrWhiteSpace($failureMessage) -and $missingOrInvalid.Count -gt 0) {
        $failureMessage = "Required E2E evidence is missing or invalid: $($missingOrInvalid -join "; ")"
    }

    $externalLimits = @(
        "Docker runtime, Railway deployment, container restart, resource soak, external TLS termination, and SIGTERM were not executed by this script."
    )
    if ($ProductionLike) {
        $externalLimits += "ProductionLike simulates TLS termination with a trusted loopback proxy; it does not claim an external TLS terminator ran."
    } else {
        $externalLimits += "The default Development profile does not exercise Production cookie/HSTS behavior."
    }
    if ($LiveIngestion) {
        $externalLimits += "Live mode is anonymous Mostaql discovery only; authenticated ingestion was not executed."
    } elseif ($hasFilter) {
        $externalLimits += "No live Mostaql ingestion was executed; this filtered offline run did not enable it."
    } else {
        $externalLimits += "No live Mostaql ingestion was executed; the full offline suite intentionally skips the live test."
    }

    $manifest = [ordered]@{
        schemaVersion = 1
        generatedAtUtc = [DateTimeOffset]::UtcNow.ToString("o")
        status = $(if ([string]::IsNullOrWhiteSpace($failureMessage)) { "passed" } else { "failed" })
        failure = $failureMessage
        profile = [ordered]@{
            environment = $environmentName
            productionLike = [bool]$ProductionLike
            liveIngestion = [bool]$LiveIngestion
            dashboardFixture = $(if ($LiveIngestion) { "real analytics" } else { $env:MOSTAQLK_E2E_FIXTURE_PATH })
            captureVisualBaselines = [bool]$CaptureVisualBaselines
            noBuild = [bool]$NoBuild
            filter = $(if ($hasFilter) { $Filter } else { "" })
            backendPort = $Port
            testUrl = $env:ADMIN_E2E_URL
            trustedProxyCidrs = @($trustedProxyCidrs)
            httpsTermination = $httpsTermination
            readinessStatusCode = $readinessStatusCode
            hstsHeader = $hstsHeader
            shutdownMode = $shutdownMode
        }
        expected = [ordered]@{
            passed = $ExpectedPassed
            failed = 0
            skipped = $ExpectedSkipped
            notExecuted = $ExpectedSkipped
            total = $expectedTotal
        }
        actual = [ordered]@{
            passed = $(if ($null -ne $testSummary) { $testSummary.Passed } else { 0 })
            failed = $(if ($null -ne $testSummary) { $testSummary.Failed } else { 0 })
            skipped = $(if ($null -ne $testSummary) { $testSummary.NotExecuted } else { 0 })
            notExecuted = $(if ($null -ne $testSummary) { $testSummary.NotExecuted } else { 0 })
            other = $(if ($null -ne $testSummary) { $testSummary.OtherCount } else { 0 })
            total = $(if ($null -ne $testSummary) { $testSummary.Total } else { 0 })
        }
        countsMatch = $countsMatch
        categories = [ordered]@{
            passed = @($(if ($null -ne $testSummary) { $testSummary.PassedTests } else { @() }))
            failed = @($(if ($null -ne $testSummary) { $testSummary.FailedTests } else { @() }))
            skipped = @($(if ($null -ne $testSummary) { $testSummary.SkippedTests } else { @() }))
            notExecuted = @($(if ($null -ne $testSummary) { $testSummary.NotExecutedTests } else { @() }))
            other = @($(if ($null -ne $testSummary) { $testSummary.OtherTests } else { @() }))
        }
        artifacts = @($artifactEntries.ToArray())
        missingOrInvalid = @($missingOrInvalid.ToArray())
        paths = [ordered]@{
            publishDirectory = $PublishDirectory
            dataRoot = $DataRoot
            evidenceDirectory = $EvidenceDirectory
            trx = $trxPath
            hostLog = $hostLog
            hostErrorLog = $hostErrorLog
            testLog = $testLog
            buildLog = $(if ($NoBuild) { "" } else { $buildLog })
        }
        externalLimits = @($externalLimits)
    }
    try {
        $manifestJson = $manifest | ConvertTo-Json -Depth 10
        [System.IO.File]::WriteAllText($manifestPath, $manifestJson, [System.Text.UTF8Encoding]::new($false))
    } catch {
        $failureMessage = "Failed to write evidence manifest ${manifestPath}: $_"
    }
}

if (-not [string]::IsNullOrWhiteSpace($failureMessage)) {
    Write-Host "E2E FAILED: $failureMessage" -ForegroundColor Red
    Write-Host "E2E evidence manifest: $manifestPath" -ForegroundColor Red
    Exit-E2EHarness 1
}

Write-Host "E2E publish: $PublishDirectory"
Write-Host "E2E data root: $DataRoot"
Write-Host "E2E evidence: $EvidenceDirectory"
Write-Host "E2E host log: $hostLog"
Write-Host "E2E test log: $testLog"
Write-Host "E2E TRX: $trxPath"
Write-Host "E2E artifact manifest: $manifestPath"
Exit-E2EHarness 0
