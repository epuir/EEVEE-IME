param([Parameter(Mandatory)][string]$Installer,[string]$Preview)
# Run in a fresh Windows PowerShell -STA process. Open only the dialog from
# the compiled package, never the installation or system registration code.
$ErrorActionPreference='Stop'
if([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA'){throw 'Use powershell.exe -STA'}
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.IO.Compression
if($Preview){
    # DrawToBitmap omits the contents of the native RichEdit control.
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class LicensePreview {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
}
"@
}
[Windows.Forms.Application]::EnableVisualStyles()
$assembly=[Reflection.Assembly]::LoadFile((Resolve-Path -LiteralPath $Installer).Path)
$setup=$assembly.GetType('Setup',$true)
$dialog=$assembly.GetType('LicenseDialog',$true)
$version=$assembly.GetName().Version.ToString(3)
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$bundle=$setup.GetMethod('Bundle',$flags).Invoke($null,$null)
try{
    $text=$setup.GetMethod('ReadLicense',$flags).Invoke($null,@($bundle))
    $license=Join-Path (Split-Path $PSScriptRoot -Parent) 'LICENSE.md'
    if($text -cne [IO.File]::ReadAllText($license)){throw 'Bundled agreement does not match LICENSE.md'}
}finally{$bundle.Dispose()}
foreach($scenario in 'cancel','close','install','upgrade','enable'){
    $values=@($text,$version,($scenario -eq 'enable'),($scenario -eq 'upgrade'))
    $form=$dialog.GetConstructors('Instance,NonPublic')[0].Invoke($values)
    $form.Opacity=0
    $form.ShowInTaskbar=$false
    $check=@{failure=$null;ran=$false}
    $form.add_Shown({
        try{
            $agree=$form.Controls.Find('Agree',$true)[0]
            $next=$form.Controls.Find('Continue',$true)[0]
            $terms=$form.Controls.Find('Terms',$true)[0]
            if(!$terms.ReadOnly -or !$terms.Text.Contains($text.TrimEnd().Split([char]10)[-1])){throw 'Incomplete terms'}
            if(!$agree.Visible -or !$next.Visible -or $agree.Checked -or $next.Enabled){throw 'Initial consent state'}
            if($next.PointToScreen($next.ClientRectangle.Location).Y+$next.Height -gt $form.Bottom){throw 'Clipped action'}
            $next.PerformClick()
            if($form.DialogResult -ne 'None'){throw 'Advanced without checking'}
            if($Preview -and $scenario -eq 'install'){
                $image=New-Object Drawing.Bitmap $form.Width,$form.Height
                try{
                    $form.Refresh()
                    $graphics=[Drawing.Graphics]::FromImage($image)
                    $dc=$graphics.GetHdc()
                    try{
                        if(![LicensePreview]::PrintWindow($form.Handle,$dc,2)){throw 'Preview failed'}
                    }finally{$graphics.ReleaseHdc($dc);$graphics.Dispose()}
                    $image.Save([IO.Path]::GetFullPath($Preview),[Drawing.Imaging.ImageFormat]::Png)
                }finally{$image.Dispose()}
            }
            $agree.Checked=$true
            if(!$next.Enabled){throw 'Unable to proceed'}
            $agree.Checked=$false
            if($next.Enabled){throw 'Revoked consent was ignored'}
            $check.ran=$true
            if($scenario -eq 'cancel'){$form.CancelButton.PerformClick()}
            elseif($scenario -eq 'close'){$form.Close()}
            else{$agree.Checked=$true;$next.PerformClick()}
        }catch{
            $check.failure=$_
            $form.DialogResult='Cancel'
        }
    })
    try{
        $result=$form.ShowDialog()
        if($check.failure){throw $check.failure}
        $expected=if($scenario -in 'close','cancel'){'Cancel'}else{'OK'}
        if(!$check.ran -or $result -ne $expected){throw "Unexpected result for $scenario"}
        Write-Output "OK $version $scenario $result"
    }finally{$form.Dispose()}
}
