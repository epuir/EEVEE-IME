param([switch]$Installed,[string]$Preview,[string]$ModePreview)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$programFiles=if($env:ProgramW6432){$env:ProgramW6432}else{$env:ProgramFiles}
$dir=if($Installed){Join-Path $programFiles 'EEVEE-IME'}else{Join-Path $root 'outputs\EEVEE-IME'}
$reference=Join-Path $root 'tmp\theme\Face.ico'
if(!(Test-Path -LiteralPath $reference)){throw 'Run the theme build before checking the branding icon'}
if(!('EeveeBrand' -as [type])){
$refs=@('System.Drawing')
if($PSVersionTable.PSEdition -eq 'Core'){
    $refs+=[System.Drawing.Bitmap].Assembly.Location
    $refs+=[System.Drawing.Color].Assembly.Location
    $refs+=[System.Drawing.Bitmap].GetInterfaces().Assembly.Location | Where-Object {$_ -like '*Private.Windows.*'} | Sort-Object -Unique
}
Add-Type -ReferencedAssemblies $refs -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public static class EeveeBrand {
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PrivateExtractIconsW(string file,int index,int width,int height,out IntPtr icon,out uint id,uint count,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static Bitmap Read(string file,int index,int size){
        IntPtr h;uint id;
        if(PrivateExtractIconsW(file,index,size,size,out h,out id,1,0)!=1||h==IntPtr.Zero)
            throw new Exception("Cannot extract icon "+index+" at "+size+"px in "+file);
        try{
            using(var icon=Icon.FromHandle(h)){
                if(icon.Width!=size||icon.Height!=size)throw new Exception("Wrong dimensions: "+file);
                return icon.ToBitmap();
            }
        }finally{DestroyIcon(h);}
    }
    public static void VerifyModes(string core,string bridge,string preview){
        // A preview of the two colour masks alongside the existing profile icon.
        using(var sheet=new Bitmap(528,128))
        using(var draw=Graphics.FromImage(sheet)){
            draw.Clear(Color.FromArgb(248,239,230));
            draw.FillRectangle(Brushes.Black,0,64,528,64);
            int x=12;
            foreach(int n in new[]{16,20,24,32,40,48,64}){
                using(var han=Read(core,-104,n))
                using(var latin=Read(core,-105,n)){
                    int different=0,c=0,e=0;
                    for(int y=0;y<n;y++)for(int i=0;i<n;i++){
                        int a=han.GetPixel(i,y).A,b=latin.GetPixel(i,y).A;
                        if(a>100)c++;if(b>100)e++;if(Math.Abs(a-b)>96)different++;
                    }
                    if(Math.Min(c,e)<n*n/14||different<n*n/14)throw new Exception("Invalid input mode masks at "+n);
                    if(n>32)continue;
                    foreach(var mask in new[]{han,latin}){
                        int top=(64-n)/2;
                        draw.DrawImageUnscaled(mask,x,top);
                        using(var white=new Bitmap(n,n)){
                            for(int y=0;y<n;y++)for(int i=0;i<n;i++)
                                white.SetPixel(i,y,Color.FromArgb(mask.GetPixel(i,y).A,Color.White));
                            draw.DrawImageUnscaled(white,x,64+top);
                        }
                        using(var brand=Read(bridge,-101,n)){
                            draw.DrawImageUnscaled(brand,x+n+5,top);
                            draw.DrawImageUnscaled(brand,x+n+5,64+top);
                        }
                        x+=n*2+17;
                    }
                }
            }
            if(!String.IsNullOrEmpty(preview))sheet.Save(preview,ImageFormat.Png);
        }
    }
    public static void Verify(string reference,string file,int index,string preview){
        using(var sheet=new Bitmap(352,136))
        using(var draw=Graphics.FromImage(sheet)){
            draw.Clear(Color.FromArgb(251,247,242));
            draw.FillRectangle(Brushes.Black,0,68,352,68);
            int x=0;
            foreach(int size in new[]{16,20,24,32,40,48,64}){
                using(var expected=Read(reference,0,size))
                using(var actual=Read(file,index,size)){
                    int visible=0;
                    for(int y=0;y<size;y++)for(int i=0;i<size;i++){
                        var color=actual.GetPixel(i,y);
                        if(color.ToArgb()!=expected.GetPixel(i,y).ToArgb())
                            throw new Exception("Icon mismatch at "+size+"px: "+file);
                        if(color.A>128)visible++;
                    }
                    if(visible<size*size/4)throw new Exception("Empty icon: "+file);
                    int offset=(68-size)/2;
                    draw.DrawImageUnscaled(actual,x+7,offset);
                    draw.DrawImageUnscaled(actual,x+7,68+offset);
                    x+=size+15;
                }
            }
            if(!String.IsNullOrEmpty(preview))sheet.Save(preview,ImageFormat.Png);
        }
    }
}
'@
}
[EeveeBrand]::Verify($reference,(Join-Path $dir 'EEVEE-IME.exe'),0,$null)
foreach($arch in 'x64','x86'){
    $bridge=Join-Path $dir "EeveeBridge-$arch.dll"
    $index=-101
    if($Installed){
        $view=if($arch -eq 'x64'){'Registry64'}else{'Registry32'}
        $machine=[Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine',$view)
        $key=$machine.OpenSubKey('SOFTWARE\Microsoft\CTF\TIP\{B55D4C55-1236-433C-B488-8057953375BF}\LanguageProfile\0x00000804\{5DCE4474-CAEC-4188-B391-7F95F6D2995F}')
        try{
            # The brand is shared on some Windows builds. COM activation is
            # always architecture-specific. Check both the binding and pixels.
            $com=$machine.OpenSubKey('SOFTWARE\Classes\CLSID\{B55D4C55-1236-433C-B488-8057953375BF}\InprocServer32')
            if(!$com -or $com.GetValue('') -ne $bridge){throw "Wrong COM bridge for $arch"}
            $allowed=@((Join-Path $dir 'EeveeBridge-x64.dll'),(Join-Path $dir 'EeveeBridge-x86.dll'))
            if(!$key -or $key.GetValue('IconFile') -notin $allowed -or $key.GetValue('IconIndex') -ne $index){throw "Wrong TSF icon binding for $arch"}
            [EeveeBrand]::Verify($reference,$key.GetValue('IconFile'),$key.GetValue('IconIndex'),$Preview)
            Write-Output "PASS $arch registered resource $($key.GetValue('IconFile')) index $index"
            $Preview=$null
        }finally{if($com){$com.Dispose()};if($key){$key.Dispose()};$machine.Dispose()}
    }
    [EeveeBrand]::Verify($reference,$bridge,0,$null)
    [EeveeBrand]::Verify($reference,$bridge,$index,$Preview)
    $ids=[IO.File]::ReadAllText((Join-Path $dir 'EeveeLive.v1'))
    $offset=if($arch -eq 'x64'){0}else{32}
    $core=Join-Path $dir ("EeveeCore-$arch-"+$ids.Substring($offset,32)+".dll")
    [EeveeBrand]::VerifyModes($core,$bridge,$ModePreview)
    Write-Output "PASS $arch Chinese and English mode icons are distinct and nonempty"
    $ModePreview=$null
    $Preview=$null
    Write-Output "PASS $arch keyboard icon matches the desktop icon at 16, 20, 24, 32, 40, 48 and 64 px"
}
