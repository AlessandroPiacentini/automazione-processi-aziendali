<#
.SYNOPSIS
  Installa il Node Agent di GECO.Workforce su questa macchina Windows (ADR-014).

.DESCRIPTION
  Copia l'host in una cartella, scrive appsettings.Local.json (SENZA la chiave) e registra un'attività pianificata
  che parte all'accesso dell'utente e si rilancia da sola se si ferma. Non è un Windows Service vero: servirebbe il
  pacchetto Microsoft.Extensions.Hosting.WindowsServices, non ancora fra quelli gestiti.

  La chiave del nodo si genera sul control plane (NodeKeyStore.Enroll) e si salva in un FILE FUORI dal repository,
  leggibile solo dall'utente: lo script lo crea se gli passi -Key, imposta i permessi e non stampa mai la chiave.

.PARAMETER NodeId        Id del nodo nei manifest (es. node.pc-fisso).
.PARAMETER ControlPlane  Indirizzo del control plane (http solo verso loopback o Tailscale; altrimenti https).
.PARAMETER SourceDir     Cartella con l'host compilato (default: accanto allo script).
.PARAMETER InstallDir    Dove installare (default: $env:LOCALAPPDATA\GECO\Node).
.PARAMETER KeyFile       File con la chiave del nodo (default: $env:LOCALAPPDATA\GECO\node.key).
.PARAMETER Key           Se indicata, la scrive in KeyFile con permessi ristretti.
.PARAMETER Repository    Repository del nodo come nome=percorso (ripetibile): il control plane li nomina, non sceglie percorsi.
.PARAMETER WakeRelay     Questo nodo invia il Wake-on-LAN per altri (relay sulla LAN).
.PARAMETER DryRun        Mostra cosa farebbe senza toccare nulla.
.PARAMETER Uninstall     Toglie l'attività pianificata (non cancella dati né chiave).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^node\.[a-z0-9-]+$')][string]$NodeId,
    [string]$ControlPlane = 'http://127.0.0.1:5199',
    [string]$SourceDir = $PSScriptRoot,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'GECO\Node'),
    [string]$KeyFile = (Join-Path $env:LOCALAPPDATA 'GECO\node.key'),
    [string]$Key,
    [string[]]$Repository = @(),
    [switch]$WakeRelay,
    [switch]$DryRun,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$taskName = "GECO Workforce Node ($NodeId)"

function Say($text) { Write-Host $(if ($DryRun) { "[simulazione] $text" } else { $text }) }

if ($Uninstall) {
    Say "Tolgo l'attività pianificata '$taskName'."
    if (-not $DryRun -and (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue)) {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    }
    return
}

# http in chiaro solo dove non espone nulla: loopback, oppure la rete Tailscale (cifrata da WireGuard): 100.64.0.0/10, fd7a:115c:a1e0::/48, nomi *.ts.net (ADR-015).
function Test-SafeForPlainHttp([Uri]$uri) {
    if ($uri.IsLoopback) { return $true }
    $ip = $null
    if ([System.Net.IPAddress]::TryParse($uri.Host.Trim('[', ']'), [ref]$ip)) {
        $b = $ip.GetAddressBytes()
        if ($ip.AddressFamily -eq 'InterNetwork') { return ($b[0] -eq 100 -and ($b[1] -band 0xC0) -eq 0x40) }
        return ($b[0] -eq 0xfd -and $b[1] -eq 0x7a -and $b[2] -eq 0x11 -and $b[3] -eq 0x5c -and $b[4] -eq 0xa1 -and $b[5] -eq 0xe0)
    }
    return $uri.Host.EndsWith('.ts.net', [StringComparison]::OrdinalIgnoreCase)
}
$uri = [Uri]$ControlPlane
if ($uri.Scheme -eq 'http' -and -not (Test-SafeForPlainHttp $uri)) {
    throw "http e' ammesso solo verso loopback o la rete Tailscale (100.64.0.0/10, *.ts.net); per qualunque altro indirizzo usare https: la chiave del nodo e i token di turno non devono viaggiare in chiaro."
}
$exe = Join-Path $SourceDir 'GECO.Omni.Workforce.NodeHost.exe'
if (-not (Test-Path $exe)) { throw "Host non trovato: $exe (compilare prima il progetto NodeHost)." }

$repositories = @{}
foreach ($entry in $Repository) {
    $name, $path = $entry -split '=', 2
    if (-not $name -or -not $path) { throw "Repository non valido '$entry': usare nome=percorso." }
    if (-not (Test-Path $path)) { throw "Il repository '$name' non esiste: $path" }
    $repositories[$name] = (Resolve-Path $path).Path
}

Say "Copio l'host in $InstallDir"
if (-not $DryRun) {
    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    Copy-Item -Path (Join-Path $SourceDir '*') -Destination $InstallDir -Recurse -Force -Exclude 'appsettings.Local.json'
}

$config = @{
    Node = @{
        ControlPlane = $ControlPlane
        NodeId       = $NodeId
        KeyFile      = $KeyFile
        Repositories = $repositories
        WakeRelay    = [bool]$WakeRelay
    }
}
Say "Scrivo appsettings.Local.json (senza la chiave)"
if (-not $DryRun) {
    $config | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $InstallDir 'appsettings.Local.json') -Encoding UTF8
}

if ($Key) {
    Say "Scrivo la chiave in $KeyFile con permessi ristretti all'utente corrente"
    if (-not $DryRun) {
        New-Item -ItemType Directory -Force -Path (Split-Path $KeyFile) | Out-Null
        Set-Content -Path $KeyFile -Value $Key -NoNewline -Encoding ASCII
        icacls $KeyFile /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null
    }
}
elseif (-not (Test-Path $KeyFile) -and -not $DryRun) {
    Write-Warning "Il file della chiave non esiste ancora ($KeyFile): crearlo prima di avviare il nodo."
}

Say "Registro l'attività pianificata '$taskName' (all'accesso, si rilancia ogni minuto se si ferma)"
if (-not $DryRun) {
    $action = New-ScheduledTaskAction -Execute (Join-Path $InstallDir 'GECO.Omni.Workforce.NodeHost.exe') -WorkingDirectory $InstallDir
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
    $settings = New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings -Description 'GECO.Workforce Node Agent (ADR-014)' -Force | Out-Null
    Start-ScheduledTask -TaskName $taskName
}
Say "Fatto. Per toglierlo: install-node.ps1 -NodeId $NodeId -Uninstall"
