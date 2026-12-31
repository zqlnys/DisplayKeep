# DisplayKeep · 远程显示助手

运行在 Windows 11 x64 通知区域的远程桌面工具。RDP 断开后，它在当前账户下请求系统保持唤醒。重新连接后，自动释放这次请求。整个过程无需手动运行 CMD。

<p>
  <img src="docs/light.png" width="360" alt="浅色面板，正在监听远程桌面">
  <img src="docs/dark.png" width="360" alt="深色面板，已交回本机的模拟状态">
</p>

上图用模拟状态展示 2.1 的界面。首次使用时，「远程断开后保持本机解锁」和「登录 Windows 时启动」默认关闭。

## 使用

双击 `DisplayKeep.exe`。点 × 可收回托盘，右键托盘图标可查看运行记录或退出。保持唤醒由内置的 `不休眠.cmd` 完成，无需在「附加脚本」里选择文件。

- **防休眠**。可单独选择是否同时保持屏幕常亮。程序不会修改电源计划。
- **交回本机**。开启后，助手仅在观察到当前用户从已解锁的 RDP 会话断开时，尝试将桌面交回空闲的本机控制台。Windows 可能拒绝或仍要求登录，以「运行记录」里的核实结果为准。
- **附加脚本**。可选一个可信的本地 CMD，在每次断开并成功保活时额外运行一次。文件内容改变后需要重新选择。
- **虚拟显示器**。可安装一台 60 Hz 的虚拟屏，支持 1080p、1440p 和 4K。仅安装或移除驱动时需要管理员授权。防休眠可以独立使用。

> **注意**　交回成功后，电脑旁的任何人都能直接操作你的账户。网络中断也可能触发交回。若要保留锁屏，请先关闭该选项，或在远程桌面内锁定并确认已经显示锁屏界面，再断开。

适用范围为 Windows 远程桌面（RDP）。第三方远控软件如果没有改变 Windows 会话状态，就不会触发交回。更多说明见[使用指南](docs/usage.md)。

## 从源码构建

需要 Windows x64 和 .NET Framework 4.8 或 4.8.1。仓库已包含构建所需的驱动文件，使用系统自带的 MSBuild 即可离线编译。没有 NuGet 依赖。

在项目根目录打开终端，运行下列任意一条命令。

| 命令 | 结果 |
| --- | --- |
| `.\build.cmd` | 生成 `bin\Release\DisplayKeep.exe` |
| `.\build.cmd test` | 构建并检查会话逻辑、内嵌资源、驱动文件和显示模式 |
| `.\build.cmd uitest` | 再检查 WPF 面板、控件与导航，预览图输出到 `obj\Release\tests\` |

可直接双击 `build.cmd`。如果已允许本地 PowerShell 脚本，也可以用 `.\build.ps1 -Test` 或 `.\build.ps1 -UiTest`。两种入口调用同一个 [MSBuild 工程](DisplayKeep.csproj)。在 Visual Studio 中打开工程时，请安装 .NET Framework 4.8 开发工具。

测试使用模拟的会话切换，不会主动断开真实的远程桌面、解锁电脑或安装驱动。界面测试需要交互式 Windows 用户环境。模拟测试无法确定某台电脑的 Windows 策略是否允许交回桌面。

## 源码导航

| 文件 | 职责 |
| --- | --- |
| [Core.cs](src/Core.cs) · [不休眠.cmd](src/不休眠.cmd) | 程序入口、唤醒请求、配置、日志和脚本 |
| [Trigger.cs](src/Trigger.cs) | 托盘图标、会话通知和断开事件去重 |
| [Return.cs](src/Return.cs) | 交回本机的条件判断、Windows 接口和结果核实 |
| [Panel.xaml](src/Panel.xaml) · [Dashboard.cs](src/Dashboard.cs) | WPF 窗口布局、主题及操作 |
| [Monitor.cs](src/Monitor.cs) | 虚拟屏检测、驱动包校验、安装和移除 |
| [Icons.cs](tools/Icons.cs) | 构建时生成多尺寸程序图标和状态图标 |
| [tests](tests) | 会话模拟、资源校验、面板测试和预览绘制 |

## 第三方驱动

虚拟屏使用 [Virtual Display Driver 26.12.3](third_party/VirtualDisplayDriver/README.md)。本仓库随附上游预编译的 x64 驱动包文件及其 [MIT 许可证](third_party/VirtualDisplayDriver/LICENSE.txt)。驱动源码由[上游项目](https://github.com/VirtualDrivers/Virtual-Display-Driver/tree/26.12.3)维护。该许可证仅对应第三方驱动。
