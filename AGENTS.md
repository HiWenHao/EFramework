<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/skills.json；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EFOrigin_EasyFramework AI 协作索引

Unity 框架工程，业务包位于 `Packages/cn.efefef.*`，命名空间根 `EasyFramework`。

## 模块规则

改动某个模块的代码前，先读该模块的规则文件：

| 模块 | 规则文件 | 适用范围 |
| --- | --- | --- |
| EF.UI | `Packages/cn.efefef.ui/AGENTS.md` | `Packages/cn.efefef.ui/**/*.cs` |
| EF.Http | `Packages/cn.efefef.http/AGENTS.md` | `Packages/cn.efefef.http/**/*.cs` |
| EF.Launcher | `Packages/cn.efefef.launcher/AGENTS.md` | `Packages/cn.efefef.launcher/**/*.cs` |
| EF.GameMaster | `Packages/cn.efefef.gamemaster/AGENTS.md` | `Packages/cn.efefef.gamemaster/**/*.cs` |
| EF.Datable | `Packages/cn.efefef.datable/AGENTS.md` | `Packages/cn.efefef.datable/**/*.cs` |
| EF.Audio | `Packages/cn.efefef.audio/AGENTS.md` | `Packages/cn.efefef.audio/**/*.cs` |
| EF.SourceAnalyzer | `Packages/cn.efefef.analyzers/AGENTS.md` | `Packages/cn.efefef.analyzers/**/*.cs` |
| EF.Packages | `Packages/cn.efefef.packages/AGENTS.md` | `Packages/cn.efefef.packages/**/*.cs` |
| EF.Preference | `Packages/cn.efefef.preference/AGENTS.md` | `Packages/cn.efefef.preference/**/*.cs` |
| EF.YooAsset | `Packages/cn.efefef.yooasset/AGENTS.md` | `Packages/cn.efefef.yooasset/**/*.cs` |
| EF.Archive | `Packages/cn.efefef.archive/AGENTS.md` | `Packages/cn.efefef.archive/**/*.cs` |
| EF.Net | `Packages/cn.efefef.net/AGENTS.md` | `Packages/cn.efefef.net/**/*.cs` |
| EF.RedDot | `Packages/cn.efefef.reddot/AGENTS.md` | `Packages/cn.efefef.reddot/**/*.cs` |
| EF.Localization | `Packages/cn.efefef.localization/AGENTS.md` | `Packages/cn.efefef.localization/**/*.cs` |
| EF.Core | `Packages/cn.efefef.core/AGENTS.md` | `Packages/cn.efefef.core/**/*.cs` |

## 技能真源

各工具入口（`AGENTS.md`、`.claude/`、`.trae/`、`.agents/`、`.cursor/`、`.github/instructions/`）都由同一份真源生成：

| 技能 | 真源 |
| --- | --- |
| ef-ui | `tools/ai-skills/ef-ui/SKILL.md` |
| ef-http | `tools/ai-skills/ef-http/SKILL.md` |
| ef-launcher | `tools/ai-skills/ef-launcher/SKILL.md` |
| ef-gamemaster | `tools/ai-skills/ef-gamemaster/SKILL.md` |
| ef-datable | `tools/ai-skills/ef-datable/SKILL.md` |
| ef-audio | `tools/ai-skills/ef-audio/SKILL.md` |
| ef-analyzers | `tools/ai-skills/ef-analyzers/SKILL.md` |
| ef-packages | `tools/ai-skills/ef-packages/SKILL.md` |
| ef-preference | `tools/ai-skills/ef-preference/SKILL.md` |
| ef-yooasset | `tools/ai-skills/ef-yooasset/SKILL.md` |
| ef-archive | `tools/ai-skills/ef-archive/SKILL.md` |
| ef-net | `tools/ai-skills/ef-net/SKILL.md` |
| ef-reddot | `tools/ai-skills/ef-reddot/SKILL.md` |
| ef-localization | `tools/ai-skills/ef-localization/SKILL.md` |
| ef-core | `tools/ai-skills/ef-core/SKILL.md` |

同步：`node tools/ai-skills/sync.mjs`；只检查是否最新：`node tools/ai-skills/sync.mjs --check`。
