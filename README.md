# HostsManage

一个面向 Windows 本地开发环境的 **hosts 与 Nginx 站点管理工具**。使用 WPF + .NET 8 构建，集中处理域名映射、DNS 刷新、本地站点配置、HTTPS 证书和 Nginx 生命周期操作。

> 修改 hosts、写入 Nginx 安装目录或启动/停止 Nginx 需要管理员权限。应用默认以普通权限启动，可浏览配置；执行受保护操作时会提示提权，也可以右键“以管理员身份运行”。

![总览](docs/screenshots/dashboard.png)

## 功能特性

### Hosts 管理

- 解析现有 Windows hosts 文件，保留文件头、注释、空行和原始换行符。
- 新增、编辑、删除、启用/停用单条映射，支持批量启用/停用。
- 支持 IPv4、IPv6；支持一行多个域名。
- 保存前自动备份到 `%LOCALAPPDATA%\HostsManage\backups\hosts`。
- 写入前比对文件哈希，检测 hosts 是否被其他程序修改，避免覆盖外部改动。
- 写入采用同目录临时文件 + 原子替换，保留编码（UTF-8/BOM/UTF-16/ANSI）和换行风格。
- 保存后自动执行 `ipconfig /flushdns` 并调用 `DnsFlushResolverCache`。
- 自动检测重复域名、同一域名多 IP 等冲突，并在列表中提示。
- 提供 hosts 备份管理：查看备份、恢复备份（恢复前再次备份当前文件）、打开备份目录。

### Nginx 本地站点

- 支持静态站点和反向代理两种类型。
- 站点定义持久化到独立 JSON，不覆盖用户现有的 nginx 配置。
- 首次初始化时，只在 `nginx.conf` 的 `http { ... }` 块内追加一条受管 include：
  ```nginx
  include "D:/nginx/conf/hostsmanage.d/*.conf";
  ```
  修改 nginx.conf 前会备份，并通过 `nginx -t` 验证；验证失败自动回滚。
- 站点配置生成到 `conf/hostsmanage.d/hm-{id}.conf`。
- 启用、暂停、停用：
  - **启用**：写入完整 server 配置并重载。
  - **暂停**：保留配置文件，但注释掉整个 server 块；随时恢复。
  - **停用**：从受管目录移除配置文件，站点定义保留。
- 支持暂停/开启“保存后自动重载”，手动执行配置测试、重载、启动、停止。
- 自动识别 `conf/hostsmanage.d` 中不是 HostsManage 生成的外部 `.conf` 文件，展示域名、端口、类型、SSL、根目录/代理目标和日志路径。
- 外部配置支持只读预览和“原样登记”：登记只写入 HostsManage 元数据，不修改、不移动、不重写原 `.conf` 文件，因此自定义 location、缓存、http2 等指令全部保留。登记后的站点为只读模式，可预览、打开原文件，或随时取消登记。
- 站点可自定义访问日志文件、错误日志文件和错误日志级别；留空则使用 Nginx `logs` 目录下的默认文件，也可以关闭访问日志。
- 可预览生成的 nginx 配置，打开站点目录、配置目录和生成文件。
- 保存/启用/暂停/停用后自动执行 `nginx -t`，通过后才重载；失败时回滚配置并保留操作详情。
- 站点域名冲突、目录不存在、端口越界、代理地址非法等问题会阻止保存。

### SSL / HTTPS

- 为站点开启 HTTPS，支持自定义 HTTP/HTTPS 端口和 HTTP → HTTPS 301 跳转。
- 选择已有 PEM/CRT 证书和 PEM/KEY 私钥，展示主题、颁发者、SAN、到期时间等信息。
- 校验证书与私钥、有效期和域名覆盖情况。
- 一键生成**本地开发用自签名证书**，自动写入证书/私钥文件并回填路径。
- 保存时检查证书是否可读取、是否过期、私钥是否匹配；最终由 `nginx -t` 再次验证。

### 其他实用能力

