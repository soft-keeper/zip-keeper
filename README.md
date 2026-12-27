# ZipKeeper（Windows · WPF / .NET 5 · 完全自包含）

[![Windows Build](https://github.com/soft-keeper/zip-keeper/actions/workflows/windows-build.yml/badge.svg)](https://github.com/soft-keeper/zip-keeper/actions/workflows/windows-build.yml)

面向 Windows 平台的桌面压缩文件管理器：原生 WPF 桌面界面 + 真正可用的压缩/解压引擎 + 内置图片、视频、PDF 压缩工具。

**整体为一个独立自运行的功能闭环**：7-Zip、FFmpeg、qpdf 与许可证全部随程序提供，不读取系统 PATH、不调用本机安装的 7-Zip / FFmpeg / Ghostscript，也无需安装 .NET 运行时；只有压缩包与用户选择的多媒体文件会进入处理流程，全部本地离线完成。

| 项目 | 说明 |
| --- | --- |
| 源代码仓库 | <https://github.com/soft-keeper/zip-keeper> |
| 问题反馈 | <https://github.com/soft-keeper/zip-keeper/issues> |

## 界面与功能

- **桌面界面**：无边框标题栏、渐变工具栏与 7 个图标按钮、导航/地址栏/搜索栏、左侧文件夹树与详细信息栏、六列文件列表、底部状态栏；界面简洁，无广告位。
- **浏览压缩包**：支持 ZIP、7Z、RAR、TAR、TAR.GZ / TGZ、GZ、BZ2、XZ、ISO、CAB、WIM 等 7-Zip 可读格式；双击进入文件夹，`..(上层目录)` 返回。
- **真实归档操作**（由随包内置的 7-Zip 25.01 引擎完成）：
  - 新建压缩包：ZIP / 7Z / TAR / TAR.GZ，压缩等级 0–9，ZIP/7Z 密码与 AES-256，7Z 可加密文件名；
  - 解压到：可选全部或仅选中项目、覆盖策略、完成后打开文件夹，带进度与取消；
  - 添加到压缩包：文件/文件夹加入当前压缩包当前目录（自动重命名到子目录）；
  - 删除、重命名（F2）、测试压缩包完整性、查看压缩包信息；
  - 加密包自动提示输入密码（7Z 头加密 / ZIP 内容加密）；
  - 双击压缩包内文件：解压到临时目录并用默认程序打开。
- **文件系统浏览**：左侧快捷入口（联系人、链接、视频、搜索、图片、文档、下载、桌面、此电脑与磁盘）、历史前进/后退、双击 ZIP 在 ZipKeeper 中打开、删除文件到回收站、重命名、新建压缩包。
- **文件关联与资源管理器右键菜单**：设置中可注册/取消压缩包文件关联（.zip、.7z、.rar、.tar、.gz、.tgz、.bz2、.xz、.iso、.cab、.wim、.arj、.lzh）与资源管理器右键菜单，默认设置写入当前用户（HKCU）、无需管理员权限：
  - **Windows 11 现代右键菜单**（稀疏 MSIX 包 + 原生 `IExplorerCommand` COM 扩展）：右键**一级菜单**直接显示可展开的 **ZipKeeper** 项（与 Bandizip 一致），悬停展开二级菜单：
    - 压缩包：`解压到此处`、`解压到 <名称>\`、`解压到其他文件夹...`、`用 ZipKeeper 打开...`、`测试压缩包...`、`压缩包信息...`；
    - 文件 / 文件夹：`压缩到 ZipKeeper 压缩包...`（支持多选）、`用 ZipKeeper 打开`；
    - 文件夹空白处：`在此处新建 ZipKeeper 压缩包...`、`打开 ZipKeeper`；
  - **经典右键菜单**（Windows 11 “显示更多选项” / Windows 10 一级菜单）：压缩包提供用 ZipKeeper 打开、解压到当前文件夹、解压到同名文件夹、解压到指定文件夹...；文件/文件夹提供压缩到 ZipKeeper 压缩包...；空白处提供在此处新建 ZipKeeper 压缩包...；
  - 应用内列表右键同步提供“解压到当前文件夹 / 解压到同名文件夹 / 解压到...”。
- **搜索**：当前目录即时过滤；“高级”支持递归整包搜索与区分大小写；清空输入即恢复列表。
- **排序与视图**：点击表头切换升/降序（文件夹始终在前）；支持详细信息、大图标、列表三种视图并保持选择同步。
- **全部内置的本地压缩工具**（无需任何额外软件）：
  - **图片压缩**：JPG/JPEG/PNG/BMP 批量压缩，质量 10–100、最大边宽限制，输出到单独目录；
  - **视频压缩**：内置 FFmpeg（H.264 + AAC，输出 MP4），4 种压缩方案，实时进度、取消、前后大小对比；
  - **PDF 压缩**：内置 qpdf，支持无损压缩 / 平衡压缩 / 强力压缩三种方案；可重压缩数据流、生成对象流，并在有损方案中将符合条件的图片优化为 JPEG；支持加密 PDF（对话框提供密码框，密码错误会提示重试）；输出不会比原文件更大。
- **体验细节**：自适应屏幕工作区与 DPI、最大化不遮挡任务栏、取消正在进行的操作、延迟显示的忙碌遮罩、Toast 提示、右键菜单、拖放（文件拖入=添加/新建压缩包，空白窗口拖入压缩包=打开）、设置持久化、反馈复制、关于窗口、所有对话框支持 Esc 关闭。

## 界面截图

| 主界面 | 大图标视图 |
| --- | --- |
| ![主界面](docs/screenshots/main-demo-project.png) | ![大图标视图](docs/screenshots/large-icons.png) |

| 工具箱 | 新建压缩包 |
| --- | --- |
| ![工具箱](docs/screenshots/toolbox.png) | ![新建压缩包](docs/screenshots/new-archive.png) |

| 解压到 | 设置（常规、资源管理器集成与内置组件） |
| --- | --- |
| ![解压到](docs/screenshots/extract-dialog.png) | ![设置](docs/screenshots/settings.png) |

| 图片压缩 | 视频压缩（内置 FFmpeg 实际完成） | PDF 压缩（内置 qpdf 实际完成） |
| --- | --- | --- |
| ![图片压缩](docs/screenshots/image-compress.png) | ![视频压缩](docs/screenshots/video-compress.png) | ![PDF 压缩](docs/screenshots/pdf-compress.png) |

| 关于（项目主页与问题反馈） |
| --- |
| ![关于](docs/screenshots/about.png) |

## 快速开始

### 直接运行（推荐）

发布好的自包含版本位于 `dist\ZipKeeper\`（也可直接分发/解压 `dist\ZipKeeper-win-x64.zip`；Windows 10/11 x64，无需安装 .NET 运行时或任何第三方软件）：

> GitHub Actions 会在推送到 `main` 或发布 `v*` 标签时构建 Windows 版本；可在 Actions 页面的 `ZipKeeper-windows` Artifacts 或 GitHub Releases 下载 `ZipKeeper-win-x64.zip` 与 `ZipKeeper-Setup-1.1.4-x64.exe`（`dist\` 目录不提交到 Git 仓库）。

```powershell
# 直接启动（无参数时进入“下载”等文件夹浏览）
.\dist\ZipKeeper\ZipKeeper.exe

# 启动时打开指定压缩包
.\dist\ZipKeeper\ZipKeeper.exe "D:\path\to\archive.zip"
```

> 请保持整个 `ZipKeeper` 文件夹（包含 `Tools\7z`、`Tools\ffmpeg`、`Tools\qpdf`）完整；压缩包引擎与全部压缩工具都从程序自身目录加载。

### 使用安装程序

也可以运行 Inno Setup 生成的安装程序：

```powershell
.\dist\ZipKeeper-Setup-1.1.4-x64.exe
```

- 默认按当前用户安装到 `%LOCALAPPDATA%\Programs\ZipKeeper`，无需管理员权限；
- 安装向导“资源管理器集成”任务中默认勾选“关联压缩包文件”与“添加资源管理器右键菜单”，卸载时自动清理；
- 自动创建开始菜单快捷方式，可选创建桌面快捷方式；
- 通过 Windows“应用和功能”或安装目录下的 `unins000.exe` 卸载；
- 安装程序与主程序默认使用项目内置的自签名开发证书签名，便于小范围安装体验；首次使用可先执行 `installer\trust-dev-cert.ps1` 让当前用户信任该证书（详见“Windows 安装程序与签名”）。

### 文件关联与资源管理器右键菜单

- **安装版**：按安装向导中的“资源管理器集成”任务默认启用关联与右键菜单。
- **便携版 / 随时调整**：右上角菜单 → 设置... → “资源管理器集成”，勾选“关联压缩包文件”和/或“添加资源管理器右键菜单”，点击“保存设置”。注册表项会指向当前运行的 `ZipKeeper.exe` 路径。
- **Windows 10/11 默认程序**：系统不允许程序静默抢占默认应用。启用关联后若双击压缩包仍由其他程序打开，请在设置中点击“打开 Windows 默认应用设置”（或 系统设置 → 应用 → 默认应用），将 `.zip`、`.7z` 等文件类型设为 ZipKeeper；ZipKeeper 也会出现在“打开方式”列表中。
- **Windows 11 一级菜单与二级子菜单**：程序目录内置稀疏 MSIX 包 `ZipKeeper.ShellExtension.msix`、原生 COM 扩展 `ZipKeeper.ShellExtension.dll` 与宽松注册回退所需的 `AppxManifest.xml` / 徽标资源。在设置中启用“添加资源管理器右键菜单”（或安装时勾选对应任务）后，程序会先把这些扩展文件复制到当前用户可写的 `%LOCALAPPDATA%\ZipKeeper\ShellExtension`，写入记录实际 `ZipKeeper.exe` 路径的 `ZipKeeper.home`，再从该目录注册 Windows 11 现代右键菜单（`ZipKeeper.ShellExtension` 稀疏包）；这样即使程序以全机方式安装在 `C:\Program Files\ZipKeeper`、注册进程以普通用户权限运行，也能成功创建 AppX 元数据并显示**一级菜单 ZipKeeper + 悬停展开的二级子菜单**。同时经典菜单也会照常写入注册表。
  - 若现代菜单注册失败（例如系统未开启“开发者模式”且开发签名证书未受机器信任），经典菜单仍会启用，设置窗口与保存提示会给出原因；可开启 Windows“开发者模式”，或以管理员身份运行 `installer\trust-dev-cert.ps1 -Machine` 信任开发证书后重新保存设置。
  - 取消右键菜单或卸载程序时会自动 `Remove-AppxPackage` 清理现代菜单包与经典注册表键。
- **经典右键菜单项**（Windows 11 “显示更多选项” / Windows 10）：
  - 压缩包：`用 ZipKeeper 打开`、`解压到当前文件夹`、`解压到同名文件夹`、`解压到指定文件夹...`；
  - 文件 / 文件夹：`压缩到 ZipKeeper 压缩包...`；
  - 文件夹空白处：`在此处新建 ZipKeeper 压缩包...`。
- **快捷解压**（右键菜单与应用内“解压到当前文件夹 / 解压到同名文件夹”）使用覆盖模式写入目标目录且不弹确认；需要选择覆盖策略时请使用“解压到...”。
- **相关命令行参数**（资源管理器与安装程序使用）：

| 参数 | 作用 |
| --- | --- |
| `--extract-here <压缩包>` | 解压到压缩包所在文件夹（当前文件夹） |
| `--extract-folder <压缩包>` | 解压到压缩包同名的子文件夹 |
| `--extract-to <压缩包>` | 打开压缩包并显示“解压到”对话框 |
| `--compress <文件或文件夹> [...]` | 打开新建压缩包对话框并预填全部选中项（支持多选） |
| `--new-archive <文件夹>` | 在该文件夹中新建压缩包 |
| `--test-archive <压缩包>` | 打开压缩包并测试完整性 |
| `--archive-info <压缩包>` | 打开压缩包并显示压缩包信息 |
| `--register-associations` / `--unregister-associations` | 无界面注册 / 取消压缩包文件关联 |
| `--register-context-menu` / `--unregister-context-menu` | 无界面注册 / 取消资源管理器右键菜单（含 Windows 11 现代菜单包） |
| `--register-shell` / `--unregister-shell` | 无界面同时注册 / 取消以上两项 |

也可以用资源管理器把压缩包拖到窗口，或按 `Ctrl+O` / 点击右上角菜单“打开压缩包...”。

### 打开压缩包后

- **进入/返回**：双击文件夹或选中后按 `Enter`；点击 `..(上层目录)` 或按 `Backspace` 返回；工具栏 `←/→` 浏览历史。
- **解压**：选中项目（可多选）后点击“解压到”，在对话框确认目标目录；不选任何项目则解压全部。
- **添加**：点击“添加”，选择文件或文件夹，会加入到当前所在的压缩包目录。
- **新建压缩包**：点击“添加 → 新建压缩包...”，或右上角菜单 / 工具箱；支持压缩等级、密码、加密文件名。
- **删除 / 重命名**：选中后点击“删除”或按 `Delete`；`F2` 重命名。
- **搜索**：在右上搜索框输入关键词；点击“高级”可开启“包含子文件夹（整包搜索）”与“区分大小写”。
- **视图**：导航栏 `≡▾` 按钮切换详细信息 / 大图标 / 列表。
- **工具箱**：点击工具栏“工具箱”。
- **视频压缩**：点击“视频压缩”，选择视频 → 选择压缩方案 → “开始压缩”；使用内置 FFmpeg 输出 MP4（H.264 + AAC）。
- **PDF 压缩**：点击“PDF压缩”，选择 PDF 与压缩方案（无损 / 平衡 / 强力）；加密 PDF 在“PDF 打开密码”中填入密码；使用内置 qpdf 输出压缩后的 PDF。

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl+O` | 打开压缩包 |
| `Ctrl+N` | 新建压缩包 |
| `Ctrl+F` | 聚焦搜索框 |
| `F5` | 刷新当前压缩包 / 文件夹 |
| `Enter` | 打开选中的文件/文件夹 |
| `Backspace` | 返回上一级（搜索状态下退出搜索） |
| `Delete` | 删除选中的项目（压缩包条目或磁盘文件到回收站） |
| `F2` | 重命名选中项 |
| `Ctrl+A` | 全选列表项 |
| `Esc` | 关闭对话框；在搜索框中清空搜索 |

## 内置组件（全部随程序提供，不依赖本机安装）

| 组件 | 用途 | 版本与来源 | 许可证 |
| --- | --- | --- | --- |
| `Tools\7z\7z.exe` + `7z.dll` | 压缩包浏览、创建、解压、添加、删除、重命名、测试 | 7-Zip 25.01 x64 | GNU LGPL，`Tools\7z\License.txt` |
| `Tools\ffmpeg\ffmpeg.exe` | 视频压缩（libx264 + AAC → MP4）、视频时长探测 | FFmpeg N-92722-gf22fcd4483（4.1 系列静态 GPL 构建，取自 `@ffmpeg-installer/win32-x64` 4.1.0） | GPLv3，`Tools\ffmpeg\LICENSE.txt` |
| `Tools\qpdf\qpdf.exe` + `qpdf30.dll` + VC 运行库 DLL | PDF 数据流重压缩、对象流生成、嵌入图片 JPEG 优化、加密 PDF 读取 | qpdf 12.4.3（Windows x64 官方构建） | Apache License 2.0，`Tools\qpdf\LICENSE.txt` |
| System.Drawing（.NET Windows Desktop 运行时） | 图片压缩 | 随自包含运行时 | .NET 许可 |

**独立性约束（代码层保证）**：

- `SevenZipService.SevenZipPath` 只查找 `AppContext.BaseDirectory\Tools\7z\7z.exe`，不回退到 `Program Files\7-Zip` 或 `PATH`。
- `MediaToolsService.FindFfmpeg()` / `FindQpdf()` 只查找程序自身目录下的 `Tools\ffmpeg\ffmpeg.exe` 与 `Tools\qpdf\qpdf.exe`。
- 设置窗口不提供本机工具路径配置，只显示内置组件是否就绪。
- 所有操作均通过进程参数列表调用随包二进制，全程离线，不上传文件、不下载组件。

## 从源码构建

环境要求：Windows 10/11 x64，.NET 5 SDK（本项目在 5.0.400 上开发与验证，C# 9）；构建 Windows 11 现代右键菜单扩展还需要 Visual Studio Build Tools（MSVC C++ 工具链）与 Windows 10/11 SDK。

```powershell
# 编译（Tools 下的 7z / ffmpeg / qpdf 会自动复制到输出目录）
dotnet build src/ZipKeeper/ZipKeeper.csproj -c Debug

# 直接运行（可带一个压缩包路径或文件夹路径作为启动参数）
dotnet run --project src/ZipKeeper/ZipKeeper.csproj -c Debug -- "D:\path\to\archive.zip"

# 发布自包含 x64 版本（无需目标机器安装 .NET 或任何外部工具）
dotnet publish src/ZipKeeper/ZipKeeper.csproj -c Release -r win-x64 --self-contained true `
  -p:DebugType=None -p:DebugSymbols=false -o dist/ZipKeeper

# 构建 Windows 11 现代右键菜单扩展（原生 DLL + 稀疏 MSIX）到指定目录
powershell -NoProfile -ExecutionPolicy Bypass -File src\ZipKeeper.ShellExtension\build.ps1 `
  -Version 1.1.4 -OutputDir dist\ZipKeeper
```

> `dotnet build` / `dotnet publish` 本身不编译原生 ShellExtension；完整发布与安装包构建请使用 `installer\build.ps1`，它会自动编译 `ZipKeeper.ShellExtension.dll`、打包并签名 `ZipKeeper.ShellExtension.msix`，再一并写入 `dist\ZipKeeper\`、便携版 zip 与安装程序。

重新生成图标与应用图标（可选，需要 Python 3 + Pillow）：

```powershell
python tools\generate_assets.py
```

> 应用图标由 `assets\zip-keeper-new.png` 生成（圆角方形、透明边角），输出 `src\ZipKeeper\Assets\app.ico`（16/24/32/48/64/128/256 多尺寸）、`app_256.png` 与 `logo.png`。替换源图后重新运行脚本即可同步更新窗口图标、exe 内嵌图标、安装程序图标以及标题栏/关于窗口中的图标；也可以传入其他源图路径，例如 `python tools\generate_assets.py assets\zip-keeper.png`。

> 内置二进制下载来源（仅开发时获取，已提交在 `src\ZipKeeper\Tools\`）：
> - FFmpeg：`https://registry.npmmirror.com/@ffmpeg-installer/win32-x64/-/win32-x64-4.1.0.tgz`
> - qpdf：`https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3-msvc64.zip`
> - 7-Zip：本机已安装的 7-Zip 25.01 发行文件（`7z.exe`、`7z.dll`、`License.txt`）

## Windows 安装程序与签名

安装包使用 **Inno Setup 6** 构建，默认生成 `dist\ZipKeeper-Setup-1.1.4-x64.exe`。

### 安装程序构建

前置条件：

- 已安装 .NET 5 SDK（用于发布程序）
- 已安装 Inno Setup 6（例如：`winget install JRSoftware.InnoSetup`；`ISCC.exe` 默认安装到 `%LOCALAPPDATA%\Programs\Inno Setup 6`）
- 已安装 Windows SDK（用于 `signtool.exe`；若使用 `-SkipSign` 可跳过）

一条命令完成“发布自包含程序 → 签名主程序 → 生成便携版 zip → 编译安装程序 → 签名安装程序”：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File installer\build.ps1
```

常用参数：

| 参数 | 说明 |
| --- | --- |
| `-Version 1.1.4` | 指定版本号（同时影响 exe 版本信息与安装包文件名） |
| `-SkipPublish` | 复用 `dist\ZipKeeper\` 中已发布的文件，跳过 `dotnet publish` |
| `-SkipSign` | 跳过主程序与安装程序签名（无需 Windows SDK / 证书） |
| `-SkipPortableZip` | 不生成 `dist\ZipKeeper-win-x64.zip` |
| `-SkipInstaller` | 只发布/打包/签名，不编译安装程序 |
| `-InnoSetupPath <path>` | 手动指定 `ISCC.exe` 路径 |
| `-SignToolPath <path>` | 手动指定 `signtool.exe` 路径 |
| `-PfxPath <path>` / `-PfxPassword <pwd>` | 使用其他代码签名证书（例如正式发布时的商业证书） |

> `installer\ZipKeeper.iss` 也可以直接用 Inno Setup IDE 或 `ISCC.exe` 编译（需先执行过发布，使 `dist\ZipKeeper` 存在）。

### 默认开发签名证书

项目内置了一份**仅用于内部 / 小范围安装体验**的自签名代码签名证书：

| 文件 | 说明 |
| --- | --- |
| `installer\certs\ZipKeeper-Dev.pfx` | 含私钥的 PFX，默认密码：`ZipKeeper-Dev-2026` |
| `installer\certs\ZipKeeper-Dev.cer` | 公开证书，用于导入其他测试机器的受信任存储 |

- 主题：`CN=ZipKeeper Dev Code Signing, O=ZipKeeper, C=CN`
- 指纹：`061C0BE4ADF078AB2698B8CDC275A5A04A4E5C33`
- 有效期：2026-12-16 至 2036-12-16
- `installer\build.ps1` 默认使用该 PFX 对 `dist\ZipKeeper\ZipKeeper.exe` 和安装程序进行 SHA-256 签名。

**让当前测试机器信任该证书**（导入当前用户的“受信任的根证书颁发机构”和“受信任的发布者”，无需管理员）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File installer\trust-dev-cert.ps1
# 移除信任
powershell -NoProfile -ExecutionPolicy Bypass -File installer\trust-dev-cert.ps1 -Remove
```

未信任该证书时，Windows 仍可运行安装程序，但会显示“未知发布者”/SmartScreen 提示；执行 `trust-dev-cert.ps1` 后，`ZipKeeper.exe` 与安装程序签名状态为“有效”，UAC/属性中发布者显示为 `ZipKeeper Dev Code Signing`。

> ⚠️ 该证书为公开提交在仓库内的自签名测试证书（私钥已随仓库提供），**仅适用于内部测试与小范围安装体验**；正式对外发布请使用受信任的商业代码签名证书，通过 `-PfxPath` 与 `-PfxPassword` 替换，并移除或妥善保管测试私钥。

## GitHub Actions 自动构建（Windows）

仓库通过 `.github/workflows/windows-build.yml` 在 GitHub 托管运行器 `windows-latest` 上自动构建 Windows 版本：

- 触发条件：推送到 `main`、提交 Pull Request、推送 `v*` 标签，或在 Actions 页面手动运行 `workflow_dispatch`
- 构建流程：检出代码 → 安装 .NET 5 SDK → 运行核心服务测试 → 安装 Inno Setup 6（如缺少）→ 执行 `installer\build.ps1` 完成自包含发布、签名、便携版 zip 与安装程序编译
- 构建产物：在 workflow 运行页面的 Artifacts 中下载 `ZipKeeper-windows`（包含 `ZipKeeper-win-x64.zip` 与 `ZipKeeper-Setup-1.1.4-x64.exe`）
- 发布 Release：推送 `v*` 标签时自动创建 GitHub Release 并附加上述 Windows 构建产物

## 自动化测试

### 1. 核心服务测试（无界面）

```powershell
dotnet run --project tests/ZipKeeperCoreTests/ZipKeeperCoreTests.csproj -c Debug
```

当前共 112 项检查，全部通过：

- ZIP / 7Z / TAR.GZ 创建与列表解析、中文及空格文件名、文件夹大小聚合与空目录；
- 全部解压、按选中文件/文件夹解压、压缩包测试；
- 添加文件/文件夹到子目录、重命名、删除；
- 非递归/递归/区分大小写搜索；
- ZIP AES 密码与 7Z 头加密（无密码/错密码分类与重试、正确密码解压）；
- 损坏压缩包报错、取消操作不留下半成品；
- 图片压缩（缩放至 600px、高质量重编码、体积减小）；
- **内置 FFmpeg 视频压缩**：生成测试视频、时长探测、压缩后体积减小且时长保持、进度到 100%；
- **内置 qpdf PDF 压缩**：无损压缩体积变小、强力方案可用、进度到 100%、输出为有效 PDF、加密 PDF 无密码抛出 `PdfPasswordException`、带密码压缩成功；
- **资源管理器集成（隔离的测试注册表根，不触碰真实 HKCU\Software\Classes）**：文件关联 ProgID、OpenWithProgids、默认应用 Capabilities、RegisteredApplications、右键菜单各动词命令、启用/取消清理、保留已有用户级扩展名默认值、命令行解析（含多选 `--compress`、`--test-archive`、`--archive-info`）；
- 内置示例压缩包 `samples\demo.zip` 的只读校验（解析根目录与解压大小）。

### 2. 界面烟雾测试（UIAutomation，需要可交互桌面）

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui_smoke.ps1
# 指定可执行文件（例如验证发布版）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui_smoke.ps1 -Exe "$PWD\dist\ZipKeeper\ZipKeeper.exe"
```

当前共 65 项界面检查，全部通过（Debug 版与发布版分别运行；发布版在**清空 PATH（仅保留 Windows 系统目录）**的环境下运行，证明不依赖本机安装工具）：

- 启动加载压缩包、标题/地址栏/状态栏/详情栏；
- 进入文件夹、历史后退/前进、返回上层；
- 即时搜索、清空恢复、开启“高级 → 包含子文件夹”后整包搜索到 `Config/settings.json`；
- 详细信息 ↔ 大图标视图切换并恢复；
- 侧栏折叠与恢复；
- 解压选中项到指定目录并落盘（未选中项不落盘）；
- `F2` 重命名 + `Delete` 删除确认与执行；
- “添加文件到压缩包”原生文件选择框流程并刷新列表；
- 工具箱 → “测试压缩包”完整性测试结果弹窗；
- 设置（含文件关联开关、右键菜单开关与默认应用设置按钮）、关于（含 Esc 关闭）、反馈；
- 图片压缩对话框；
- **视频压缩对话框端到端**：用内置 FFmpeg 生成测试视频 → 在界面点击“开始压缩” → 输出文件存在且小于源文件；
- **PDF 压缩对话框端到端**：生成测试 PDF → 在界面点击“开始压缩” → 输出文件存在且小于源文件；
- 最大化适配任务栏工作区与还原；
- 新建压缩包（原生文件选择框 + 输入文件名）→ 自动打开新包并确认内容。

> 界面测试会在 `_uitest\` 与 `%APPDATA%\ZipKeeper\settings.json` 写入临时数据，测试结束会关闭测试实例。

## 目录结构

```text
.github\workflows\windows-build.yml  GitHub Actions：Windows 构建 / 测试 / 安装程序 / Release
ZipKeeper.sln
src\ZipKeeper.ShellExtension\  Windows 11 现代右键菜单原生扩展（IExplorerCommand DLL、AppxManifest 模板、稀疏 MSIX 构建脚本）
src\ZipKeeper\
  MainWindow.xaml(.cs)        主窗口：标题栏、工具栏、导航、侧栏、列表、详情、状态栏及全部交互
  App.xaml(.cs)               应用入口、全局资源、未处理异常兜底
  Resources\Theme.xaml        调色板、按钮/输入框/下拉框/菜单/滚动条/进度条/滑块等 Fluent 风格样式
  Models\                     ArchiveEntry、ArchiveListing、BrowserItem、FolderNode 等模型
  Services\                   SevenZipService、ArchiveBrowserService、ImageCompressor、MediaToolsService、AppSettings、ShellIntegrationService
  Dialogs\                    解压、新建压缩包、工具箱、图片/视频/PDF 压缩、设置、反馈、关于、消息与输入弹窗
  Helpers\                    格式化、路径工具、转换器、Esc 行为、可观察对象基类、StartupArguments 命令行解析
  Assets\                     应用图标（ICO/PNG）与生成的位图图标
  Tools\7z\                   内置 7-Zip 25.01 引擎（7z.exe、7z.dll、License.txt）
  Tools\ffmpeg\               内置 FFmpeg 静态构建（ffmpeg.exe、LICENSE.txt）
  Tools\qpdf\                 内置 qpdf 12.4.3 及运行库（qpdf.exe、qpdf30.dll、VC 运行库 DLL、LICENSE.txt）
tests\ZipKeeperCoreTests\     核心服务自动化测试（控制台，无第三方测试框架依赖）
assets\zip-keeper-new.png   应用图标源图（1254x1254）
assets\zip-keeper.png       上一版应用图标源图（备用）
tools\generate_assets.py      图标生成脚本（应用图标默认取自 assets\zip-keeper-new.png，可传入其他源图路径）
tools\ui_smoke.ps1            界面自动化烟雾测试（UIAutomation）
tools\capture_window.ps1      截图辅助脚本
samples\demo.zip              用于演示和界面测试的示例压缩包
docs\screenshots\             README 使用的界面截图
installer\ZipKeeper.iss       Inno Setup 安装程序脚本
installer\build.ps1           一键发布、签名、打包并编译安装程序
installer\trust-dev-cert.ps1  当前用户信任/移除开发证书
installer\certs\             默认自签名开发证书（PFX 与 CER）
dist\ZipKeeper\               发布好的自包含 Windows x64 程序（含全部引擎）
dist\ZipKeeper-win-x64.zip    同一份发布目录的压缩包
dist\ZipKeeper-Setup-1.1.4-x64.exe  Inno Setup 生成的 Windows 安装程序
```

## 实现说明与已知限制

- **压缩引擎**：`SevenZipService` 通过 `ArgumentList` 调用内置 `7z.exe`（避免命令行转义问题），统一使用 `-slt -sccUTF-8` 解析 UTF-8 列表，`-bsp1` 解析百分比进度；仅在提供密码时传入 `-p<密码>`，未提供时立即关闭标准输入，避免 7-Zip 交互式询问导致挂起；取消时结束进程树并清理临时文件。
- **TAR.GZ**：`7z` 将 `.tar.gz` 视为单层 GZIP 流。本程序在列表/解压/测试时先解出临时 `.tar` 再处理内部条目；创建时先生成临时 TAR 再 GZIP 包装，失败或被取消时不会留下半成品。`TAR.GZ` 不支持原位添加/删除/重命名（程序会提示“请解压后重新创建”）。
- **ZIP AES 密码字符**：当前 7-Zip CLI 对 ZIP AES 仅接受 ASCII 密码；输入中文等 Unicode 密码时，程序会阻止并提示改用 7Z 格式（7Z 支持 Unicode 密码）。
- **RAR / ISO / CAB / WIM 等**：沿用内置 7-Zip 引擎的读取/解压能力，不支持写入或修复；分卷包未专门支持。
- **ZIP 列表与打开密码**：部分 ZIP 仅加密文件内容而不加密目录；打开时可直接列出条目并显示“加密”标记，解压或双击打开时再提示输入密码。
- **图片压缩**：PNG 为无损格式，“图片质量”主要作用于 JPG；PNG 的体积下降来自限制最大边宽。输出不保留 EXIF 元数据；若重编码后体积反而增大且未缩放，会保留原始字节拷贝。
- **视频压缩**：使用内置 FFmpeg 4.1 静态构建（libx264 + AAC）。`GetVideoDurationAsync` 通过 FFmpeg 自身输出解析时长，不依赖 `ffprobe`；压缩时使用 `-progress pipe:1` 汇报进度，取消会终止进程树并清理 `.part.mp4`。支持常见输入格式（取决于内置 FFmpeg 的解码器集合），输出固定为 MP4（H.264 + AAC）。
- **PDF 压缩**：
  - 三种方案：**无损压缩**（`--compress-streams=y --decode-level=generalized --recompress-flate --compression-level=9 --object-streams=generate`）、**平衡压缩**（追加 `--optimize-images --jpeg-quality=78`）、**强力压缩**（追加 `--optimize-images --oi-min-width=32 --oi-min-height=32 --jpeg-quality=55`）。
  - qpdf 的图片优化只会在能减小体积时把符合条件的图片改写为 JPEG；无损方案不改变图片内容。
  - 加密 PDF 需要密码：若未提供或错误，服务抛出 `PdfPasswordException`，对话框在“PDF 打开密码”下方给出提示并聚焦输入框；输出保持原加密属性（不自动解密）。
  - 若压缩后体积未减小，服务会保留原文件字节，避免“越压越大”，对话框会给出说明并建议尝试平衡/强力方案。
  - 典型效果（1600×1200 图像测试 PDF）：原 363 KB → 无损 362 KB → 平衡 192 KB → 强力 115 KB；文字型 PDF 也有稳定缩减。
- **字体与渲染**：界面使用 Windows 自带的 `Microsoft YaHei UI` / `Segoe UI`；未打包额外字体文件。
- **广告位**：无任何广告、赞助位或跳转链接。
- **窗口与 DPI**：清单声明 PerMonitorV2；启动时按工作区限制初始大小；拦截 `WM_GETMINMAXINFO` 使最大化严格适配任务栏工作区（已由界面测试断言）。
- **文件关联与右键菜单**：经典菜单全部写入 `HKCU\Software`（`Software\Classes\ZipKeeper.Archive`、`Software\Classes\.<ext>\OpenWithProgids`、`Software\Classes\.<ext>\shell\ZipKeeper*`、`Software\Classes\*\shell\ZipKeeperCompress`、`Software\Classes\Directory\shell\ZipKeeperCompress`、`Software\Classes\Directory\Background\shell\ZipKeeperNew`、`Software\RegisteredApplications`、`Software\ZipKeeper\Capabilities`），无需管理员权限。禁用或卸载时仅清理 ZipKeeper 自己的键值，不覆盖已有的用户级扩展名默认值；安装程序通过 `--register-associations` / `--register-context-menu` 与 `--unregister-shell` 调用同一套实现。Windows 10/11 的默认程序（UserChoice）受系统保护，程序会尝试补齐用户级 `.ext` 默认值并登记到系统“默认应用”能力列表，最终默认项可能仍需用户在系统设置中确认。快捷解压（右键菜单/应用内）使用覆盖模式且不弹确认；需要选择覆盖策略时请使用“解压到...”。所有经典关联/右键动词均为单选触发（`MultiSelectModel=Single`）。
- **Windows 11 现代右键菜单**：采用与 Bandizip 相同的架构——`src\ZipKeeper.ShellExtension\ZipKeeper.ShellExtension.cpp` 编译为原生 x64 COM DLL（静态 CRT，导出 `DllGetClassObject` / `DllCanUnloadNow` 等），实现 `IExplorerCommand` 与 `IEnumExplorerCommand`；`AppxManifest.template.xml` 声明 `windows.fileExplorerContextMenus`（`*`、`Directory`、`Directory\Background`）与 `com:SurrogateServer` 两个 COM 类，并通过 `AllowExternalContent` 稀疏包指向外部目录。注册时程序先将扩展 DLL / MSIX / Manifest / 徽标复制到当前用户可写的 `%LOCALAPPDATA%\ZipKeeper\ShellExtension`，并在 `ZipKeeper.home`（UTF-8）中记录当前 `ZipKeeper.exe` 的完整路径；COM DLL 优先读取该文件定位并启动真实程序，因此程序位于 `C:\Program Files\ZipKeeper` 等只读目录时也无需管理员权限即可完成宽松注册（解决了 0x80070005“创建程序包元数据目录失败”问题）。注册时先尝试签名 MSIX（`Add-AppxPackage -Path ... -ExternalLocation ...`），若本机未信任证书则回退为宽松清单注册（`Add-AppxPackage -Register AppxManifest.xml -ExternalLocation ...`，需要已开启 Windows“开发者模式”或已用 `installer\trust-dev-cert.ps1 -Machine` 将开发证书导入本机受信任存储）；两者都不可用时经典菜单仍保持可用并在设置界面提示原因。停用/卸载时移除包并尽力清理 `%LOCALAPPDATA%\ZipKeeper\ShellExtension`。`Directory\Background` 的 `IShellItemArray` 在 `GetState`/`GetTitle` 阶段为空、在 `Invoke` 阶段才携带当前文件夹路径，扩展已按此行为处理；压缩包二级菜单根据 `IShellItemArray` 中选中项动态生成（多选时提供压缩菜单）。
- **默认启动**：无参数启动时，如果设置中开启“恢复上次打开的压缩包”且上次退出时正处于某压缩包内，则重新打开它（若带密码无法静默恢复则回退到文件夹浏览）；否则进入“下载”文件夹（不存在则回退桌面/文档）。带 `--extract-here` / `--extract-folder` / `--extract-to` / `--compress` / `--new-archive` 启动时先执行对应操作；无界面注册参数（`--register-*` / `--unregister-*`）不创建窗口，直接以退出码 0/1 结束。
