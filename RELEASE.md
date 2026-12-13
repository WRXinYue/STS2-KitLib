# KitLib 发布操作手册

`python3 scripts/release_cli.py --help` 是发布入口。下文的 `DIGEST` 指 `verify` 打印的完整 64 位 Manifest SHA-256。发布与版本准备各自需要授权。CLI 不合并、不打 Tag、不推送，也不会修改玩家存档。当前发布对象为一个同时包含 Stable 和 Beta 的 KitLib 产品。

## 环境与入口

- 在仓库根目录操作。需要 Python 3.10+、完整 Git 历史和 Tag、Git LFS 实体、.NET 9/10 SDK 与运行时，以及可还原的 NuGet 和图标源。当前游戏引用来自 macOS ARM64。使用匹配的 ARM64 测试主机。`--jobs 1` 只降低并行度，不能修复架构不匹配。
- 用已有的 GitHub CLI 登录态。Nexus 读取 `NEXUS_API_KEY`，Steam 使用登录的条目所有者与官方 ModUploader，路径由 `STS2_MOD_UPLOADER` 或已安装路径给出。两者可从本机环境或 Git 忽略的 `.env` 读取。`python3 scripts/setup_steam_uploader.py --write-env` 是可选的一次性安装，单独执行。不要在命令、笔记、报告或 PR 中粘贴凭据。
- 目标由 `release.env` 固定。只用主文件 ID 和现有 Workshop ID。旧 Beta 与 MCP 文件组不参与。环境变量与受控目标冲突时拒绝操作，忽略 `.env` 中的目标覆盖。`make zip-mcp` 仅用于本地工具。`make bundle` 和 `make zip-release` 仍可用于本地开发，不能当作冻结快照上传。
- `status` 离线显示状态。`doctor` 检查本机工具、引用、版本记录和凭据可用性，未准备日志或缺可选渠道也会返回非零。`preflight` 才执行指定渠道的远端只读检查。`make test-release` 用模拟平台完整演练。

## 准备版本

```sh
python3 scripts/release_cli.py history
python3 scripts/release_cli.py prepare --bump patch --notes ../kitlib-notes.json
```

`KitLib.json` 的 `version` 是产品版本唯一来源。可用 `--bump major|minor|patch` 或 `--version X.Y.Z`，只支持正式版本。若产品已提前升版且日志尚未迁移，应显式给出当前版本。`--date YYYY-MM-DD` 默认本机当日。预览只查本地。`--write` 另查远端 Tag 并要求工作区干净。

Agent 从最近可达正式 Tag 到 HEAD 阅读真实 diff 和测试。JSON 放在工作区外，替换下列占位，禁止直接用作发布文案。

```json
{
  "base": "vX.Y.Z",
  "head": "<full HEAD from history>",
  "entries": [
    {"section": "Fixed", "en": "<verified player-visible symptom>", "zh": "<经核实的对应症状>"}
  ]
}
```

支持 Added、Changed、Fixed、Removed、Deprecated、Security。双语 Unreleased 按相同分类和顺序迁移，JSON 仅补充缺项。已有完整双语条目可省略 `--notes`。不允许空发布。脚本核对日期、分类、数量、语言、重复项及版本引用，翻译语义和修复事实由 Agent 或审查人负责。

```sh
python3 scripts/release_cli.py prepare --bump patch --notes ../kitlib-notes.json --write
git diff -- KitLib.json CHANGELOG.md CHANGELOG.zh-CN.md
```

审查三份文件，按仓库流程提交和走 PR。写入前会检查冲突，普通写入失败会回滚。断电后应先检查三文件 diff。合并产生的新 SHA 需要在最终提交重新冻结。

## 构建与核验

```sh
python3 scripts/release_cli.py build --dry-run
python3 scripts/release_cli.py build --jobs 2
python3 scripts/release_cli.py verify
python3 scripts/release_cli.py publish --channels github,nexus,steam --dry-run
```

`build --dry-run` 只检查本地输入。正式构建为一个 SHA 建两个临时 worktree，分别编译后使用同一根 Loader 跑 API、Smoke、ABI、模块策略、面板和开发工具测试。变体和 Workshop 内容经 ZIP 逐项比对。快照已存在时只复验，无覆盖选项。`publish`、`resume` 及单渠道别名默认离线预览，绝不补构建。预览不代表远端通过。

```text
<git rev-parse --git-common-dir>/kitlib-releases/
  snapshots/<commit>/manifest.json
  snapshots/<commit>/payload/{KitLib-vX.Y.Z.zip,notes.md,nexus.txt,workshop/}
  journals/<version>/{plan.json,github.json,nexus.json,steam.json}
  release.lock
```

