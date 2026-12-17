param([string]$Version, [switch]$Test)
if (!$Version) {
  $base = ((Select-String -Path "$PSScriptRoot/linux/Cargo.toml" -Pattern '^version = "([^"]+)"').Matches[0].Groups[1].Value)
  $Version = "$base-dev.local"
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-dev\.[a-z0-9]+)?$') { throw "Invalid version $Version" }
$stamp = [IO.Path]::GetTempFileName()
try {
  $built = [DateTime]::UtcNow.Ticks
  Set-Content -LiteralPath $stamp -Encoding ascii -Value "static class BuildInfo { public const string Version = `"$Version`"; public const long Built = ${built}L; }"
  $fx = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
  if (!(Test-Path -LiteralPath "$fx\csc.exe")) { $fx = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319" }
  $md = "$env:WINDIR\System32\WinMetadata"
  $refs = @(
    "$fx\WPF\PresentationFramework.dll", "$fx\WPF\PresentationCore.dll", "$fx\WPF\WindowsBase.dll",
    "$fx\System.IO.Compression.dll", "$fx\System.Xaml.dll", "$fx\System.Windows.Forms.dll", "$fx\System.Runtime.dll", "$fx\System.Drawing.dll", "$fx\System.Web.Extensions.dll", "$fx\System.Security.dll",
    "$fx\System.Runtime.WindowsRuntime.dll",
    "$md\Windows.Media.winmd", "$md\Windows.Foundation.winmd", "$md\Windows.Storage.winmd"
  ) | ForEach-Object { "/r:$_" }
  $output = "$PSScriptRoot\Islet.exe"
  $options = @('/target:winexe', "/win32icon:$PSScriptRoot\islet.ico")
  if ($Test) {
    $output = "$PSScriptRoot\Smoke.exe"
    $options = @('/target:exe', '/main:Smoke', "$PSScriptRoot\tests\Smoke.cs")
  }
  $sources = @(
    "Islet", "Glass", "Audio", "Icons", "SettingsPage", "Services", "Extras", "Features",
    "Taskbar", "Spectrum", "Tray", "Tweaks", "Wallpaper", "Profiles", "Updater", "Waveform", "Fullscreen"
  ) | ForEach-Object { "$PSScriptRoot\$_.cs" }
  & "$fx\csc.exe" /nologo /codepage:65001 /optimize+ "/out:$output" $options $refs $sources $stamp
  if ($Test -and $LASTEXITCODE -eq 0) { & $output }
  exit $LASTEXITCODE
} finally { Remove-Item -LiteralPath $stamp }