- 单例运行：重复双击或重复启动时，不会打开第二个窗口，而是激活已有主窗口。
- 受限环境目录回退：外部资源管理器被系统策略拒绝时，打开目录会切换为内置只读目录清单，仍可查看目录结构和文件名。
- 内置 Nginx 知识库：整合常用命令、常用配置、更多配置共 70+ 篇知识条目，支持全文搜索、分类筛选、代码/全文一键复制。
- Let's Encrypt 证书管理：win-acme 后端、DNS-01 TXT 验证，支持 Cloudflare、阿里云 DNS、腾讯云 DNSPod、华为云 DNS、GoDaddy；支持申请、续签、导出、部署到受管 Nginx 站点和 Windows 计划任务自动续签。
- DNS API 凭据使用 Windows DPAPI 加密保存；证书私钥保存在本机证书目录，界面只显示路径，不显示私钥内容。
- 端口转发：基于 Windows `netsh interface portproxy` 的 IPv4 TCP 规则，支持增删改查、启用/暂停、应用全部、导入系统规则、目标连通性测试、防火墙规则、命令复制和备注；界面附带本地开发、远程桌面、内网数据库、WSL/Docker 等常见场景。
- 运维笔记：多级文件夹、笔记新建/编辑/自动保存、搜索、置顶、复制、Markdown 导出、删除和文件夹重命名。
- 总览仪表盘：hosts 数量、Nginx 站点数量、HTTPS 数量、Nginx 运行状态、权限状态。
- 自定义数据目录：设置环境变量 `HOSTSMANAGE_DATA_DIR` 可切换应用数据位置，适合便携/绿色运行。
- 数据目录自动回退：如果 `%LOCALAPPDATA%\HostsManage` 不可写（受限用户、企业策略或沙箱环境），会依次尝试 `%APPDATA%\HostsManage`、程序目录 `data`、`%TEMP%\HostsManage`，不会因单个目录无权限导致启动失败。
- 有效管理员权限检测：同时检查 Administrators 组和令牌完整性级别。若账户属于管理员组但进程运行在 Low/Medium 完整性级别（受限令牌、沙箱或 UAC 过滤令牌），会显示“受限管理员”并引导提权，不会误报“管理员权限”。
- 自动检测常见 Nginx 安装目录。
- 全局异常捕获、操作日志、启动失败日志。
- UI 基于 HandyControl 主题，Fody 只织入模型层，ViewModel 使用 CommunityToolkit.Mvvm 源生成器。

![Hosts 管理](docs/screenshots/hosts.png)

![Nginx 站点](docs/screenshots/nginx.png)

![外部配置识别](docs/screenshots/external-configs.png)

![Nginx 日志设置](docs/screenshots/nginx-log-settings.png)

![Nginx 知识库](docs/screenshots/nginx-knowledge.png)

![SSL 证书管理](docs/screenshots/ssl-certificates.png)

