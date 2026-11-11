# 小龙娘 v10.15.2 联动修复预览版

本次预览包括最近几次本机会话联动更新：

- 可观察多个项目的主聊天。一条聊天完成后，其他项目正在执行的任务仍会驱动桌宠。观察范围为本机最近七天内最多 64 条近期活动的主聊天，排除子代理。
- 按聊天实际记录时间选择活跃会话，避开只有元数据的空聊天和滞后的文件修改时间。
- 可设置随 Microsoft Store 版 Codex 启动。
- 状态目录积累了大量历史文件时，优先检查最近符合大小限制的文件。会话日志截短或轮换时重新读取，发布状态遇到暂时的共享冲突时继续重试。

## 试用

1. 下载并解压 `xiaolongniang-v10.15.2-linkage-preview.1-windows-x64.zip` 到一个新目录。退出正在运行的其他小龙娘副本后，可直接双击 `启动小龙娘.exe`。 [预览版下载](https://github.com/linllllll1226-eng/xiaolongniang-desktop-pet/releases/tag/v10.15.2-linkage-preview.1)
2. 在解压目录打开 Windows PowerShell。需要跟随本机多个项目的聊天时运行：

```powershell
.\tools\Configure-Session.ps1 -ProjectPath $PWD.Path -AllMainSessions
& '.\会话联动\启动当前会话联动.exe'
```

只跟随一个项目时，省略 `-AllMainSessions` 并把 `-ProjectPath` 指向该项目。也可以使用 `-SessionPath` 和 `-FixedSession` 固定一条聊天。

如果希望随 Codex 打开，配置完联动后在同一目录运行：

```powershell
.\tools\Install-CodexAutoStart.ps1 -RuntimeDirectory $PWD.Path
```

安装器会将当前用户的登录启动快捷方式指向这份运行目录。要取消自动启动，在资源管理器打开 `shell:startup` 并移除 `小龙娘随Codex启动.lnk`，再从任务管理器结束同名后台程序。

联动在本机读取会话生命周期记录，生成状态与散列标识。压缩包内只有示例会话配置。文件哈希和验证范围随包提供；原生命令 Hooks、Windows 重新登录和 Codex 冷启动仍待实机复测。
