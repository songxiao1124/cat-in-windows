# 小猫桌宠 · Cat in Windows

我把自家猫咪做成了一只 Windows 桌宠。你打字时，它会在小键盘上敲前爪。闲下来，鼠标划过猫身，它就抬眼追随。点一下它，它可能拍起红绒球，也可能就地翻个肚皮。

![左边的小猫跟着按下 Ctrl + C，右边的小猫身旁亮起鼠标右键](docs/images/desktop-input.png)

## 和它玩

| 你的操作 | 小猫的反应 |
| --- | --- |
| 敲键盘 | 小猫轻敲前爪，爪边的键盘同步点亮按键，也能显示 `Ctrl + C` 这样的组合键。 |
| 待机时把鼠标划过猫身 | 小猫会抬眼追随。划过透明边缘或在桌面其他位置移动时，它继续做自己的事。 |
| 点击猫身 | 拍红绒球、扑跳、翻肚皮撒娇，三种玩法打乱轮换。 |
| 按住猫身拖动 | 把小猫放到桌面上喜欢的位置，下次启动时会记住。 |
| 让它自己待着 | 踩奶、舔爪、挠耳、慢走等 10 个动作随机轮播。每轮约 34 秒，中途被打断的动作会在本轮补播。 |

小猫以透明窗口置顶显示。鼠标提示可区分左右键、中键、侧键和滚轮方向。右键任务栏通知区域的小猫图标，可以调大小、暂停互动、关闭键鼠提示、打开点击穿透，或从 16 个动作中挑一个播放。

## 在 Windows 上运行

已有安装包时，双击 `CatDesk-Setup.exe`，按「安装」，之后可从开始菜单打开「小猫桌宠」。1.2.0 支持从 1.1.0 直接升级，保留位置和大小档位。

从源码运行时，在 Windows 11 上打开 PowerShell，进入包含 `build.ps1` 的项目根目录。构建脚本使用本机的 .NET Framework C# 编译器和 WPF 程序集，建议使用 .NET Framework 4.8 或更高的 4.x 版本。

**编译并启动免安装预览版**

```powershell
.\build.ps1 -PreviewOnly
.\output\CatDesk-Preview\CatDesk-Preview.exe
```

预览程序从同目录的 `assets` 文件夹加载动画。移动预览版时请复制整个 `CatDesk-Preview` 文件夹。

**生成正式安装包**

```powershell
.\build.ps1
```

脚本会编译桌宠和安装程序，验证安装、覆盖升级、修复及卸载流程。生成的安装包位于 `dist/CatDesk-Setup.exe`，分发用的压缩包位于 `dist/CatDesk-Windows.zip`。

## 源码和素材

| 路径 | 用途 |
| --- | --- |
| `src/` | C# 桌宠程序。WPF 绘制透明窗口和 GIF，Windows Forms 提供托盘菜单，Windows Raw Input 驱动键鼠反馈。 |
| `installer/` | 安装、升级、卸载、版本信息、应用清单和安装验证。 |
| `assets/cat.ico` | 桌宠和安装程序使用的图标。 |
| `output/generated-cat-gifs/gifs/` | 16 个透明 GIF 构建素材。保留目录和文件名中的两位动作编号，脚本按编号装配。 |
| `docs/images/` | README 中使用的实际效果图。 |
| `build.ps1` | 预览版和安装包的构建入口。 |

键鼠反馈在本机处理。程序用当前按键和鼠标状态绘制提示，不保存输入历史。正式版将大小档位和屏幕坐标保存在 `%LOCALAPPDATA%\CatInWindows\pet-window.ini`。
