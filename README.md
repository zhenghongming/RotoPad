<p align="center">
  <img src="src/RotoPad.App/Resources/icon.svg" alt="RotoPad Logo" width="96" height="96" />
</p>

<h1 align="center">RotoPad（旋盘）</h1>

<p align="center">
  纯本地、离线运行的 Windows 快捷动作与 3D 径向轮盘效率工具（.NET 10 WPF）
</p>

---

## 核心特性

- **多形态快捷触发**
  - **3D 立体径向轮盘菜单**：支持鼠标手势划动或全局热键呼出，内建三种 3D 立体风格（**精密阶梯机械盘**、**实体键帽转盘**、**微倾透视全息转盘**）及经典平面回退；三种 3D 风格的配色与材质均跟随当前轮盘风格主题统一派生；全息转盘支持零重建 GPU 鼠标视差微倾；内三圈支持 `8+8+8` / `8+16+24` 扩容、每项最多 7 个子动作展开，并自带子动作去重校验。
  - **快捷动作面板**：中键或热键在光标处呼出网格面板，支持按前台进程自动切换上下文页、面板内搜索、拖拽排序、固定网格容量预检与 9 套成套外观主题（轮盘与面板通过 `Data/styles.json` 统一驱动，支持外部自定义）。
  - **全局热键 & 两段式扩展热键**：支持单动作全局热键、系统功能热键（面板 / 轮盘 / 启动器 / 黑名单 / 上下文菜单）以及扩展模式位置键，内置冲突检测。
  - **鼠标手势 & 悬浮按钮**：按住触发键绘制方向轨迹触发动作；可将任意动作钉在桌面作为常驻悬浮按钮，支持自动吸附与按进程显隐。
  - **文本指令 & 搜索启动器**：输入 `/指令词` 自动展开替换文本或执行动作；全局热键唤起搜索启动器即时检索全部动作。
  - **定时与事件触发**：支持 Cron / 间隔定时任务，以及窗口切换、剪贴板变动、磁盘变更等系统事件触发。
- **可编程组合动作引擎**
  - 支持简单动作、文本动作与组合动作（步骤树 + 拖拽重排 + 变量表 + 流控分支/循环 + 31 个内置模块，涵盖启动程序、网址、按键/文本注入、文件操作、剪贴板、UIA 选区读取、动态 C# 脚本/表达式、自定义表单、进度条、二维码等）。
- **纯本地便携存储 & 动作分享**
- 所有配置、页面、图标与日志均保存在运行目录下（`Data/`、`Logs/`）；除可选的「开机自启」会写入当前用户的 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 外，不写其它注册表项，可整目录拷贝迁移。
  - 支持将单个动作连同图标打包导出为 `.rpaction` 分享文件（拖出桌面或右键导出），并可重新导入。

---

## 功能演示

> 以下 GIF 均为实机录制，已压缩为 8fps、宽 640px、循环播放，并按需懒加载。

<table>
  <tr>
    <td width="50%" valign="top">
      <b>3D 立体轮盘 · 不同配色 + 3D 形态</b><br/>
      <img src="docs/gifs/demo-wheel-styles.gif" alt="轮盘风格展示" loading="lazy" decoding="async" />
    </td>
    <td width="50%" valign="top">
      <b>3D 立体风格切换 · 机械盘 / 键帽转盘 / 全息 / 经典平面</b><br/>
      <img src="docs/gifs/demo-3d-styles.gif" alt="3D 立体风格切换" loading="lazy" decoding="async" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>中键呼出动作面板 · 一键启动常用程序</b><br/>
      <img src="docs/gifs/demo-panel.gif" alt="动作面板" loading="lazy" decoding="async" />
    </td>
    <td width="50%" valign="top">
      <b>拖拽快捷方式到面板 · 自动生成动作与图标</b><br/>
      <img src="docs/gifs/demo-shortcuts.gif" alt="拖拽快捷方式创建动作" loading="lazy" decoding="async" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>从动作页拖拽动作到轮盘 · 右键配置子动作</b><br/>
      <img src="docs/gifs/demo-drag-subactions.gif" alt="拖拽动作到轮盘与子动作配置" loading="lazy" decoding="async" />
    </td>
    <td width="50%" valign="top">
      <b>示例动作库浏览 · 轮盘风格即时切换</b><br/>
      <img src="docs/gifs/demo-library-styles.gif" alt="示例动作库与风格切换" loading="lazy" decoding="async" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>文本列表 · 常用片段一键输入</b><br/>
      <img src="docs/gifs/demo-text.gif" alt="文本列表" loading="lazy" decoding="async" />
    </td>
    <td width="50%" valign="top">
      <b>悬浮按钮常驻桌面 · JSON 格式化 / 划词 Everything / 划词网页搜索</b><br/>
      <img src="docs/gifs/demo-float-crossapp.gif" alt="悬浮按钮与跨应用调用" loading="lazy" decoding="async" />
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <b>全局搜索启动器 · 输入关键字即时过滤并回车执行</b><br/>
      <img src="docs/gifs/demo-launcher.gif" alt="搜索启动器" loading="lazy" decoding="async" />
    </td>
    <td width="50%" valign="top">
      <b>鼠标手势 · 按住侧键划出轨迹触发动作</b><br/>
      <img src="docs/gifs/demo-gesture.gif" alt="鼠标手势" loading="lazy" decoding="async" />
    </td>
  </tr>
  <tr>
    <td colspan="2" valign="top">
      <b>组合动作编辑器 · 模块工具箱 / 步骤树 / 属性面板 / 运行日志</b><br/>
      <img src="docs/gifs/demo-combo-editor.gif" alt="组合动作编辑器" loading="lazy" decoding="async" />
    </td>
  </tr>
</table>


