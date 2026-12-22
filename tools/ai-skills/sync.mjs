#!/usr/bin/env node
// 把 tools/ai-skills/<name>/SKILL.md 派生成各 AI 工具的入口文件。
// 零依赖，需要 Node.js 18+。
//   node tools/ai-skills/sync.mjs          写入或更新所有入口
//   node tools/ai-skills/sync.mjs --check  只检查不写文件，有过期内容时退出码为 1

import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const scriptDir = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(scriptDir, '..', '..');
const checkOnly = process.argv.includes('--check');

const manifest = JSON.parse(readFileSync(join(scriptDir, 'skills.json'), 'utf8'));

function parseSkill(text, sourceRel) {
  const match = text.match(/^---\r?\n([\s\S]*?)\r?\n---\r?\n/);
  if (!match) throw new Error(`${sourceRel}: 缺少 YAML frontmatter`);

  const fields = {};
  for (const line of match[1].split(/\r?\n/)) {
    const pair = line.match(/^([A-Za-z_][\w-]*):\s*(.*)$/);
    if (pair) fields[pair[1]] = pair[2].trim();
  }
  for (const key of ['name', 'description']) {
    if (!fields[key]) throw new Error(`${sourceRel}: frontmatter 缺少 ${key}`);
  }

  const body = text.slice(match[0].length).replace(/^\r?\n/, '').replace(/\s*$/, '\n');
  return { name: fields.name, description: fields.description, frontmatter: match[1], body };
}

function generatedHeader(sourceRel) {
  return [
    '<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。',
    `     真源：${sourceRel}；改完真源后运行 node tools/ai-skills/sync.mjs -->`,
  ].join('\n');
}

const outputs = new Map();

for (const skill of manifest.skills) {
  const sourceRel = `tools/ai-skills/${skill.source}`;
  const parsed = parseSkill(readFileSync(join(repoRoot, sourceRel), 'utf8'), sourceRel);

  if (parsed.name !== skill.name) {
    throw new Error(`${sourceRel}: frontmatter name 为 ${parsed.name}，与 skills.json 的 ${skill.name} 不一致`);
  }
  if (!existsSync(join(repoRoot, skill.module))) {
    console.warn(`警告：${sourceRel} 声明的模块目录 ${skill.module} 不存在`);
  }

  const header = generatedHeader(sourceRel);
  const skillCopy = `---\n${parsed.frontmatter}\n---\n\n${header}\n\n${parsed.body}`;

  // Agent Skills 开放格式：Claude Code、Trae、Qoder 兼容目录共用同一份内容
  outputs.set(`.claude/skills/${skill.name}/SKILL.md`, skillCopy);
  outputs.set(`.trae/skills/${skill.name}/SKILL.md`, skillCopy);
  outputs.set(`.agents/skills/${skill.name}/SKILL.md`, skillCopy);

  // Cursor 规则：按 globs 自动挂载，不常驻
  outputs.set(
    `.cursor/rules/${skill.name}.mdc`,
    `---\ndescription: ${JSON.stringify(parsed.description)}\nglobs: ${skill.globs}\nalwaysApply: false\n---\n\n${header}\n\n${parsed.body}`,
  );

  // GitHub Copilot 自定义指令
  outputs.set(
    `.github/instructions/${skill.name}.instructions.md`,
    `---\ndescription: ${JSON.stringify(parsed.description)}\napplyTo: ${JSON.stringify(skill.globs)}\n---\n\n${header}\n\n${parsed.body}`,
  );

  // 模块级 AGENTS.md：读最近文件的工具（Codex、Cursor、Windsurf、Zed、Cline、Gemini CLI 等）
  outputs.set(`${skill.module}/AGENTS.md`, `${header}\n\n${parsed.body}`);
}

const moduleRows = manifest.skills.map(
  (skill) => `| ${skill.title} | \`${skill.module}/AGENTS.md\` | \`${skill.globs}\` |`,
);
const skillRows = manifest.skills.map(
  (skill) => `| ${skill.name} | \`tools/ai-skills/${skill.source}\` |`,
);

outputs.set(
  'AGENTS.md',
  [
    generatedHeader('tools/ai-skills/skills.json'),
    '',
    '# EFOrigin_EasyFramework AI 协作索引',
    '',
    'Unity 框架工程，业务包位于 `Packages/cn.efefef.*`，命名空间根 `EasyFramework`。',
    '',
    '## 模块规则',
    '',
    '改动某个模块的代码前，先读该模块的规则文件：',
    '',
    '| 模块 | 规则文件 | 适用范围 |',
    '| --- | --- | --- |',
    ...moduleRows,
    '',
    '## 技能真源',
    '',
    '各工具入口（`AGENTS.md`、`.claude/`、`.trae/`、`.agents/`、`.cursor/`、`.github/instructions/`）都由同一份真源生成：',
    '',
    '| 技能 | 真源 |',
    '| --- | --- |',
    ...skillRows,
    '',
    '同步：`node tools/ai-skills/sync.mjs`；只检查是否最新：`node tools/ai-skills/sync.mjs --check`。',
    '',
  ].join('\n'),
);

let outdated = 0;
for (const [rel, content] of outputs) {
  const abs = join(repoRoot, rel);
  let current = null;
  try {
    current = readFileSync(abs, 'utf8').replace(/\r\n/g, '\n');
  } catch {
    // 文件不存在，按新建处理
  }

  if (current === content) {
    console.log(`  = ${rel}`);
    continue;
  }

  outdated++;
  if (checkOnly) {
    console.log(`  ! ${rel}（${current === null ? '缺失' : '已过期'}）`);
    continue;
  }

  mkdirSync(dirname(abs), { recursive: true });
  writeFileSync(abs, content, 'utf8');
  console.log(`  ${current === null ? '+' : '~'} ${rel}`);
}

console.log(
  checkOnly
    ? outdated === 0
      ? '全部入口均为最新。'
      : `有 ${outdated} 个入口需要同步，运行 node tools/ai-skills/sync.mjs 更新。`
    : `完成：${outdated} 个入口已更新，其余保持不变。`,
);

if (checkOnly && outdated > 0) process.exitCode = 1;
