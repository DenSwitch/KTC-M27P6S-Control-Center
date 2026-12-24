Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class DpiUtil {
    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
}
"@
# Per-Monitor V2 DPI aware so 1920x1080 = exact physical pixels
[DpiUtil]::SetProcessDpiAwarenessContext([IntPtr](-4)) | Out-Null

$imgPath = Join-Path $PSScriptRoot "test_1080p_integer.png"
$bmp = [System.Drawing.Image]::FromFile($imgPath)

$form = New-Object System.Windows.Forms.Form
$form.Text = "1080p Integer Scaling Test (Esc to close)"
$form.FormBorderStyle = 'None'
$form.StartPosition = 'Manual'
$form.Location = New-Object System.Drawing.Point(0, 0)
$form.ClientSize = New-Object System.Drawing.Size(1920, 1080)
$form.BackColor = [System.Drawing.Color]::Black
$form.KeyPreview = $true
$form.Add_KeyDown({ if ($_.KeyCode -eq 'Escape') { $form.Close() } })

$pb = New-Object System.Windows.Forms.PictureBox
$pb.Dock = 'Fill'
$pb.Image = $bmp
$pb.SizeMode = 'Normal'
$form.Controls.Add($pb)

[System.Windows.Forms.Application]::Run($form)
$bmp.Dispose()
