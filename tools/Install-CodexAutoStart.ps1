param(
    [Parameter(Mandatory=$true)][string]$RuntimeDirectory,
    [string]$InstallDirectory,
    [string]$StartupDirectory
)
$ErrorActionPreference = 'Stop'
$petRuntime = [IO.Path]::GetFullPath($RuntimeDirectory)
$petLauncher = Join-Path $petRuntime '会话联动\启动当前会话联动.exe'
if (-not (Test-Path -LiteralPath $petLauncher -PathType Leaf)) { throw 'Complete session-enabled runtime required' }
if (-not $InstallDirectory) {
    $InstallDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\GPTWhiteDragon\Codex自动启动'
}
if (-not $StartupDirectory) { $StartupDirectory = [Environment]::GetFolderPath('Startup') }
$petInstall = [IO.Path]::GetFullPath($InstallDirectory)
$petStartup = [IO.Path]::GetFullPath($StartupDirectory)
$petCompiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$petSource = Join-Path $PSScriptRoot 'CodexAutoStart.cs'
$petExecutable = Join-Path $petInstall '小龙娘随Codex启动.exe'
$petStaging = Join-Path ([IO.Path]::GetTempPath()) ('WhiteDragonAutoStart-' + [guid]::NewGuid().ToString('N') + '.exe')
try {
    & $petCompiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /reference:System.Web.Extensions.dll (('/out:' + $petStaging)) $petSource
    if ($LASTEXITCODE -ne 0) { throw 'Auto-start launcher compilation failed' }
    New-Item -ItemType Directory -Force -Path $petInstall | Out-Null
    foreach ($petProcess in @(Get-Process -Name '小龙娘随Codex启动' -ErrorAction SilentlyContinue)) {
        if ([string]::Equals($petProcess.Path, $petExecutable, [StringComparison]::OrdinalIgnoreCase)) {
            Stop-Process -Id $petProcess.Id
            $petProcess.WaitForExit(5000) | Out-Null
        }
    }
    if (Test-Path -LiteralPath $petExecutable) {
        Copy-Item -LiteralPath $petExecutable -Destination ($petExecutable + '.bak-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
    }
    Copy-Item -LiteralPath $petStaging -Destination $petExecutable -Force
    Copy-Item -LiteralPath $petSource -Destination (Join-Path $petInstall 'CodexAutoStart.cs') -Force
    $petShortcutPath = Join-Path $petStartup '小龙娘随Codex启动.lnk'
    if (Test-Path -LiteralPath $petShortcutPath) {
        Copy-Item -LiteralPath $petShortcutPath -Destination (Join-Path $petInstall ('Startup.lnk.bak-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ')))
    }
    $petShell = New-Object -ComObject WScript.Shell
    $petShortcut = $petShell.CreateShortcut($petShortcutPath)
    $petShortcut.TargetPath = $petExecutable
    $petShortcut.Arguments = '--runtime "' + $petRuntime + '"'
    $petShortcut.WorkingDirectory = $petInstall
    $petShortcut.WindowStyle = 7
    $petShortcut.Description = '打开 Codex 时自动启动小龙娘及已配置的项目会话联动；手动退出桌宠后本次不重开。'
    $petShortcut.IconLocation = Join-Path $petRuntime '小龙娘.ico'
    $petShortcut.Save()
    # Exercise the same shortcut Windows will invoke at the next user logon.
    Start-Process -FilePath $petShortcutPath -WindowStyle Hidden
    $petReceipt = [ordered]@{
        installed_utc = [DateTime]::UtcNow.ToString('o')
        runtime_directory = $petRuntime
        executable = $petExecutable
        sha256 = (Get-FileHash -LiteralPath $petExecutable).Hash.ToLowerInvariant()
        startup_shortcut = $petShortcutPath
        shortcut_target = $petShortcut.TargetPath
        shortcut_arguments = $petShortcut.Arguments
        poll_seconds = 2
        existing_pet_and_hook_configuration_modified = $false
        undo = 'Delete this startup shortcut and stop only 小龙娘随Codex启动.exe; desktop pet and chat configuration remain available.'
    }
    $petReceipt | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $petInstall '安装记录.json') -Encoding UTF8
    $petReceipt | ConvertTo-Json -Depth 4
}
finally {
    if (Test-Path -LiteralPath $petStaging) { Remove-Item -LiteralPath $petStaging -Force }
}
