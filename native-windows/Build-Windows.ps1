param([string]$OutputPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $framework 'csc.exe'))) { $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$compiler = Join-Path $framework 'csc.exe'
$references = @('WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Core.dll','System.dll','System.Security.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll') | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$output = if ($OutputPath) { $OutputPath } else { Join-Path $root 'AragoniteLauncher.exe' }
$arguments = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/codepage:65001',('/out:' + $output),('/resource:' + (Join-Path $PSScriptRoot 'Launcher.xaml') + ',Launcher.xaml'),('/resource:' + (Join-Path $root 'config\aragonite.json') + ',aragonite.json')) + $references + @((Join-Path $PSScriptRoot 'Launcher.cs'),(Join-Path $PSScriptRoot 'GameBridge.cs'),(Join-Path $PSScriptRoot 'NativeMinecraft.cs'),(Join-Path $PSScriptRoot 'MinecraftSession.cs'),(Join-Path $PSScriptRoot 'LaunchCinematic.cs'),(Join-Path $PSScriptRoot 'SkinView.cs'),(Join-Path $PSScriptRoot 'DiscordPresence.cs'))
$icon = Join-Path $PSScriptRoot 'aragonite.ico'
if (Test-Path $icon) { $arguments += '/win32icon:' + $icon; $arguments += '/resource:' + $icon + ',aragonite.ico' }
$heroImage = Join-Path $PSScriptRoot 'hero-image.png'
if (Test-Path $heroImage) { $arguments += '/resource:' + $heroImage + ',hero-image.png' }
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw 'Compilation du launcher interrompue.' }
Write-Host "Executable Windows : $output"

