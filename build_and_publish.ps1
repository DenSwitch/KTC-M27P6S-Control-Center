Get-Process -Name "KtcMonitorControl", "ktc", "KtcQuickControl" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Write-Host "Publishing KtcQuickControl..."
dotnet publish KtcQuickControl -c Release -r win-x64 --self-contained false -o KtcControl-App

Write-Host "Publishing KtcMonitorControl..."
dotnet publish KtcMonitorControl -c Release -r win-x64 --self-contained false -o KtcControl-App

Copy-Item -Path ".\KtcControl-App\KtcQuickControl.exe" -Destination ".\KtcControl-App\ktc.exe" -Force
Write-Host "Updated ktc.exe successfully."
