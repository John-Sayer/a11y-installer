# a11y-installer：读屏友好的 Windows 安装向导模板

一个可以放进任意 Windows 程序目录的单文件安装向导。它按用户安装、不需要管理员权限，
每一页都会把焦点放在说明文字上，让读屏软件先读出这一页要做什么。

产品名、版本、发布者、安装目录、快捷方式、注册表项、下载/更新地址、诊断项和界面文案，
全部放在一份 JSON 配置里。仓库本身不含任何游戏或应用本体。

## 它解决什么问题

很多 Windows 安装器对读屏不友好：焦点乱跳、进度不朗读、按钮是自绘的、错误提示一闪而过。
这个模板只使用标准 WinForms 控件，并刻意做了这些事：

- **每页先读说明**：进入一页时，焦点落在只读说明框上，读屏会读出本页内容；说明框的
  `AccessibleName` 带有“第几步，共几步”。
- **全键盘可用**：回车是下一步/安装/完成，Esc 是取消，Alt 加带下划线的字母可以直接按。
- **进度可听**：进度条配合状态文字，每 10% 更新一次，避免读屏连续播报。
- **错误说清楚**：安装位置、磁盘空间、程序占用、启动失败都有具体提示；启动失败会给出
  退出码，并可以打开诊断工具。
- **按用户安装**：默认装到 `%LOCALAPPDATA%\Programs\...`，不弹 UAC，不写 HKLM。
- **单文件分发**：安装程序是一个 exe，程序本体压缩在末尾；目标机不需要另装安装引擎。
- **可升级、可卸载**：登记到 Windows“应用和功能”，覆盖安装时装回原位置；卸载时先复制
  自己到临时目录，再删除整个安装目录。
- **防止误删**：安装目录里写标记文件，卸载程序只删除带匹配产品标记的目录。

## 工作方式

```
[A11ySetup.exe][payload.zip][8 字节偏移][A11YSET1]
```

- 安装程序末尾拼接 zip，最后 16 字节是压缩包起点偏移（小端 int64）和 8 字节标记 `A11YSET1`。
- zip 里的 `setup-info.txt` 记录 `product=` 和 `version=`；安装时校验产品 ID，防止把 A 产品
  的包拼到 B 产品的安装程序上。
- 安装时把 zip 解压到用户选择的位置，并写出：卸载程序、`.a11y-installer.json` 标记、
  `.a11y-installer.config.json` 配置副本、快捷方式、注册表项。
- 卸载程序是同一个 exe 去掉末尾 zip 后的副本；它优先读取安装目录里的配置副本，因此
  安装时用 `/CONFIG=` 指定的配置也能正确卸载。

## 目录结构

```
Installer/                         C# 源码（.NET Framework 4.8 / WinForms）
  A11ySetup.csproj
  app.manifest
  Config.cs                        配置模型、默认文案、占位符
  PathSafety.cs                    安装目录安全检查（向导和静默安装共用）
  Program.cs                       入口、自解压、安装、卸载、快捷方式
  WizardForm.cs                    五页向导界面
build_installer.py                 编译、压缩、拼接、SHA256
installer.config.example.json      配置示例（占位符）
examples/
  diagnostics.cmd                  通用诊断入口示例
  diagnostics.ps1                  诊断脚本示例（UTF-8 BOM）
tools/check_repo.py                提交前检查：密钥、本机路径、二进制、禁用词
LICENSE                            Apache License 2.0
NOTICE                             第三方与许可说明
```

本地真实配置可以放在仓库根目录或 `Installer/` 目录，两个位置都被 `.gitignore` 排除，不要提交。
运行时也可以把它放在 exe 同目录，或用 `/CONFIG=` 指定。

## 快速开始

### 1. 准备配置

```powershell
Copy-Item installer.config.example.json installer.config.json
```

把 `product.id`、`product.name`、`publisher`、`appExe`、安装目录、快捷方式等改成自己的。
`product.id` 一旦发布就不要改：注册表键、默认目录和安装包校验都靠它。

### 2. 准备 payload

payload 就是安装后要出现在安装目录里的内容，目录结构由你决定，只要和配置对得上：

```
D:\build\payload\
  app\YourApp.exe
  help\readme.txt
  help\diagnostics.cmd
  CustomData\readme.txt
```

- `product.appExe` 写相对路径，例如 `app\YourApp.exe`。
- `help\diagnostics.cmd` 对应 `diagnostics.command`；可以从 `examples\` 复制两个诊断文件。
- `uninstall.preserveFolders` 里列出的目录，卸载时如果有用户文件就保留，例如 `CustomData`。

### 3. 构建

```powershell
python build_installer.py `
  --payload D:\build\payload `
  --config installer.config.json `
  --out dist
```

