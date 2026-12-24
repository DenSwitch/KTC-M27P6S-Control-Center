Get-Process -Name "KtcMonitorControl", "ktc", "KtcQuickControl" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Write-Host "Publishing ktc.exe (KtcQuickControl)..."
dotnet publish KtcQuickControl -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o KtcControl-App

Write-Host "Publishing KtcMonitorControl.exe..."
dotnet publish KtcMonitorControl -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o KtcControl-App

Write-Host "Build completed: KtcControl-App\KtcMonitorControl.exe and KtcControl-App\ktc.exe"
