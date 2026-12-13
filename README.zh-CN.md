# KitLib

[English](./README.md) | **中文**

《杀戮尖塔 2》模组基础库和宿主。

KitLib 同时面向 mod 开发者与普通玩家。开发者可以开测试局，在游戏里用左侧开发面板直接改卡牌、数值、敌人状态，看日志和战斗信息，也支持伪联机、双开 LAN 等联机调试；配合 Hook 与自动化，少重启就能验证自己的 mod。玩家侧则有更好用的 Mod 面板、进度保护、问题反馈导出，以及可选的辅助功能。

本 mod 采用模块化结构：KitLib Core 负责加载，卫星模块可按需开关；某个可选模块加载失败时，不会拖垮核心，也不会影响依赖 KitLib 的其他 mod。

[文档](https://sts2-devmod.wrxinyue.org/) · [Releases](https://github.com/WRXinYue/STS2-KitLib/releases) · [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669) / Nexus

> **注意：** KitLib **0.44.0** 起，模组面板与开发工具重新合并进 KitLib。只需订阅 KitLib 本体即可。

## 组成

只有 KitLib 一个发布包；卫星模块会自动加载：

- **[KitLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669)** — 宿主：先加载，再提供其他 mod 在初始化时调用的 API；同时负责设置、进度保护、主题和快捷键。
  - **模组面板** — 主菜单模组列表与各模组设置页；装有 STS2-RitsuLib 时一并显示其设置页。
  - **HUD** — 窗口外框、主菜单侧栏、通知岛、首启引导与局内侧栏。
  - **开发工具** — 标题画面 Dev Mode、回放、作弊与联机调试。

## 模组面板

主菜单模组列表与各模组设置页。补充官方模组管理，不是替代品。

- 启用 / 禁用模组（需重启生效）；对局中只读。显示加载状态、版本、工坊 / 本地、安装体积
- 侧滑可启用或禁用该 mod；需要重启才生效的 mod、本地覆盖重复项与有更新的工坊条目会在行内标出
- 显示 KitLib 与各 mod 注册的设置页；装有 STS2-RitsuLib 时一并显示其设置页
- 从主菜单角标、设置 → 通用 → KitLib，或可配置快捷键打开；手柄用 LB / RB 切换分页
- 在游戏模组列表中禁用 **Mod Panel** 即可完全关闭 Mods 界面；中文等 CJK 使用游戏区域字体（含 Wine / Linux）

## 开发工具

开启开发面板与快捷键后，按 `/` 或 `Ctrl/⌘ + K` 搜索中英文命令。用方向键选择，Tab 补全，Enter 执行，Esc 返回。输入 `/help` 查看示例。

- `F3` 切换纯文字诊断，`Shift + F3` 在性能与回放详情间换页。macOS 默认用 `Ctrl + Shift + P` 切换诊断，输入 `/debug detail` 查看详情。保留现有自定义键位。
- `/ui minimal` 默认收起边框、通知岛、侧栏与战斗环，`/ui restore` 恢复。用 `Ctrl+B` 临时切换。
- `/replay` 在主菜单打开录像选择器。回放时可用 `/replay pause`、`/replay speed` 和 `/replay step`。
- `/cards` 和 `/intent` 打开完整编辑器。`/add card BASH --draw --count 2 --upgrade` 预览并确认添加两张升级卡。支持当前语言的卡名和中文参数，如 `/add card 痛击 --手牌`。默认临时加入手牌，`--deck` 或 `--permanent` 会影响整局牌组。批量添加逐张执行，中断时已加入的牌会保留。
- 完整 MCP 新增 `dev_command`，支持 `/help`、`/cards`、`/intent` 和 `/add card`。加牌默认只预览，执行需传确切 ID 和 `confirm: true`。原有 `dev_add_card` 保留原参数与默认值。

- **标题画面（Dev Mode）** — 新建测试 / 指定种子 / AutoSlay、读取存档或反馈 ZIP（不覆盖正式存档）、伪联机主机、解锁全部进度、日志
- **回放** — 官方 `.mcr` 与录制的整局 `.replay`（房间时间线、倍速 / 单步，默认保留最新 5 份）
- **局内侧栏** — 卡牌、遗物、敌人、能力、药水、事件、房间浏览器，以及命令、作弊、预设、敌方意图、钩子、存读档、日志、设置
- **其他** — 战斗统计与统计环、跳过动画、游戏速度、Harmony 分析、RitsuLib 框架摘要、性能叠层、面向外部 Agent 的 MCP 桥接、反馈 ZIP、双开 LAN 测试辅助

## 宿主

- 加载器（`KitLib.dll` + `KitLib.Core.dll`），启动时按游戏版本选择 `lib/<api>` 变体
- 进度保护（避免开发/测试改动写进正式进度）
- 主题、快捷键、KitLib 设置（Mods → KitLib）
- 主菜单角标按钮（共用图标列）
- 可选模块独立加载；加载失败不影响宿主和其他依赖 KitLib 的 mod

## API（`KitLib.Abstractions`）

给其他 mod 在初始化时调用，不必依赖开发面板：

- 主菜单角标
- 局内突变：卡牌、遗物、药水、Power
- 作弊 / 局内数值（金币、生命、能量等）
- 日志流

编译时在 csproj 引用 `eng/KitLib.ContentMod.props`（`KitLib.Abstractions.dll`）。运行时按实际用到的能力依赖 KitLib 主体与对应卫星模块。细节见 [文档站](https://sts2-devmod.wrxinyue.org/)。

## 安装

- **[KitLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3747619669)**（必需，已包含模组面板与开发工具）：Steam 创意工坊，或 [GitHub Releases](https://github.com/WRXinYue/STS2-KitLib/releases) / Nexus 的发布包。
- **MCP**：游戏内 MCP 服务随 KitLib（开发工具模块）内置，走 Streamable HTTP（`http://127.0.0.1:9877/mcp`），无需额外可执行文件；`KitLib.Mcp` stdio 代理仅保留源码，仅支持 stdio 的客户端可自行 `make build-tools` 构建。

## 维护者

[发布手册](./RELEASE.md)介绍双版本构建、离线预览和断点恢复。用 `python3 scripts/release_cli.py status` 查看状态，用 `make test-release` 演练三渠道发布。

## 致谢

- [STS2-KaylaMod](https://github.com/mugongzi520/STS2-KaylaMod)
- [RunReplays](https://github.com/boardengineer/RunReplays)

[MIT](./LICENSE)