Manifest 记录提交、预期 Tag、双版本引用哈希、SDK 与主机、测试数、API 跳过原因、各文件 SHA-256 和目标。根 Loader 与库 DLL 还要带产品版本及提交号。单独保存已审核的清单摘要，连同快照和日志一起备份。不要提交这些目录。摘要用于完整性与人工确认，不能替代可信签名。文件丢失、改动、摘要冲突时停止，恢复经过核对的原件。避免新建 clone 重头发布。

## 仅在获得相应渠道正式授权后

```sh
python3 scripts/release_cli.py preflight --channels github,nexus,steam
python3 scripts/release_cli.py publish --channels github,nexus,steam --apply --confirm DIGEST
python3 scripts/release_cli.py status
```

要求本地和远端正式 Tag、远端 main、工作区、快照同 SHA，最近一次该 SHA 的 main push CI 三个作业全通过。若缺 Tag，CLI 停止。Tag 管理由单独授权流程负责。仅发布部分渠道时明确填入渠道名。`publish` 未选渠道表示全部，`resume` 未选渠道表示原计划。`github`、`steam`、`nexus`、`all` 是兼容别名，旧的直接上传脚本已关闭。

所有待处理渠道先完成只读检查，再并行使用经校验的独立副本。GitHub 使用现有 Tag，确认 ZIP 与 Manifest 远端摘要。Nexus 核对团队、目标文件和历史版本，按分片上传同一 ZIP 并核对新版本 ID。长说明回退为版本和指向该提交的日志链接。Steam 确认应用、所有者和历史版本，使用相同的解包文件，并在上传后轮询最新更新记录。工具返回成功但记录不可见时归为未知。网络读取和可重复的分片 PUT 至多三次，公开写入不自动重试。GitHub 创建限时 600 秒，Steam 上传 900 秒，Nexus 每次请求限时并限制处理轮询次数。

Nexus 团队成员身份能确认目标归属，服务端仍可能拒绝具体写操作。Steam 更新记录可见与内容审核通过是两项独立结果。支持 `status` 的官方上传器可用 `ModUploader status -w WORKSPACE` 检查审核进度。请将已复验的 `payload/workshop` 原样复制到临时目录作为 `WORKSPACE`。没有上传记录文件时，工具根据相同的内容目录计算查询键。详见 [Nexus 团队接口](https://github.com/Nexus-Mods/Vortex/blob/master/packages/nexus-api-v3/schema/openapi.yaml#L704-L728)和 [Steam 审核查询实现](https://github.com/megacrit/sts2-mod-uploader/blob/main/src/StatusCommand.cs#L31-L50)。

## 失败恢复

| 状态 | 动作 |
| --- | --- |
| 未进入计划 | 只有另一次授权的 `publish` 可新增渠道 |
| 已列入计划且 pending、started 或 failed | 核对错误，修复环境，使用 `resume`。Nexus 未挂接文件的私有分片可能需要重新上传 |
| committing 或 unknown | 先查看平台的对应版本、文件、摘要或更新记录，包括草稿。无法确认时停止。禁止无条件重试 |
| succeeded | 自动跳过。即使重跑也不上传 |

```sh
python3 scripts/release_cli.py resume --channels nexus --dry-run
python3 scripts/release_cli.py resume --channels nexus --apply --confirm DIGEST
```

仅当人工独立确认不确定请求的结果后，用 `reconcile --channel nexus --outcome published --confirm DIGEST` 记录已发布，或使用 `not-published` 记录可安全重试。该操作仅修改本地日志。半成品草稿、已挂接但文件不全、Steam 审核延迟均需单独处理。不得清空日志绕过检查。所有已计划渠道成功才返回发布成功。若 main 已前移或 CI 失效，恢复也会停止，需重新核实原提交及发布计划。锁覆盖同一 Git 公共目录内的进程，多个独立 clone 没有分布式锁，请指定一个发布机。

## 故障排查

- 先运行 `status`、`verify` 和对应渠道的 `preflight`。本地缺失 SDK 或引用时先修复环境。构建失败可用 `make check-api`、`make check-smoke-mod` 和对应测试项目在隔离工作区复现。构建临时目录会清理，日志不保存认证响应。
- 渠道状态在独立 JSON 内按时间保留，包含 CI run、错误类型与回执。进程被杀后文件锁由系统释放。只在确认无进程运行后清理自己遗留的临时 worktree，保留快照和日志。
- `.github/workflows/ci.yml` 只做校验。主分支和 PR 上均无上传作业。正式发布仍需真实环境验证和授权。
