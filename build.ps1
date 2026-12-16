$fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
$refs = @(
  "$fx\WPF\PresentationFramework.dll", "$fx\WPF\PresentationCore.dll", "$fx\WPF\WindowsBase.dll",
  "$fx\System.Xaml.dll", "$fx\System.Windows.Forms.dll", "$fx\System.Runtime.dll", "$fx\System.Drawing.dll", "$fx\System.Web.Extensions.dll", "$fx\System.Security.dll",
  "$fx\System.Runtime.WindowsRuntime.dll",
  "$md\Windows.Media.winmd", "$md\Windows.Foundation.winmd", "$md\Windows.Storage.winmd"
) | ForEach-Object { "/r:$_" }
& "$fx\csc.exe" /nologo /target:winexe /optimize+ "/win32icon:$PSScriptRoot\islet.ico" "/out:$PSScriptRoot\Islet.exe" $refs "$PSScriptRoot\Islet.cs" "$PSScriptRoot\Glass.cs" "$PSScriptRoot\Audio.cs" "$PSScriptRoot\Icons.cs" "$PSScriptRoot\SettingsPage.cs" "$PSScriptRoot\Services.cs" "$PSScriptRoot\Extras.cs" "$PSScriptRoot\Features.cs" "$PSScriptRoot\Taskbar.cs" "$PSScriptRoot\Spectrum.cs" "$PSScriptRoot\Tray.cs" "$PSScriptRoot\Tweaks.cs"
exit $LASTEXITCODE
