# PC Check - runs once when you open it, then does nothing. Close the window when done.
$ProgressPreference='SilentlyContinue'
$Host.UI.RawUI.WindowTitle='PC Check'
Write-Host "Measuring for 3 seconds..." -ForegroundColor Cyan
$n=(Get-CimInstance Win32_ComputerSystem).NumberOfLogicalProcessors
$a=@{}; Get-Process | % { $a[$_.Id]=$_.CPU }
Start-Sleep 3
$rows = Get-Process | % { if($a.ContainsKey($_.Id) -and $_.CPU){ [pscustomobject]@{Program=$_.ProcessName; 'CPU %'=[math]::Round(($_.CPU-$a[$_.Id])/3/$n*100,1); 'RAM MB'=[int]($_.WorkingSet64/1MB)} } }
$groups = $rows | group Program | % { [pscustomobject]@{Program=$_.Name; 'CPU %'=($_.Group|measure 'CPU %' -Sum).Sum; 'RAM MB'=($_.Group|measure 'RAM MB' -Sum).Sum} }
Write-Host "`nTop programs using the processor:" -ForegroundColor Yellow
$groups | sort 'CPU %' -desc | select -First 8 | ft -a | Out-String | Write-Host
Write-Host "Top programs using memory (RAM):" -ForegroundColor Yellow
$groups | sort 'RAM MB' -desc | select -First 6 | ft -a | Out-String | Write-Host
$cpu=(Get-CimInstance Win32_Processor).LoadPercentage
$os=Get-CimInstance Win32_OperatingSystem; $free=[int]($os.FreePhysicalMemory/1024); $tot=[int]($os.TotalVisibleMemorySize/1024)
$g=(& "$env:windir\System32\nvidia-smi.exe" --query-gpu=temperature.gpu,utilization.gpu --format=csv,noheader,nounits 2>$null) -split ',\s*'
$bat=Get-CimInstance Win32_Battery
Write-Host ("Processor load : {0}%" -f $cpu)
Write-Host ("Free RAM       : {0} MB of {1} MB" -f $free,$tot)
if($g.Count -ge 2){ Write-Host ("Graphics card  : {0} C, {1}% busy" -f $g[0],$g[1]) }
Write-Host ("Charger        : {0}" -f $(if($bat.BatteryStatus -eq 2){'plugged in'}else{'NOT plugged in (slower!)'}))
Write-Host ""
$top = $groups | sort 'CPU %' -desc | select -First 1
if($cpu -ge 80){ Write-Host "Verdict: processor is very busy - main cause: $($top.Program). Fans will spin hard." -ForegroundColor Red }
elseif($cpu -ge 45){ Write-Host "Verdict: processor moderately busy ($($top.Program)). Fans normal for gaming / League client." -ForegroundColor Yellow }
else { Write-Host "Verdict: all calm." -ForegroundColor Green }
if($free -lt 800){ Write-Host "RAM is almost full - close Chrome/Spotify/Discord if the game stutters." -ForegroundColor Red }
if($g.Count -ge 2 -and [int]$g[0] -ge 85){ Write-Host "Graphics card is hot - check the fans/vents are not blocked." -ForegroundColor Red }
Write-Host "`nPress Enter to close." ; [void](Read-Host)
