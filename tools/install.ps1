# Installs Stingray on a Roku in developer mode, from a Windows computer on the same network.
#
#   irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1 | iex
#
# It finds the Rokus on your network (or use -Roku), asks for the Roku's developer password (it isn't saved
# anywhere), downloads Stingray and installs it, just as the Roku's own developer web page would.
#
# With options:
#   & ([scriptblock]::Create((irm https://raw.githubusercontent.com/sudoicezen/stingray/stingray/tools/install.ps1))) -From https://jellyfin.example.com
#
#   -From URL   get Stingray from a Jellyfin server with Stingray Server (its Get Stingray page), so Stingray opens
#               on that server the first time. Without it: the newest release on GitHub.
#   -Roku IP    the Roku's address (Roku: Settings > Network > About); skips the search
#   -Zip FILE   install this stingray.zip instead of downloading one
#
# Developer mode: on the Roku remote press Home 3 times, Up 2 times, then Right Left Right Left Right, and choose
# "Enable installer and restart". The password you choose there is the one this script asks for.
# Works in Windows PowerShell 5.1 and PowerShell 7.
param(
    [string]$From = "",
    [string]$Roku = "",
    [string]$Zip = ""
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.Net.Http

function Stop-Install([string]$Message) {
    Write-Host "Stingray install: $Message" -ForegroundColor Red
    throw "Stingray install stopped."
}

function Get-Tag([string]$Xml, [string]$Name) {
    if ($Xml -match "<$Name>(.*?)</$Name>") { return $Matches[1] }
    return ""
}

function Find-Rokus {
    # This computer's IPv4 addresses on Ethernet or Wi-Fi; each one's /24 is searched
    $mine = @()
    try {
        $mine = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
            Where-Object { $_.IPAddress -notlike "127.*" -and $_.IPAddress -notlike "169.254.*" -and $_.PrefixOrigin -ne "WellKnown" } |
            Select-Object -ExpandProperty IPAddress
    } catch {
        $mine = [Net.Dns]::GetHostAddresses([Net.Dns]::GetHostName()) |
            Where-Object { $_.AddressFamily -eq "InterNetwork" -and $_.ToString() -notlike "127.*" } |
            ForEach-Object { $_.ToString() }
    }
    $nets = $mine | ForEach-Object { ($_ -split "\.")[0..2] -join "." } | Select-Object -Unique
    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds(3)
    $found = @()
    foreach ($net in $nets) {
        Write-Host "Looking for Rokus on $net.0/24 (a few seconds)..."
        $tasks = @{}
        foreach ($i in 1..254) {
            $ip = "$net.$i"
            $tasks[$ip] = $client.GetStringAsync("http://${ip}:8060/query/device-info")
        }
        try { [void][Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($tasks.Values), 4000) } catch { }
        foreach ($ip in $tasks.Keys) {
            $t = $tasks[$ip]
            if ($t.Status -eq "RanToCompletion" -and $t.Result -like "*<device-info>*") {
                $name = Get-Tag $t.Result "user-device-name"
                if (-not $name) { $name = Get-Tag $t.Result "model-name" }
                $found += [pscustomobject]@{ Ip = $ip; Name = $name; Last = [int]($ip -split "\.")[3] }
            }
        }
    }
    $client.Dispose()
    return $found | Sort-Object Last
}

if (-not $Roku) {
    $rokus = @(Find-Rokus)
    if ($rokus.Count -eq 0) {
        Write-Host "No Roku answered. Type its address (Roku: Settings > Network > About)."
        $Roku = Read-Host "Roku address"
    } else {
        for ($i = 0; $i -lt $rokus.Count; $i++) { Write-Host ("  {0}) {1}  ({2})" -f ($i + 1), $rokus[$i].Name, $rokus[$i].Ip) }
        $pick = Read-Host ("Which Roku? [1-{0}, or type an address]" -f $rokus.Count)
        $n = 0
        if ([int]::TryParse($pick, [ref]$n) -and $n -ge 1 -and $n -le $rokus.Count) { $Roku = $rokus[$n - 1].Ip } else { $Roku = $pick }
    }
}
$Roku = ($Roku -replace "^https?://", "") -replace "/.*$", ""
if (-not $Roku) { Stop-Install "no Roku chosen." }

try {
    $info = (Invoke-WebRequest -UseBasicParsing -TimeoutSec 5 "http://${Roku}:8060/query/device-info").Content
} catch {
    Stop-Install "$Roku doesn't answer as a Roku (port 8060). Check the address, and that the Roku is on."
}
if ((Get-Tag $info "developer-enabled") -eq "false") {
    Stop-Install "developer mode is off on $Roku. On its remote: Home 3 times, Up 2 times, Right Left Right Left Right, then Enable installer and restart."
}
Write-Host ("Roku: {0} {1} at {2}" -f (Get-Tag $info "user-device-name"), (Get-Tag $info "model-name"), $Roku)

$work = Join-Path ([IO.Path]::GetTempPath()) ("stingray-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
$file = Join-Path $work "stingray.zip"
try {
    if ($Zip) {
        if (-not (Test-Path $Zip)) { Stop-Install "no file $Zip" }
        Copy-Item $Zip $file
    } else {
        if ($From) {
            $url = $From.TrimEnd("/") + "/Stingray/Get/stingray.zip"
            Write-Host "Downloading Stingray from $From ..."
        } else {
            # The newest release with a stingray.zip (releases are marked pre-release, so not GitHub's "latest")
            $releases = Invoke-RestMethod -UseBasicParsing -Headers @{ Accept = "application/vnd.github+json" } "https://api.github.com/repos/sudoicezen/stingray/releases?per_page=10"
            $asset = $releases | ForEach-Object { $_.assets } | Where-Object { $_.name -eq "stingray.zip" } | Select-Object -First 1
            if (-not $asset) { Stop-Install "couldn't find Stingray's newest release on GitHub." }
            $url = $asset.browser_download_url
            Write-Host "Downloading the newest Stingray from GitHub ..."
        }
        try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 300 -OutFile $file $url } catch { Stop-Install "couldn't download $url" }
    }
    $bytes = [IO.File]::ReadAllBytes($file)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x50 -or $bytes[1] -ne 0x4B) {
        Stop-Install "the download isn't a zip (is the address right, and the server's Get Stingray page switched on?)"
    }

    for ($attempt = 1; $attempt -le 3; $attempt++) {
        if ($env:STINGRAY_ROKU_PASSWORD) {
            $password = $env:STINGRAY_ROKU_PASSWORD
            Remove-Item Env:STINGRAY_ROKU_PASSWORD
        } else {
            $secure = Read-Host "Developer password for $Roku (user rokudev; not saved)" -AsSecureString
            $password = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
        }
        # The Roku's installer wants digest authentication and the same form its web page sends
        $handler = New-Object System.Net.Http.HttpClientHandler
        $handler.Credentials = New-Object System.Net.NetworkCredential("rokudev", $password)
        $handler.PreAuthenticate = $true
        $client = New-Object System.Net.Http.HttpClient($handler)
        $client.Timeout = [TimeSpan]::FromMinutes(5)
        # Sign in with a small request first: the Roku refuses the first, unsigned try while the zip is still being
        # sent, which breaks the upload. Expect: 100-continue also lets it refuse before the zip goes.
        $client.DefaultRequestHeaders.ExpectContinue = $true
        $check = $client.GetAsync("http://$Roku/plugin_install").GetAwaiter().GetResult()
        if ([int]$check.StatusCode -eq 401) { $client.Dispose(); $password = $null; Write-Host "That password isn't right."; continue }
        $form = New-Object System.Net.Http.MultipartFormDataContent
        # Field names in quotes, as browsers send them: the Roku doesn't find them otherwise
        $submit = New-Object System.Net.Http.StringContent("Install")
        $submit.Headers.ContentType = $null
        $submit.Headers.ContentDisposition = New-Object System.Net.Http.Headers.ContentDispositionHeaderValue("form-data")
        $submit.Headers.ContentDisposition.Name = '"mysubmit"'
        $form.Add($submit)
        $content = New-Object System.Net.Http.ByteArrayContent(, $bytes)
        $content.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse("application/zip")
        $content.Headers.ContentDisposition = New-Object System.Net.Http.Headers.ContentDispositionHeaderValue("form-data")
        $content.Headers.ContentDisposition.Name = '"archive"'
        $content.Headers.ContentDisposition.FileName = '"stingray.zip"'
        $form.Add($content)
        try {
            $response = $client.PostAsync("http://$Roku/plugin_install", $form).GetAwaiter().GetResult()
            $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            $code = [int]$response.StatusCode
        } finally {
            $password = $null
            $client.Dispose()
        }
        if ($code -eq 401) { Write-Host "That password isn't right."; continue }
        if ($body -like "*Install Success*") { Write-Host "Installed. Stingray is opening on the TV." -ForegroundColor Green; return }
        if ($body -like "*Identical to previous version*") { Write-Host "That Roku already has this Stingray."; return }
        $reason = ""
        if ($body -match '<font color="red">([^<]*)') { $reason = ": " + $Matches[1] }
        Stop-Install "the Roku didn't install it (HTTP $code$reason)."
    }
    Stop-Install "wrong password three times. It's the one chosen when developer mode was turned on (not your Roku account's)."
} finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
