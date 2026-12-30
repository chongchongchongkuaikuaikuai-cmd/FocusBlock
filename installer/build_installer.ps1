$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$instDir = $PSScriptRoot
$stageDir = Join-Path $instDir 'staging'
$releaseDir = Join-Path $root 'release'
$payloadZip = Join-Path $instDir 'payload.zip'
$iconPath = Join-Path $instDir 'focusblock.ico'
$manifestPath = Join-Path $instDir 'app.manifest'
$pawnSetup = Join-Path $instDir 'deps\PawnIO_setup.exe'

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "未找到 .NET Framework 4.x 编译器: $csc" }
if (-not (Test-Path $pawnSetup)) { throw "未找到 PawnIO 驱动安装包: $pawnSetup" }

Write-Host "[1/5] 清理构建暂存目录..."
if (Test-Path $stageDir) { Remove-Item -Recurse -Force $stageDir }
if (Test-Path $payloadZip) { Remove-Item -Force $payloadZip }
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'libs') | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $stageDir 'deps') | Out-Null
New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null

Write-Host "[2/5] 编译 FocusBlock.exe (x64, UAC+DPI清单, 内嵌图标)..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/win32icon:$iconPath" `
  "/win32manifest:$manifestPath" `
  "/out:$(Join-Path $stageDir 'FocusBlock.exe')" `
  "/reference:$fw\WPF\PresentationFramework.dll" `
  "/reference:$fw\WPF\PresentationCore.dll" `
  "/reference:$fw\WPF\WindowsBase.dll" `
  "/reference:$fw\System.Xaml.dll" `
  "/reference:$fw\System.dll" `
  "/reference:$fw\System.Core.dll" `
  "/reference:$fw\System.Management.dll" `
  "/reference:$fw\System.Windows.Forms.dll" `
  "/reference:$fw\System.Drawing.dll" `
  (Join-Path $root 'FocusBlock.cs')
if ($LASTEXITCODE -ne 0) { throw "FocusBlock.cs 编译失败 (exit $LASTEXITCODE)" }

Write-Host "[3/5] 编译 Uninstall.exe..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/win32icon:$iconPath" `
  "/win32manifest:$manifestPath" `
  "/out:$(Join-Path $stageDir 'Uninstall.exe')" `
  "/reference:$fw\WPF\PresentationFramework.dll" `
  "/reference:$fw\WPF\PresentationCore.dll" `
  "/reference:$fw\WPF\WindowsBase.dll" `
  "/reference:$fw\System.Xaml.dll" `
  "/reference:$fw\System.dll" `
  "/reference:$fw\System.Core.dll" `
  (Join-Path $instDir 'UninstallApp.cs')
if ($LASTEXITCODE -ne 0) { throw "UninstallApp.cs 编译失败 (exit $LASTEXITCODE)" }

Write-Host "[4/5] 收集硬件监测运行库与 PawnIO 驱动并生成内嵌包..."
$requiredDlls = @(
  'LibreHardwareMonitorLib.dll',
  'BlackSharp.Core.dll',
  'DiskInfoToolkit.dll',
  'HidSharp.dll',
  'RAMSPDToolkit-NDD.dll',
  'System.Buffers.dll',
  'System.CodeDom.dll',
  'System.Memory.dll',
  'System.Numerics.Vectors.dll',
  'System.Runtime.CompilerServices.Unsafe.dll'
)
foreach ($dll in $requiredDlls) {
  $src = Join-Path $root "libs\$dll"
  if (-not (Test-Path $src)) { throw "缺少必需运行库: $src" }
  Copy-Item $src (Join-Path $stageDir "libs\$dll") -Force
}
Copy-Item $pawnSetup (Join-Path $stageDir 'deps\PawnIO_setup.exe') -Force

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "[5/5] 编译单文件安装程序 release\FocusBlock_Setup_v1.0.exe..."
$outSetup = Join-Path $releaseDir 'FocusBlock_Setup_v1.0.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 `
  "/win32icon:$iconPath" `
  "/win32manifest:$manifestPath" `
  "/resource:$payloadZip,FocusBlock.payload.zip" `
  "/out:$outSetup" `
  "/reference:$fw\WPF\PresentationFramework.dll" `
  "/reference:$fw\WPF\PresentationCore.dll" `
  "/reference:$fw\WPF\WindowsBase.dll" `
  "/reference:$fw\System.Xaml.dll" `
  "/reference:$fw\System.dll" `
  "/reference:$fw\System.Core.dll" `
  "/reference:$fw\System.IO.Compression.dll" `
  "/reference:$fw\System.Windows.Forms.dll" `
  "/reference:$fw\System.Drawing.dll" `
  (Join-Path $instDir 'SetupApp.cs')
if ($LASTEXITCODE -ne 0) { throw "SetupApp.cs 编译失败 (exit $LASTEXITCODE)" }

# Cleanup intermediate staging & payload.zip
Remove-Item -Recurse -Force $stageDir
Remove-Item -Force $payloadZip

$info = Get-Item $outSetup
Write-Host ""
Write-Host ("打包成功: {0} ({1:N2} MB)" -f $info.FullName, ($info.Length / 1MB))
