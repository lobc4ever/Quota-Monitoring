$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$version='1.0.2903.40'
if (!(Test-Path "webviewsdk/lib/net462/Microsoft.Web.WebView2.WinForms.dll")) {
    $package="webview2-$version.zip"
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg" -UseBasicParsing -OutFile $package
    if ((Get-FileHash $package).Hash -ne 'EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74') {throw 'Unexpected WebView2 SDK checksum'}
    Expand-Archive -LiteralPath $package -DestinationPath webviewsdk -Force
}
$libs=@()
foreach($name in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.WinForms'){
    $dll="webviewsdk/lib/net462/$name.dll"
    $libs+="/reference:$dll"
    $libs+="/resource:$dll,$name.dll"
}
foreach($arch in 'x64','x86'){
    $libs+="/resource:webviewsdk/runtimes/win-$arch/native/WebView2Loader.dll,loader.$arch"
}
& "$framework\csc.exe" /nologo /optimize+ /unsafe /target:winexe /platform:anycpu /codepage:65001 /win32icon:pulse.ico /win32manifest:app.manifest /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:Microsoft.CSharp.dll @libs /resource:UsageBalance.js,UsageBalance.js /out:桌面脉搏.exe Main.cs LoginStart.cs Hardware.cs Accounts.cs QuotaProcess.cs Panel.cs Settings.cs PlanLink.cs Telemetry.cs SensorConnection.cs Hud.cs HudTextStyle.cs TextEditorPage.cs HudArrangement.cs LayoutEditor.cs HudForeground.cs GameOsd.cs FullScreen.cs WebLibraries.cs UsageWindow.cs ActivityDb.cs HarnessActivity.cs MulticaActivity.cs HarnessProcesses.cs FileUsers.cs
if ($LASTEXITCODE -ne 0) {exit $LASTEXITCODE}
