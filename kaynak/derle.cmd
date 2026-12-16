@echo off
rem Windows'un kendi C# derleyicisiyle ..\FanKontrol.exe ve ..\FanKontrol-Setup.exe uretir. Baska bir sey kurmak gerekmez.
setlocal
cd /d "%~dp0"
set "NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%NET%\csc.exe" /nologo /codepage:65001 /utf8output /optimize+ /warn:4 /platform:x64 /target:winexe ^
  /out:..\FanKontrol.exe /win32icon:simge.ico /win32manifest:uygulama.manifest ^
  /lib:"%NET%\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll ^
  /r:"%NET%\System.Xaml.dll" /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /resource:Stil.xaml,Stil.xaml /resource:Pencere.xaml,Pencere.xaml /resource:Fan.xaml,Fan.xaml /resource:simge.ico,simge.ico ^
  *.cs
if errorlevel 1 (echo Derleme basarisiz. & exit /b 1)
"%NET%\csc.exe" /nologo /codepage:65001 /utf8output /optimize+ /warn:4 /platform:x64 /target:winexe ^
  /out:..\FanKontrol-Setup.exe /win32icon:simge.ico /win32manifest:uygulama.manifest ^
  /lib:"%NET%\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:"%NET%\System.Xaml.dll" ^
  /resource:Stil.xaml,Stil.xaml /resource:kurulum\Setup.xaml,Setup.xaml /resource:simge.ico,simge.ico /resource:..\FanKontrol.exe,FanKontrol.exe ^
  kurulum\Setup.cs Surum.cs Surec.cs Kurulum.cs Tema.cs Ayarlar.cs Denetleyici.cs Donanim.cs
if errorlevel 1 (echo Derleme basarisiz. & exit /b 1)
echo Hazir: FanKontrol.exe, FanKontrol-Setup.exe
