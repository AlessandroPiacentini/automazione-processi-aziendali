param([ValidateSet('start','stop','status','restart')][string]$Action='status')
$t='GECO-Video-Worker'
switch($Action){
 'start'  { Enable-ScheduledTask $t | Out-Null; Start-ScheduledTask $t }
 'stop'   { Disable-ScheduledTask $t | Out-Null; Stop-ScheduledTask $t
            Get-CimInstance Win32_Process -Filter "Name='pythonw.exe'" | ? CommandLine -like '*engine\worker.py*' | % { Stop-Process -Id $_.ProcessId -Force } }
 'restart'{ & $PSCommandPath stop; Start-Sleep 2; & $PSCommandPath start }
 'status' { (Get-ScheduledTask $t).State
            Get-CimInstance Win32_Process -Filter "Name='pythonw.exe'" | ? CommandLine -like '*engine\worker.py*' | select ProcessId,CreationDate }
}