输出：

```
dist\Your Product_1.0.0_setup.exe
dist\Your Product_1.0.0_setup.exe.sha256
```

只编译安装程序：

```powershell
dotnet build Installer\A11ySetup.csproj -c Release
```

构建需要 .NET SDK 和 .NET Framework 4.8 目标包/参考程序集。目标机不需要装 .NET：
Windows 10 2004 及以上和 Windows 11 通常自带 .NET Framework 4.8。

### 4. 测试

```powershell
$setup = "dist\Your Product_1.0.0_setup.exe"
$dir = "$env:TEMP\a11y-install-test"

# 静默安装：不建快捷方式
Start-Process $setup -ArgumentList '/S', "/D=$dir", '/NOSHORTCUT' -Wait

# 检查文件、标记、注册表
Get-ChildItem $dir
Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\your-product'

# 静默卸载（父进程会立刻返回，子进程在临时目录里继续删）
Start-Process "$dir\Uninstall.exe" -ArgumentList '/S' -Wait
```

在 Git Bash 里不要把 `/S` 直接传给 exe：Git Bash 会把 `/S` 改写成路径。
请用 PowerShell 的 `Start-Process`，或进入 cmd 再运行。

## 构建环境

- Windows 10 2004 及以上，或 Windows 11。
- .NET SDK 6 或更高（`dotnet build`）。
- .NET Framework 4.8 开发包/目标包（Visual Studio 2019+ 安装“ .NET Framework 4.8 开发工具”
  即可）；或者为目标项目提供 `Microsoft.NETFramework.ReferenceAssemblies.net48` 参考程序集。
- Python 3.8 或更高（只用标准库）。
- 不需要 WiX、NSIS、Inno Setup 或任何第三方安装引擎。

构建排错：

- 报找不到 `v4.8` 参考程序集：安装 .NET Framework 4.8 Developer Pack，或把
  `Microsoft.NETFramework.ReferenceAssemblies.net48` 的 `build` 目录传给
  `A11Y_SETUP_MSBUILD_PROPERTIES=TargetFrameworkRootPath=...`（多个属性用分号分隔）。
- 报 NuGet 还原慢/失败：这是构建机网络问题，不是安装器问题。可以配置自己的 NuGet 源。
- `dotnet` 不在 PATH：安装 .NET SDK，或用 `--setup-exe` 指定已经编译好的
  `A11ySetup.exe`，只做打包。`--setup-exe` 不会重新嵌入配置；这个 exe 必须已经用同一份
  配置构建过（编译时传 `-p:InstallerConfigFile=...`），否则安装时会产品 ID 不匹配。

## 配置参考

### `product`

| 字段 | 说明 |
| --- | --- |
| `id` | 稳定的 ASCII 标识，用于默认注册表键、默认目录和安装包产品校验。发布后不要改。 |
| `name` | 界面和快捷方式里的产品名。 |
| `displayName` | “应用和功能”里的显示名；留空时用 `name`。 |
| `version` | 配置版本；安装包里的 `setup-info.txt` 优先。 |
| `publisher` | 发布者，写入注册表 `Publisher`。 |
| `appExe` | 主程序相对路径，例如 `app\YourApp.exe`。 |
| `processNames` | 安装/卸载前要检查的进程名（不带 `.exe`）；留空时从 `appExe` 推导。 |
| `uninstallerName` | 卸载程序文件名，默认 `Uninstall.exe`；建议用 ASCII。 |
| `defaultInstallDir` | 默认安装目录，支持 `%LOCALAPPDATA%` 等环境变量。 |
| `userDataDir` | 用户设置/日志目录，只用于提示和 `{UserDataDir}` 占位符；卸载不删除。 |
| `registryKey` | HKCU 下的注册表键，默认 `Software\Microsoft\Windows\CurrentVersion\Uninstall\<id>`。只支持 HKCU。 |
| `startMenuFolder` | 开始菜单里的文件夹名（`%APPDATA%\Microsoft\Windows\Start Menu\Programs\...`）。 |
| `uninstallShortcutName` | 开始菜单卸载快捷方式的名字；留空则不创建。 |

### `install`

