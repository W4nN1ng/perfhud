param([string]$Signal,[switch]$Fullscreen)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$form=[Windows.Forms.Form]::new()
$form.Text='PerfHud 验收靶窗'
$form.StartPosition='Manual'
$form.FormBorderStyle='None'
if($Fullscreen){
    $form.Bounds=[Windows.Forms.Screen]::PrimaryScreen.Bounds
} else {
    $form.Bounds=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
}
$form.BackColor=[Drawing.Color]::FromArgb(224,235,230)
$form.add_MouseDown({ 'clicked' | Set-Content -LiteralPath $Signal })
[void]$form.ShowDialog()

