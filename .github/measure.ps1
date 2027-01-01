# Starts the app, lets it settle, then reports what it (and any child processes) use over 30 seconds.
param([string]$Exe, [string]$Label, [string]$Arguments)
function Tree($id) {
    Get-Process -Id $id -ErrorAction SilentlyContinue
    Get-CimInstance Win32_Process -Filter "ParentProcessId=$id" | ForEach-Object { Tree $_.ProcessId }
}
$app = if ($Arguments) { Start-Process $Exe -ArgumentList $Arguments -PassThru } else { Start-Process $Exe -PassThru }
Start-Sleep 20
if ($app.HasExited) { throw "$Label exited early with code $($app.ExitCode)" }
$before = (Tree $app.Id | Measure-Object -Property CPU -Sum).Sum
Start-Sleep 30
$procs = @(Tree $app.Id)
$cpu = ($procs | Measure-Object -Property CPU -Sum).Sum - $before
$ws = ($procs | Measure-Object -Property WorkingSet64 -Sum).Sum / 1MB
$private = ($procs | Measure-Object -Property PrivateMemorySize64 -Sum).Sum / 1MB
"MEASURE $Label : processes={0} workingSetMB={1:0} privateMB={2:0} cpuSecondsPer30s={3:0.00}" -f $procs.Count, $ws, $private, $cpu
$procs | Stop-Process -Force