---

## 项目架构

```text
RotoPad.sln
├── src/RotoPad.Core        # 核心模型、组合引擎、表达式引擎、手势识别、3D 透视投影、MVVM 基类
├── src/RotoPad.Storage     # JSON 配置/页面/备份持久化与日志保留
├── src/RotoPad.App         # WPF + WinForms 桌面交互层、3D 轮盘渲染器与系统钩子服务
└── src/RotoPad.Tests       # 离线单元测试宿主（.NET Exe，直接 dotnet run 执行）
```

---

## 环境要求与构建

- **运行环境**：Windows 10 / 11（x64）+ [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/)
- **开发环境**：.NET 10 SDK

```bash
# 1. 构建全解决方案
dotnet build RotoPad.sln

# 2. 运行全量离线测试（注意：测试工程为 Exe 宿主，请用 dotnet run 而非 dotnet test）
dotnet run --project src/RotoPad.Tests/RotoPad.Tests.csproj
```

### 发布单文件可执行程序

> 发布形态固定为 **框架依赖单文件**（不提供 self-contained 独立包）：目标机需安装 .NET 10 Desktop Runtime。

```powershell
# 框架依赖单文件发布（需目标机已安装 .NET 10 桌面运行时，输出至 publish/；单行兼容 CMD / PowerShell / Git Bash）
dotnet publish src/RotoPad.App/RotoPad.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

发布后 `publish/` 目录包含 `RotoPad.exe` 以及用于动态 C# 脚本编译期元数据引用的 `RotoPad.dll` 与 `RotoPad.Core.dll`，分发时请保持三者同目录（打包 zip 时一并包含）。

# 将 publish/ 三个文件打包为 zip（例如 RotoPad-v0.2.0-win-x64.zip，zip 内直接放三个文件或放同一子文件夹均可）
Compress-Archive -Path publish\* -DestinationPath RotoPad-v0.2.0-win-x64.zip

# 生成分发 zip 的 SHA256 清单（标准 sha256sum 格式：“<64位哈希>  <zip文件名>”，也可上传为 RotoPad-v0.2.0-win-x64.zip.sha256）
$hash = (Get-FileHash .\RotoPad-v0.2.0-win-x64.zip -Algorithm SHA256).Hash.ToUpperInvariant()
"$hash  RotoPad-v0.2.0-win-x64.zip" | Set-Content -Encoding utf8 sha256sums.txt
```

版本号统一在根目录 `Directory.Build.props` 的 `<Version>` 维护；发布前更新版本号并打 `vX.Y.Z` 标签，将 `publish/` 三个文件打包为 zip 连同 `sha256sums.txt`（或 `<zip文件名>.sha256`）一并上传到 Releases。一键更新优先核对 GitHub 资产自带的 SHA256 digest，其次解析 sha256 清单中**对应 zip 文件名**的哈希；若 Release 提供了 sha256 文件但下载失败、找不到该 zip 的有效条目或哈希不一致，会中止更新而不会静默跳过。

### 本地部署脚本

```powershell
# 将 publish/ 产物复制到指定目录并启动（省略 -TargetDir 时默认输出至仓库下 dist/）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/deploy.ps1 -TargetDir "C:\Tools\RotoPad"
```

### 重新生成应用图标

```bash
# 从矢量源码重新生成 16/24/32/48/64/128/256 多尺寸 icon.ico 与 icon.svg
node tools/generate_icons.mjs
```

---

## 文档

- [RotoPad 文档](docs/RotoPad文档.md) — 使用手册（快速开始、参数语法、流控、全部模块参数、轮盘与外观、常见问题）＋ 详细设计（技术栈、架构分层、引擎机制、渲染实现）＋ 附录（弹框主题与迭代修复记录）

---

## 隐私与联网说明

- 所有配置、页面、图标与日志均保存在程序目录下的 `Data/`、`Logs/`；除可选的「开机自启」会在当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入 `RotoPad` 值外，不写其它注册表项，不上传云端。程序本身**不包含遥测或统计**。
- 检查更新（设置 → 关于）：开启「启动时自动检查更新」或手动点击「检查更新」时，仅访问 GitHub Releases 接口读取版本信息；发现新版本只做提醒，不会静默下载或安装，需你在确认框中同意后才会下载并替换程序文件（保留 `Data/`、`Logs/`）。
- 仅当你主动配置并触发会联网的模块/模板（如打开网址、脚本拉取远程内容、示例模板「更新 GitHub Hosts」）时才会访问网络。

## 安全软件误报说明

- RotoPad 需要注册全局热键、键鼠钩子并模拟按键/文本注入，且可选开机自启，这些行为与部分安全软件的启发式规则重合，**Windows Defender / SmartScreen 或第三方杀毒软件可能误报**。
- 请仅从本仓库 Releases 下载并核对发布页给出的 SHA256，或按上方命令从源码自行构建。如不放心，可自行用多引擎在线扫描或审阅源码。
- 本软件不包含任何后门、隐藏网络通信或未公开的提权行为；全部源码公开可审计。

## 使用边界与免责声明

- 组合动作中的脚本、按键注入、文件操作等模块会按你的配置在本机执行，请勿运行来源不明的动作包（`.rpaction`）或脚本。
- 自动化操作会操作当前前台窗口与焦点，请确认影响范围后再使用；因使用本软件或第三方动作包造成的任何直接或间接损失，作者与贡献者不承担责任（详见 [LICENSE](LICENSE)）。

---

## 开源协议与声明

- 本项目基于 [MIT License](LICENSE) 开源；所引用的第三方 NuGet 组件许可见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- **独立声明**：RotoPad 是独立开发的纯本地开源桌面效率工具，与任何同类商业软件或其开发商均无隶属、授权或合作关系。