| 字段 | 说明 |
| --- | --- |
| `createStartMenuByDefault` | 向导里“开始菜单”复选框默认是否勾选。 |
| `createDesktopByDefault` | 向导里“桌面快捷方式”复选框默认是否勾选。 |
| `replaceDirectories` | 覆盖安装前删除的顶层目录，默认 `["app", "help"]`。只接受简单相对路径。 |
| `browseSubfolder` | 浏览选择一个非空目录时，自动在其下创建的子目录名。 |
| `launch.enabled` | 完成后是否显示“启动程序”复选框。 |
| `launch.arguments` | 启动参数；支持配置占位符。 |
| `launch.waitSeconds` | 启动后观察几秒；0 表示不观察。 |

### `uninstall`

`preserveFolders` 是数组，每项：

| 字段 | 说明 |
| --- | --- |
| `enabled` | 是否启用。 |
| `name` | 安装目录下的顶层文件夹名。 |
| `noteFile` | 安装包自带的说明文件名；文件夹里只有这个文件时，卸载仍会删除整个文件夹。 |

### `shortcuts`

`startMenu` 是数组，`desktop` 是单个对象。每项支持：

| 字段 | 说明 |
| --- | --- |
| `enabled` | 是否创建。 |
| `name` | 快捷方式名，支持占位符。 |
| `target` | `app`、`file`、`folder`、`url`、`uninstaller` 之一。 |
| `path` | `file`/`folder`/`url` 的目标；`file` 不存在时跳过，`folder` 不存在时创建。 |
| `arguments` | 启动参数。 |
| `description` | 快捷方式说明，读屏可以读出。 |

`url` 会生成 `.url` 文件（Windows 的网址快捷方式）；`.lnk` 指向网址会得到空目标。

### `diagnostics`

| 字段 | 说明 |
| --- | --- |
| `command` | 相对安装目录的诊断命令，例如 `help\diagnostics.cmd`；留空则不提示。 |
| `reportFileName` | 报告文件名，只用于提示文案；脚本自己决定写到哪里。 |
| `shortcutName` | 找不到匹配快捷方式时，提示文案里使用的名字。 |
| `supportUrl` | 报告发给谁/到哪里求助；会覆盖 `links.support` 用于提示。 |

