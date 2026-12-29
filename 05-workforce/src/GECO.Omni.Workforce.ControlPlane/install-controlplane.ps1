<#
.SYNOPSIS
  Fa partire da solo il control plane di GECO.Workforce all'accesso a Windows (ADR-015).

.DESCRIPTION
  Tutto vive su questo PC e funziona quando è acceso: il control plane (bot Telegram, Runner, Scheduler, hook, bus) parte all'accesso dell'utente e si rilancia da solo
  se si ferma. È un'attività pianificata dell'UTENTE e non un Windows Service di proposito: gli agenti usano il login di Claude Code e i connettori dell'account (calendario),
  che stanno nel profilo dell'utente; un servizio che gira come altro utente non li vedrebbe.

  Il token del bot NON sta nel repository né in una variabile d'ambiente di sistema: va in un FILE con permessi ristretti all'utente (-BotToken lo scrive, senza mai stamparlo).

.PARAMETER SourceDir      Cartella con il control plane compilato (default: accanto allo script).
.PARAMETER InstallDir     Dove installare (default: $env:LOCALAPPDATA\GECO\ControlPlane).
.PARAMETER DataDir        Dati (audit, code, approvazioni): default ~/.geco-workforce, quello già in uso.
.PARAMETER CeoUserId      Id Telegram del CEO (l'unico ascoltato).
.PARAMETER TimeZone       Fuso del CEO (id IANA), default Europe/Zurich.
.PARAMETER BotTokenFile   File con il token del bot (default: $env:LOCALAPPDATA\GECO\bot.token).
.PARAMETER BotToken       Se indicato, lo scrive in BotTokenFile con permessi ristretti all'utente corrente.
.PARAMETER UseScheduler   Accende lo Scheduler (Workforce:UseScheduler) con il nodo locale indicato.
.PARAMETER LocalNodeId    Id del nodo di questa macchina nei manifest (default node.pc-fisso).
.PARAMETER Tailscale      Il control plane ascolta anche sull'indirizzo Tailscale (ADR-015).
.PARAMETER Repository     Repository degli agenti di sviluppo come nome=percorso (ripetibile).
.PARAMETER TaskName       Nome dell'attività pianificata.
.PARAMETER NoStart        Registra l'attività senza avviarla.
.PARAMETER DryRun         Mostra cosa farebbe senza toccare nulla.
.PARAMETER Uninstall      Toglie l'attività pianificata (non cancella dati né token).
#>
[CmdletBinding()]
param(
    [string]$SourceDir = $PSScriptRoot,
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'GECO\ControlPlane'),
    [string]$DataDir,
    [long]$CeoUserId,
    [string]$TimeZone = 'Europe/Zurich',
    [string]$BotTokenFile = (Join-Path $env:LOCALAPPDATA 'GECO\bot.token'),
    [string]$BotToken,
    [switch]$UseScheduler,
    [string]$LocalNodeId = 'node.pc-fisso',
    [switch]$Tailscale,
    [string[]]$Repository = @(),
    [string]$TaskName = 'GECO Workforce Control Plane',
    [switch]$NoStart,
    [switch]$DryRun,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
function Say($text) { Write-Host $(if ($DryRun) { "[simulazione] $text" } else { $text }) }

if ($Uninstall) {
    Say "Tolgo l'attivita' pianificata '$TaskName'."
    if (-not $DryRun -and (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue)) {
        Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    }
    return
}

if (-not $CeoUserId) { throw "Serve -CeoUserId (l'id Telegram del CEO): senza, il bot non saprebbe chi ascoltare." }
$exe = Join-Path $SourceDir 'GECO.Omni.Workforce.ControlPlane.exe'
if (-not (Test-Path $exe)) { throw "Control plane non trovato: $exe (compilare prima il progetto ControlPlane)." }
if (-not (Test-Path (Join-Path $SourceDir 'tools\hookrelay')) -or -not (Test-Path (Join-Path $SourceDir 'tools\geco-bus'))) {
    throw "Mancano gli strumenti degli agenti in $SourceDir\tools (hookrelay, geco-bus): ricompilare il control plane."
}

$repositories = @{}
foreach ($entry in $Repository) {
    $name, $path = $entry -split '=', 2
    if (-not $name -or -not $path) { throw "Repository non valido '$entry': usare nome=percorso." }
    if (-not (Test-Path $path)) { throw "Il repository '$name' non esiste: $path" }
    $repositories[$name] = (Resolve-Path $path).Path
}

Say "Copio il control plane in $InstallDir"
if (-not $DryRun) {
    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    Copy-Item -Path (Join-Path $SourceDir '*') -Destination $InstallDir -Recurse -Force -Exclude 'appsettings.Local.json'
}

$workforce = @{
    Telegram     = @{ CeoUserId = $CeoUserId; BotTokenFile = $BotTokenFile }
    TimeZone     = $TimeZone
    UseScheduler = [bool]$UseScheduler
    LocalNode    = @{ Id = $LocalNodeId }
    Tailscale    = @{ Enabled = [bool]$Tailscale }
    Repositories = $repositories
}
if ($DataDir) { $workforce.DataDirectory = $DataDir }
Say "Scrivo appsettings.Local.json (SENZA il token del bot)"
if (-not $DryRun) {
    @{ Workforce = $workforce } | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $InstallDir 'appsettings.Local.json') -Encoding UTF8
}

if ($BotToken) {
    Say "Scrivo il token in $BotTokenFile con permessi ristretti all'utente corrente (non lo stampo)"
    if (-not $DryRun) {
        New-Item -ItemType Directory -Force -Path (Split-Path $BotTokenFile) | Out-Null
        Set-Content -Path $BotTokenFile -Value $BotToken -NoNewline -Encoding ASCII
        icacls $BotTokenFile /inheritance:r /grant:r "$($env:USERNAME):(R,W)" | Out-Null
    }
}
elseif (-not (Test-Path $BotTokenFile) -and -not $DryRun) {
    Write-Warning "Il file del token non esiste ancora ($BotTokenFile): il control plane non partira' finche' non c'e'."
}

Say "Registro l'attivita' pianificata '$TaskName' (all'accesso, nascosta, si rilancia ogni minuto se si ferma)"
if (-not $DryRun) {
    $target = Join-Path $InstallDir 'GECO.Omni.Workforce.ControlPlane.exe'
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -WindowStyle Hidden -Command `"& '$target'`"" -WorkingDirectory $InstallDir
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
    $settings = New-ScheduledTaskSettingsSet -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Description 'GECO.Workforce control plane (ADR-015)' -Force | Out-Null
    if (-not $NoStart) { Start-ScheduledTask -TaskName $TaskName }
}
Say "Fatto. Per toglierlo: install-controlplane.ps1 -Uninstall"
