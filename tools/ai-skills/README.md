# AI 技能（单源 + 同步）

仓库里的 AI 指令只维护一份真源，其余各工具的入口文件全部由脚本生成，避免多处手改后内容漂移。

## 目录

```
tools/ai-skills/
├── skills.json              # 技能清单：名称、模块路径、适用范围 globs
├── sync.mjs                 # 同步脚本（零依赖，Node.js 18+）
├── ef-ui/SKILL.md           # EF.UI 界面技能真源
├── ef-http/SKILL.md         # EF.Http 网络请求技能真源
├── ef-launcher/SKILL.md     # EF.Launcher 启动管线技能真源
├── ef-gamemaster/SKILL.md   # EF.GameMaster 调试命令技能真源
├── ef-datable/SKILL.md      # EF.Datable Luban 导表技能真源
├── ef-audio/SKILL.md        # EF.Audio 音频播放技能真源
├── ef-analyzers/SKILL.md    # EF.SourceAnalyzer 编译期规则技能真源
├── ef-packages/SKILL.md     # EF.Packages 包管理技能真源
├── ef-preference/SKILL.md   # EF.Preference 偏好存储技能真源
├── ef-yooasset/SKILL.md     # EF.YooAsset 热更资源技能真源
├── ef-archive/SKILL.md      # EF.Archive 存档系统技能真源
├── ef-net/SKILL.md          # EF.Net 长连接技能真源
├── ef-reddot/SKILL.md       # EF.RedDot 树形红点技能真源
├── ef-localization/SKILL.md # EF.Localization 多语言技能真源
└── ef-core/SKILL.md         # EF.Core 核心库技能真源
```

每个 `SKILL.md` 是 Agent Skills 开放格式（frontmatter 只写 `name` / `description`）。

## 用法

```bash
node tools/ai-skills/sync.mjs          # 写入或更新所有入口
node tools/ai-skills/sync.mjs --check  # 只检查，有过期内容时退出码 1（可放进 CI）
```

## 生成的目标

| 入口 | 面向工具 |
| --- | --- |
| `AGENTS.md`（仓库根） | 读根索引的工具：Codex、Cursor、Windsurf、Zed、Cline、Gemini CLI 等 |
| `<module>/AGENTS.md` | 同上，按最近文件生效，改模块代码时自动带上完整规则 |
| `.claude/skills/<name>/SKILL.md` | Claude Code |
| `.trae/skills/<name>/SKILL.md` | Trae |
| `.agents/skills/<name>/SKILL.md` | Agent Skills 开放格式目录（Qoder 等兼容目录） |
| `.cursor/rules/<name>.mdc` | Cursor 规则，按 globs 挂载 |
| `.github/instructions/<name>.instructions.md` | GitHub Copilot 自定义指令 |

生成文件顶部带「请勿手改」标记；改动一律落在真源，然后重新运行脚本。

脚本的校验与行为：

- 真源与生成物统一按 LF 归一后再比对，仓库 `core.autocrlf=true` 也不会让 `--check` 误判过期。
- `skills.json` 的 `name` / `source` / `module` 重复、模块目录不存在、frontmatter 缺 `name` / `description` 或出现多行值，都会直接报错中止，不会静默覆盖或截断。
- 会扫描并**报告**（不删除）清单中已移除但磁盘仍存在的 `ef-*` 孤儿入口，删除需人工确认。

## 新增一个技能

1. 新建 `tools/ai-skills/<name>/SKILL.md`，frontmatter 只写 `name`（kebab-case，与目录同名）和 `description`（写清触发场景、输入、输出与不适用范围），两者都必须是单行。
2. 在 `skills.json` 的 `skills` 里加一项，填 `name`、`title`、`source`、`module`、`globs`。
3. 运行 `node tools/ai-skills/sync.mjs`。
