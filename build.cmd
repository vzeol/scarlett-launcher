@echo off
rem Compile le launcher (C# + WPF, .NET Framework 4.8 deja dans Windows).
set CSC="C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe"
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
cd /d "%~dp0"
set ICON=
if exist scarlett.ico set ICON=-win32icon:scarlett.ico
%CSC% -win32manifest:Scarlett.manifest -nologo -langversion:latest -target:winexe -optimize+ -out:"Scarlett Launcher.exe" %ICON% ^
 -r:%FW%\WPF\PresentationFramework.dll -r:%FW%\WPF\PresentationCore.dll -r:%FW%\WPF\WindowsBase.dll -r:%FW%\System.Xaml.dll ^
 -r:%FW%\System.Net.Http.dll -r:%FW%\System.IO.Compression.dll -r:%FW%\System.IO.Compression.FileSystem.dll ^
 -r:%FW%\System.Web.Extensions.dll -r:%FW%\System.Drawing.dll -r:%FW%\System.Windows.Forms.dll -r:%FW%\System.Core.dll ^
 -r:%FW%\Microsoft.VisualBasic.dll -r:%FW%\System.Management.dll Core.cs MainWindow.cs Navigation.cs Menu.cs Features.cs Presence.cs Live.cs Presets.cs GuestEngine.cs Saves.cs Download.cs Vodka.cs WingVin.cs Suspect.cs EngineHost.cs GuestPage.cs VodkaPage.cs SelfUpdatingPage.cs
