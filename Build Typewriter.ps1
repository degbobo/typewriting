$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.cache\dotnet'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    dotnet run --project native-tests/Typewriter.Tests.csproj -c Release -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Native checks failed; the release was not published.' }
    dotnet publish native/Typewriter.csproj -c Release --no-restore --self-contained false -o output/native-checkpoint/app-settings -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'Publishing failed.' }
    $appPath = Join-Path $PSScriptRoot 'output\native-checkpoint\app-settings\Typewriter.exe'
    $shortcutShell = New-Object -ComObject WScript.Shell
    $shortcut = $shortcutShell.CreateShortcut((Join-Path $PSScriptRoot 'Start Typewriter.lnk'))
    $shortcut.TargetPath = $appPath
    $shortcut.WorkingDirectory = Split-Path -Parent $appPath
    $shortcut.IconLocation = "$appPath,0"
    $shortcut.Description = 'Open Typewriter'
    $shortcut.Save()
    Write-Host 'Ready: output\native-checkpoint\app-settings\Typewriter.exe'
}
finally { Pop-Location }
