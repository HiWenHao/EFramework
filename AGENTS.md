<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。
     真源：tools/ai-skills/skills.json；改完真源后运行 node tools/ai-skills/sync.mjs -->

# EFOrigin_EasyFramework AI 协作索引

Unity 框架工程，业务包位于 `Packages/cn.efefef.*`，命名空间根 `EasyFramework`。

## 模块规则

改动某个模块的代码前，先读该模块的规则文件：

| 模块 | 规则文件 | 适用范围 |
| --- | --- | --- |
| EF.UI | `Packages/cn.efefef.ui/AGENTS.md` | `Packages/cn.efefef.ui/**/*.cs` |

## 技能真源

各工具入口（`AGENTS.md`、`.claude/`、`.trae/`、`.agents/`、`.cursor/`、`.github/instructions/`）都由同一份真源生成：

| 技能 | 真源 |
| --- | --- |
| ef-ui | `tools/ai-skills/ef-ui/SKILL.md` |

同步：`node tools/ai-skills/sync.mjs`；只检查是否最新：`node tools/ai-skills/sync.mjs --check`。
