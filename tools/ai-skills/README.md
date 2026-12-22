# AI 技能（单源 + 同步）

仓库里的 AI 指令只维护一份真源，其余各工具的入口文件全部由脚本生成，避免多处手改后内容漂移。

## 目录

```
tools/ai-skills/
├── skills.json          # 技能清单：名称、模块路径、适用范围 globs
├── sync.mjs             # 同步脚本（零依赖，Node.js 18+）
├── ef-ui/SKILL.md       # 真源，Agent Skills 开放格式（frontmatter: name / description）
├── ef-http/SKILL.md       # EF.Http 网络请求技能真源
├── ef-launcher/SKILL.md   # EF.Launcher 启动管线技能真源
├── ef-gamemaster/SKILL.md # EF.GameMaster 调试命令技能真源
├── ef-datable/SKILL.md    # EF.Datable Luban 导表技能真源
└── ef-audio/SKILL.md      # EF.Audio 音频播放技能真源
```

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

## 新增一个技能

1. 新建 `tools/ai-skills/<name>/SKILL.md`，frontmatter 只写 `name`（kebab-case，与目录同名）和 `description`（写清触发场景、输入、输出与不适用范围）。
2. 在 `skills.json` 的 `skills` 里加一项，填 `name`、`title`、`source`、`module`、`globs`。
3. 运行 `node tools/ai-skills/sync.mjs`。
