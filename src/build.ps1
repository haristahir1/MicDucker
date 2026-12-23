# Rebuilds MicDucker.exe using the compiler built into Windows. Close MicDucker first.
param([string]$Out = "$(Split-Path $PSScriptRoot)\MicDucker.exe")
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = $PSScriptRoot
& "$net\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$Out" "/lib:$net,$net\WPF" `
  /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll `
  "/win32icon:$src\MicDucker.ico" "/win32manifest:$src\app.manifest" "/res:$src\Window.xaml,Window.xaml" "/res:$src\MicDucker.ico,MicDucker.ico" "$src\MicDucker.cs" "$src\App.cs"
exit $LASTEXITCODE