![Let's Encrypt 申请](docs/screenshots/ssl-certificate-editor.png)

![端口转发](docs/screenshots/port-forwarding.png)

![端口转发规则编辑](docs/screenshots/port-forwarding-editor.png)

![运维笔记](docs/screenshots/ops-notes.png)

![hosts 编辑](docs/screenshots/hosts-editor.png)

![SSL 配置](docs/screenshots/ssl-config.png)

![设置](docs/screenshots/settings.png)

## 技术栈

| 组件 | 用途 |
| --- | --- |
| .NET 8.0 / WPF | 桌面应用运行时与 UI |
| CommunityToolkit.Mvvm | `ObservableObject`、`[ObservableProperty]`、`[RelayCommand]`、Messenger |
| PropertyChanged.Fody | 为 `HostsEntry`、`NginxSite` 等领域模型自动注入 `INotifyPropertyChanged` |
| HandyControl | 主题资源、ComboBox/CheckBox/RadioButton 等基础控件样式 |
| System.Text.Json | 应用设置、Nginx 站点清单持久化 |
| xUnit Assert | 核心逻辑断言（使用轻量控制台测试运行器） |

`FodyWeavers.xml` 与 `AssemblyInfo.cs` 中的 `FilterType` 将 Fody 限制在 `HostsManage.Models` 命名空间，避免和 MVVM Toolkit 的源生成属性重复通知。

## 运行环境

- Windows 10 / Windows 11
- Visual Studio 2022（17.8 或更高版本）
- .NET 8 SDK
- 如需 Nginx 功能：本机 Nginx Windows 版，目录中应包含：
  - `nginx.exe`
  - `conf\nginx.conf`

## 端口转发

端口转发页面使用 Windows 自带的 `netsh interface portproxy`，只支持 **IPv4 TCP**，规则应用需要管理员权限。

- 规则保存在应用数据目录 `port-forwardings.json`
- 启用/暂停：启用会写入系统 portproxy，暂停会移除系统规则但保留配置
- 应用全部：对系统中缺失的启用规则重新应用
- 导入系统规则：读取当前 `netsh` 规则并登记
- 测试目标：直接对目标地址/端口建立 TCP 连接
- 防火墙：为监听端口添加入站 TCP 规则
- 复制命令：复制等价的 netsh 命令

外网访问还需要路由器端口映射/云安全组和 Windows 防火墙放行；不要把 RDP、数据库等敏感端口直接暴露到公网。

## 运维笔记

- 多级文件夹：根文件夹、子文件夹、重命名、递归删除
- Markdown 编辑：源文编辑 + 实时格式化预览
- Markdown 格式工具栏：粗体、斜体、标题、行内代码、代码块、列表、引用、链接
- 预览支持：标题、粗体、斜体、列表、任务清单、引用、代码块、行内代码、链接、分隔线
- 笔记：新建、编辑、自动保存（20 秒）、手动保存、置顶、复制、Markdown 导出、删除
- 搜索：按标题和正文过滤，自动保留匹配笔记所在的文件夹
- 存储：
  - `ops-notes.json` 保存文件夹层级、标题、置顶等元数据
  - 每篇正文保存为 `notes\<笔记ID>.md`，可直接用外部 Markdown 工具打开
- 笔记为本地明文 Markdown；敏感信息请勿直接记录，或自行加密保存

## Let's Encrypt 证书管理

程序内置 win-acme 2.2.9.1（`tools\win-acme`）和 Cloudflare、阿里云、腾讯云 DNSPod、GoDaddy DNS 插件，通过 DNS-01 TXT 验证申请证书。华为云 DNS 使用随程序提供的 `scripts\huawei-dns.ps1` 脚本桥接。

使用条件：

- 域名必须是公网可解析域名，DNS 托管在所选服务商。
- 申请和续签需要管理员权限，`tools\win-acme` 目录必须可写。
- 泛域名只能使用 DNS-01。
- 首次务必使用 Staging 测试环境验证凭据和 TXT 传播，再申请正式证书。
- 自动续签通过 Windows 计划任务 `HostsManage SSL Auto Renew` 每天 03:15 执行 `HostsManage.exe --renew-certificates`。
- DNS API 凭据使用当前用户的 Windows DPAPI 加密保存；计划任务需要使用同一个 Windows 用户运行。

win-acme 的 PEM 文件会稳定保存到：

```text
<应用数据目录>\certs\letsencrypt\<证书ID>\
├── fullchain.pem
├── privkey.pem
├── cert.pem
└── chain.pem
```

受管 Nginx 站点可自动引用这些路径；原样保留的外部 `.conf` 不会被自动改写。

## 快速开始

1. 使用 Visual Studio 2022 打开 `HostsManage.sln`。
2. 还原 NuGet 包。
3. 将 `HostsManage` 设为启动项目，按 `F5`。
4. 首次使用 Nginx 功能：
   1. 进入“设置”；
   2. 点击“自动检测”或选择 Nginx 根目录；
   3. 点击“保存设置”；
   4. 点击“初始化集成”；
   5. 回到“Nginx 站点”新增站点。
5. Nginx 配置路径和站点文件可通过页面上的“配置”“目录”按钮直接打开。

也可以在命令行构建：

```powershell
dotnet restore HostsManage.sln
dotnet build HostsManage.sln -c Release
```

运行核心逻辑冒烟测试：

```powershell
dotnet run --project tests/HostsManage.Tests/HostsManage.Tests.csproj
```

测试覆盖 hosts 解析/回写、冲突检测、Fody 通知、Nginx 配置生成、外部配置扫描、日志路径生成、include 注入、知识库资源加载、win-acme 参数构建、DPAPI 凭据保护、证书记录持久化、证书状态计算、端口转发规则与命令构建、运维笔记持久化、证书生成与校验、备份、JSON 持久化、可写数据目录选择、令牌完整性级别检测、设置文件同步加载、原样配置命名等 34 个用例。

仓库中同时提供了一份已构建的免安装包：

```text
artifacts/HostsManage-win-x64.zip
```

解压后运行 `HostsManage.exe` 即可。该构建是框架依赖版本，目标机器需要安装 **.NET 8 Desktop Runtime**。也可直接将 `artifacts/HostsManage` 目录拷贝到其他位置运行。

## 权限说明

应用会同时检查当前账户是否属于 Administrators 组，以及进程令牌的完整性级别：

- **管理员权限**：高完整性（High）管理员令牌。可以写入 hosts 和受保护的 Nginx 目录。
- **受限管理员**：账户属于管理员组，但进程运行在 Low/Medium 完整性级别（受限令牌、沙箱或 UAC 过滤令牌）。此时 Windows 会拒绝写入 hosts。
- **标准权限**：普通用户令牌。

受限管理员状态下，执行 hosts 修改操作会弹出提权说明，可通过“以管理员身份重启”完成 UAC 提权；也可以关闭程序，在资源管理器中右键 `HostsManage.exe` →“以管理员身份运行”。

如果点击重启或右键“以管理员身份运行”后仍然显示受限管理员，说明当前桌面/会话被沙箱、安全策略或低完整性父进程控制，UAC 无法生成高完整性令牌。这是 Windows 完整性控制层面的限制，应用无法通过普通代码绕过；需要在宿主机或非沙箱的普通管理员会话中运行，或由管理员调整会话/沙箱策略。设置页的“权限诊断”会显示管理员组、完整性级别、hosts 写句柄探测结果和具体建议。

同一限制也会导致低完整性进程无法启动 `explorer.exe`。这种情况下，应用会尝试通过 Shell COM 打开目录；若仍被拒绝，则切换到内置只读目录清单，避免直接报错。

![受限管理员提示](docs/screenshots/permission-restricted.png)

![权限诊断](docs/screenshots/permission-diagnostics.png)

## 数据与安全

默认应用数据目录（不可写时自动回退）：

```text
%LOCALAPPDATA%\HostsManage\
├─ settings.json                 # 应用设置
├─ nginx-sites.json             # Nginx 站点清单
├─ certs\                       # 生成的自签名证书
├─ backups\
│  ├─ hosts\                    # 每次保存前自动备份
│  └─ nginx\                    # 修改 nginx.conf 前备份
└─ logs\app.log                 # 操作日志
```

回退顺序：`%LOCALAPPDATA%\HostsManage` → `%APPDATA%\HostsManage` → `<程序目录>\data` → `%TEMP%\HostsManage`。实际使用的目录会显示在总览和设置页的“应用数据”位置。

- hosts 备份和 Nginx 配置备份均只保留最近 N 份（默认 30，可在设置中调整）。
- hosts 写入使用哈希校验和原子替换，避免半写文件。
- 生成的 nginx 配置文件带 `Generated and managed by HostsManage` 注释，人工修改可能在下次保存时被覆盖。
- 修改 `nginx.conf` 的过程会先备份、再验证、失败自动回滚。
- 自签名证书仅用于本地开发，不应部署到生产环境。

## 项目结构

```text
HostsManage.sln
src/
  HostsManage/
    App.xaml / App.xaml.cs        # 组合根、启动、全局异常
    Program.cs                    # 显式入口，启动失败可落盘
    Models/                       # hosts、Nginx 站点、证书、设置模型
    Services/                     # hosts 读写、备份、DNS、Nginx、证书、对话框
    ViewModels/                   # 页面与编辑对话框 ViewModel
    Views/
      MainWindow.xaml             # 导航、顶栏、Toast
      Pages/                      # 总览 / Hosts / Nginx / 设置
      Dialogs/                    # 编辑、确认、配置预览、备份管理
    Styles/Theme.xaml             # 颜色、按钮、输入框、DataGrid、导航样式
tests/
  HostsManage.Tests/              # xUnit 断言 + 控制台运行器的核心逻辑测试
docs/screenshots/                 # 功能截图
```

## 设计说明

- **不接管整份 hosts**：只修改被管理的映射行，其余内容按原始文本保留；停用使用专用标记 `# HostsManage [disabled] ...` 注释行，可无损恢复。
- **Nginx 配置隔离**：每个站点一个 `hm-{id}.conf` 文件，统一放在 `hostsmanage.d`，不直接改写其他站点文件。
- **以配置检查为门槛**：任何启用/保存操作先写入受管配置，再执行 `nginx -t`；检查失败时不更新运行中的 Nginx，并回滚磁盘文件。
- **权限最小化**：应用自身以 `asInvoker` 启动，只有受保护操作需要提权，避免每次启动都触发 UAC。

## 已知限制

- 不支持 hosts 通配符（Windows hosts 本身也不支持）。
- 目前只适配 Windows 版 Nginx 的标准目录结构（`nginx.exe` + `conf/nginx.conf`）。
- 未启用 HTTP/2 的版本兼容指令；如需 HTTP/2，可在生成的配置基础上自行扩展。
- 反向代理不会自动启动上游 Node/.NET 服务。
- 极少数使用非常规编码/代理写法的 hosts 文件，若无法识别为映射行，会作为普通文本保留，不参与界面编辑。
