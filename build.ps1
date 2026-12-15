# Build BALI 1.1.1 with the included Windows .NET Framework compiler.
# Builds in dist/ and runs non-installing self-tests; it does not change
# the current Windows cursor or launch the installer UI.
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
if (!(Test-Path -LiteralPath $csc)) { throw '64-bit .NET Framework C# compiler not found.' }

$app = Join-Path $dist 'BALI.exe'
$sources = @('BaliDesktop.cs','BaliSettings.cs','MotionCursor.cs','CursorRaster.cs','CursorPresenter.cs') | ForEach-Object {Join-Path $root $_}
$appArgs = @('/nologo','/target:winexe','/platform:x64','/optimize+',
  "/win32icon:$root\BALI.ico","/out:$app",
  "/reference:$wpf\PresentationCore.dll","/reference:$wpf\PresentationFramework.dll",
  "/reference:$wpf\WindowsBase.dll",'/reference:System.Xaml.dll',
  '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
  '/reference:System.Web.Extensions.dll') + $sources
& $csc @appArgs
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
foreach ($file in @('BALI.ico','motion.json','README.txt')) {
  Copy-Item -LiteralPath (Join-Path $root $file) -Destination (Join-Path $dist $file) -Force
}
if (!$SkipTests) {
  $test = Start-Process -FilePath $app -ArgumentList '--self-test' -WorkingDirectory $dist -WindowStyle Hidden -Wait -PassThru
  Get-Content -LiteralPath (Join-Path $dist 'self-test.txt')
  if ($test.ExitCode -ne 0) { throw 'Application self-test failed.' }
}
$payload = Join-Path $dist 'BALI-Payload.zip'
$payloadFiles = @('BALI.exe','BALI.ico','motion.json','README.txt') | ForEach-Object {Join-Path $dist $_}
Compress-Archive -LiteralPath $payloadFiles -DestinationPath $payload -CompressionLevel Optimal -Force
$setup = Join-Path $dist 'BALI-Setup-1.1.1.exe'
$setupArgs = @('/nologo','/target:winexe','/platform:x64','/optimize+',
  "/win32icon:$root\BALI.ico","/out:$setup","/resource:$payload,BALI.Payload.zip",
  '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll',
  '/reference:System.IO.Compression.dll','/reference:System.IO.Compression.FileSystem.dll',
  (Join-Path $root 'Setup.cs'))
& $csc @setupArgs
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
if (!$SkipTests) {
  $report = Join-Path $dist 'installer-test.txt'
  $test = Start-Process -FilePath $setup -ArgumentList "--self-test `"$report`"" -WorkingDirectory $dist -WindowStyle Hidden -Wait -PassThru
  Get-Content -LiteralPath $report
  if ($test.ExitCode -ne 0) { throw 'Installer self-test failed.' }
}
Get-Item -LiteralPath $setup
Get-FileHash -LiteralPath $setup -Algorithm SHA256