`examples\diagnostics.cmd` 和 `diagnostics.ps1` 是一个可用的起点：复制到
`payload\help\`，按需修改报告内容。`.ps1` 必须保存为 UTF-8 BOM，否则 Windows PowerShell
会把中文当成 ANSI 读取。示例不针对任何具体厂商：`diagnostics.ps1` 顶部的
`$ScreenReaderProcesses` 默认是空列表，按需填入进程名（不含 `.exe`）后才会扫描；
留空时报告里只写一行说明。

### `links`

`homepage`、`download`、`update`、`support` 只做登记和提示，不会自动联网：

- `homepage` → 注册表 `URLInfoAbout`
- `update` → 注册表 `URLUpdateInfo`
- `support` → 注册表 `HelpLink`
- 也可以在快捷方式里用 `target: "url"` 指向它们。

### `ui`

| 字段 | 说明 |
| --- | --- |
| `fontFamily` | 界面字体，默认 `Microsoft YaHei UI`；英文项目可改 `Segoe UI`。 |
| `fontSize` | 字号，6–24，默认 10。 |

窗口大小固定为 640×420，说明框带垂直滚动条；没有做自适应布局。

### `build`

| 字段 | 说明 |
| --- | --- |
| `outputNamePattern` | 输出文件名模板，可用 `{name}`、`{id}`、`{version}`；默认 `{name}_{version}_setup.exe`。 |

### `strings`

覆盖任意界面文案。键名和默认值见 `Installer/Config.cs` 里的 `DefaultStrings`。常用分组：

- `Page.1.Title` … `Page.5.Title`、`Page.Welcome`、`Page.Location.New`、`Page.Location.Existing`、
  `Page.Shortcuts`、`Page.Installing`、`Page.Finished`
- `Button.*`、`Check.*`、`Label.*`、`Accessible.*`、`Status.*`
- `Error.*`、`Uninstall.*`
- `Text.*`：由程序计算后再嵌入文案的句子（快捷方式列表、诊断提示、卸载提示等）

一个值里可以放 `\r\n` 表示换行。示例配置只覆盖了 `Page.Welcome`，其余用内置中文。

## 占位符

所有 `strings` 值和快捷方式名称/说明/路径都会替换这些占位符：

| 占位符 | 含义 |
| --- | --- |
| `{ProductId}` / `{ProductName}` / `{DisplayName}` / `{Publisher}` | 产品信息 |
| `{Version}` / `{VersionText}` | 版本；`VersionText` 带前导空格 |
| `{DefaultDir}` / `{UserDataDir}` / `{InstallDir}` | 默认安装目录、用户数据目录、当前安装目录 |
| `{StartMenuFolder}` / `{DesktopShortcutName}` / `{UninstallShortcut}` | 快捷方式相关 |
| `{ShortcutList}` | 开始菜单快捷方式名列表，用 `Text.ListSeparator` 连接 |
| `{ShortcutSentence}` / `{FinishShortcutSentence}` | 安装前/安装后的快捷方式说明 |
| `{DiagnosticsHint}` / `{DiagnosticsShortcutName}` / `{ReportFileName}` | 诊断提示 |
| `{SupportHint}` / `{SupportUrl}` / `{Homepage}` / `{DownloadUrl}` / `{UpdateUrl}` | 帮助与链接 |
| `{UninstallHint}` | 卸载方式说明 |
| `{ExistingDir}` / `{ExistingVersion}` | 检测到的旧安装 |
| `{Page}` / `{Total}` / `{PageTitle}` | 向导页码 |
| `{Percent}` / `{TotalMb}` / `{FreeMb}` / `{FreeText}` / `{NeededMb}` / `{DriveName}` | 进度和磁盘提示 |
| `{Message}` / `{Code}` / `{CodeHex}` / `{PayloadProduct}` | 错误详情 |
| `{PreserveConfirm}` / `{PreserveList}` / `{PreserveNote}` | 卸载保留项 |

未知占位符会原样留下，方便发现配置里的拼写错误。

## 安装包格式

最后 16 字节：

```
偏移 0..7   int64 little-endian：zip 在文件中的起始偏移
偏移 8..15  ASCII "A11YSET1"
```

zip 长度 = 文件总长 − 16 − 偏移。zip 根目录的 `setup-info.txt`：

```
product=your-product
version=1.0.0
```

`build_installer.py` 会生成这个文件；手工打包时也要写，否则安装器无法校验产品 ID
（产品 ID 为空时跳过校验）。

## 安装与卸载流程

1. 读取配置（`/CONFIG=` > exe 同目录 `.a11y-installer.config.json` / `installer.config.json`
   > 内嵌配置 > 内置默认值）。
2. 打开 exe 末尾的 zip；校验 `product` 与配置的 `product.id`。
3. 检查 `processNames` 里的程序是否正在安装目录里运行。
4. 创建安装目录，先写标记文件；删除 `replaceDirectories` 里的旧目录。
5. 解压 payload，写出卸载程序、配置副本、标记。
6. 按需创建开始菜单/桌面快捷方式；写入 HKCU 卸载登记项。
7. 完成页可以启动程序并观察 `waitSeconds`；提前退出会显示退出码并打开诊断工具。

卸载：

1. 读取安装目录里的配置副本（如果有），校验 `.a11y-installer.json` 的产品 ID。
2. 确认后，如果卸载程序自己在安装目录里，先复制到临时目录，再从临时副本继续。
3. 等待程序退出；删除安装目录；`preserveFolders` 里有用户内容的文件夹保留。
4. 删除开始菜单文件夹、桌面 `.lnk`/`.url`、HKCU 注册表项。
5. 临时副本自己删除。

## 命令行

安装程序：

| 参数 | 说明 |
| --- | --- |
| `/S` | 静默安装。 |
| `/D=目录` | 指定安装目录；不写时优先用注册表里的旧位置，否则用默认目录。 |
| `/NOSHORTCUT` | 不创建开始菜单和桌面快捷方式。 |
| `/CONFIG=文件` | 使用外部配置（开发/测试用）；安装时会把配置副本写进安装目录。 |
| `/uninstall` | 以卸载模式运行（即使 exe 带 payload）。 |

卸载程序：

| 参数 | 说明 |
| --- | --- |
| `/S` | 静默卸载。 |
| `/D=目录` | 指定要卸载的安装目录；默认是卸载程序所在目录。 |
| `/confirmed` | 跳过确认框（内部使用）。 |
| `/tempcopy` | 标记自己是临时副本，结束后自删（内部使用）。 |

静默卸载的父进程会立刻返回：它必须马上退出，才能释放安装目录里的 `Uninstall.exe`。
要等卸载真正完成，请轮询安装目录是否消失，或看注册表项是否删除。

## 无障碍设计说明

- 只用标准 `Button`、`TextBox`、`CheckBox`、`ProgressBar`、`Label`，不用自绘控件。
- 每页的说明框是只读多行 `TextBox`，`AccessibleRole=StaticText`，进入页面时 `Focus()` 并
  `Select(0,0)`；读屏会从本页开头读。
- 说明框里按回车也会进入下一步（只读多行文本框默认会吞掉回车）。
- 状态文字每 10% 更新，完成阶段（≥90%）每步更新，避免读屏连续播报。
- 启动失败时给出退出码和十六进制值；如果配置了诊断命令，会尝试打开它。
- 高对比度/系统颜色：说明框使用 `SystemColors.Control`，按钮和复选框使用系统默认绘制。
- 字体和字号可配置；窗口固定大小，长文案用滚动条兜底。

## 已知限制

- **没有用真实读屏软件逐页走查**。不同读屏软件、不同 Windows 版本的朗读顺序可能不同。
  正式发布前请用 NVDA、讲述人等你关心的读屏软件实际走一遍。
- 默认界面是简体中文。英文或其他语言需要覆盖 `strings`；仓库没有提供完整翻译。
- 没有代码签名。未签名的安装包会触发 SmartScreen/UAC 之外的警告；正式分发请自己签名。
- 没有自动更新、差分更新、回滚；`download`/`update` 只是地址登记和快捷方式。
- 只支持按用户安装（HKCU），不支持管理员安装、系统级安装、MSI、服务、文件关联。
- 长路径：清单声明了 `longPathAware`，但系统还需启用长路径；向导用 250 字符做保守检查。
- 卸载依赖安装目录里的 `.a11y-installer.json` 标记；标记被删除后，卸载程序会拒绝删除，
  需要先重新安装一次再卸载。
- `.url` 快捷方式不保存描述；`.lnk` 的描述可以被读屏读出。
- 启动观察是启发式：某些启动器会先退出再由子进程接管，8 秒内退出会被误报为失败；
  可以设 `launch.waitSeconds` 为 0 关闭观察。
- 固定 640×420 布局；超大字体、超长翻译或高 DPI 下可能需要滚动。
- ZipArchive 解压不保留 ACL、备用数据流、符号链接和文件时间戳。
- 部分文件删除失败时，卸载会移除注册表项并提示手动删除；不会自动重试到成功。
- 没有验证 32 位 Windows、Windows 10 早期版本、ARM64。

## 安全说明

- 配置是受信任的输入：安装程序会按配置删除安装目录下的顶层目录、开始菜单文件夹和 HKCU
  注册表项。不要运行来源不明的安装包或配置。
- 安装器只写 HKCU 和用户选择的目录，不需要管理员权限。
- 拒绝把磁盘根目录、Windows/Program Files/ProgramData、用户目录本身、桌面、文档、
  AppData 根目录或临时目录当成安装目录；目标目录必须是空目录或本产品的旧安装目录。
- 安装目录应当是专用的：卸载会删除整个目录（`preserveFolders` 里保留的除外）。不要把
  安装目录选在一个以后还会放别的文件的文件夹里。
- 解压时校验 zip 条目路径，拒绝 `..` 跳出安装目录。
- 卸载器只删除带匹配产品标记的目录；标记不存在时拒绝删除。
- 安装器不联网、不上传、不收集遥测；诊断脚本也只读取本机信息并写桌面文件。
- 构建脚本只调用 `dotnet build` 和 Python 标准库；没有第三方 Python 包。

## 验证状态

- .NET Framework 4.8 编译：0 警告、0 错误（.NET SDK 10 + 4.8 参考程序集）。
- 示例 payload 静默安装：文件、标记、配置副本、HKCU 登记项正确。
- 开始菜单 5 个 `.lnk` + 1 个 `.url`、桌面 `.lnk`、日志文件夹创建正确。
- 静默卸载：安装目录、开始菜单、桌面、注册表清理正确；`preserveFolders` 保留正确；
  临时卸载副本自删。
- 错误配置、缺失配置、产品 ID 不匹配：退出码 1，未写入目标目录。
- 非安装目录卸载：拒绝删除，保留原文件。
- 向导能启动并显示窗口标题；没有做读屏实测，也没有逐页点击。

## 发布前检查

- 提交前运行：

  ```powershell
  python tools\check_repo.py
  ```

  它会检查密钥、本机路径、二进制/发布产物和日志。本机私有关键词可以放在
  `tools/terms.local.txt`（已被忽略，不提交）。
- 不要提交 `installer.config.json`、payload、`dist/`、`bin/`、`obj/` 或任何 exe/zip。
- 修改 `Payload.MagicText`（C#）时，必须同时修改 `build_installer.py` 的 `MAGIC`。
- 新增第三方组件时更新 `NOTICE`，并确认许可证兼容 Apache-2.0。

## 许可

Apache License 2.0，见 `LICENSE`。第三方与运行环境说明见 `NOTICE`。
