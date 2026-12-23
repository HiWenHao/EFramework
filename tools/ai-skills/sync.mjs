#!/usr/bin/env node
// 把 tools/ai-skills/<name>/SKILL.md 派生成各 AI 工具的入口文件。
// 零依赖，需要 Node.js 18+。
//   node tools/ai-skills/sync.mjs          写入或更新所有入口
//   node tools/ai-skills/sync.mjs --check  只检查不写文件，有过期内容时退出码为 1

import { existsSync, mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const scriptDir = dirname(fileURLToPath(import.meta.url));
const repoRoot = resolve(scriptDir, '..', '..');
const checkOnly = process.argv.includes('--check');

const manifest = JSON.parse(readFileSync(join(scriptDir, 'skills.json'), 'utf8'));

// 真源与生成物一律按 LF 处理：仓库 core.autocrlf=true 时新克隆出的 SKILL.md 会是 CRLF，
// 若不归一，生成内容会带 CRLF，而比对时磁盘内容被归一成 LF，--check 会永远判过期。
function readLf(abs) {
  return readFileSync(abs, 'utf8').replace(/\r\n/g, '\n');
}

function parseSkill(text, sourceRel) {
  const match = text.match(/^---\n([\s\S]*?)\n---\n/);
  if (!match) throw new Error(`${sourceRel}: 缺少 YAML frontmatter`);

  const fields = {};
  const lines = match[1].split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (line.trim() === '' || line.trimStart().startsWith('#')) continue;

    const pair = line.match(/^([A-Za-z_][\w-]*):\s*(.*)$/);
    // 多行值（块标量、缩进续行、列表项）会被静默截断，这里显式报错而不是猜。
    if (!pair) {
      throw new Error(
        `${sourceRel}: frontmatter 第 ${i + 1} 行无法解析（"${line}"）。仅支持单行 key: value。`,
      );
    }
    if (/^[|>]/.test(pair[2].trim())) {
      throw new Error(`${sourceRel}: frontmatter 的 ${pair[1]} 使用了多行块标量，请改成单行。`);
    }
    if (Object.hasOwn(fields, pair[1])) {
      throw new Error(`${sourceRel}: frontmatter 的 ${pair[1]} 重复出现，后者会静默覆盖前者。`);
    }
    fields[pair[1]] = pair[2].trim();
  }
  for (const key of ['name', 'description']) {
    if (!fields[key]) throw new Error(`${sourceRel}: frontmatter 缺少 ${key}`);
  }

  const body = text.slice(match[0].length).replace(/^\n/, '').replace(/\s*$/, '\n');
  return { name: fields.name, description: fields.description, frontmatter: match[1], body };
}

function generatedHeader(sourceRel) {
  return [
    '<!-- 本文件由 tools/ai-skills/sync.mjs 生成，请勿手改。',
    `     真源：${sourceRel}；改完真源后运行 node tools/ai-skills/sync.mjs -->`,
  ].join('\n');
}

// 清单唯一性校验：name / source / module 重复时后者会静默覆盖前者，必须拦下。
const seen = new Map();
manifest.skills.forEach((skill, index) => {
  for (const key of ['name', 'source', 'module', 'title', 'globs']) {
    const value = skill[key];
    if (typeof value !== 'string' || value === '') {
      throw new Error(`skills.json: 技能 ${skill.name ?? '(未命名)'} 缺少 ${key}`);
    }
    if (key === 'name' && !/^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(value)) {
      // name 会拼进产物路径，必须挡住 ../ 之类的路径穿越。
      throw new Error(`skills.json: name "${value}" 非法，只允许 kebab-case（否则产物会写到目录之外）`);
    }
    if (key === 'module' && (value.startsWith('/') || value.split(/[\\/]/).includes('..'))) {
      throw new Error(`skills.json: module "${value}" 必须是仓库内的相对路径且不含 ..`);
    }
    if (key === 'name' || key === 'source' || key === 'module') {
      const prev = seen.get(`${key}:${value}`);
      if (prev) {
        throw new Error(`skills.json: ${key} "${value}" 重复（第 ${prev} 项与第 ${index + 1} 项）`);
      }
      seen.set(`${key}:${value}`, index + 1);
    }
  }
});

const outputs = new Map();

for (const skill of manifest.skills) {
  const sourceRel = `tools/ai-skills/${skill.source}`;
  const parsed = parseSkill(readLf(join(repoRoot, sourceRel)), sourceRel);

  if (parsed.name !== skill.name) {
    throw new Error(`${sourceRel}: frontmatter name 为 ${parsed.name}，与 skills.json 的 ${skill.name} 不一致`);
  }
  // 模块目录不存在说明清单写错路径，产物会落到不存在的包里，必须中止而不是只警告。
  if (!existsSync(join(repoRoot, skill.module))) {
    throw new Error(`${sourceRel}: skills.json 声明的模块目录 ${skill.module} 不存在`);
  }

  const header = generatedHeader(sourceRel);
  const skillCopy = `---\n${parsed.frontmatter}\n---\n\n${header}\n\n${parsed.body}`;

  // Agent Skills 开放格式：Claude Code、Trae、Qoder 兼容目录共用同一份内容
  outputs.set(`.claude/skills/${skill.name}/SKILL.md`, skillCopy);
  outputs.set(`.trae/skills/${skill.name}/SKILL.md`, skillCopy);
  outputs.set(`.agents/skills/${skill.name}/SKILL.md`, skillCopy);

  // Cursor 规则：按 globs 自动挂载，不常驻。globs 用 JSON 字符串转义，避免以 * 开头或含 ": " 时破坏 YAML。
  outputs.set(
    `.cursor/rules/${skill.name}.mdc`,
    `---\ndescription: ${JSON.stringify(parsed.description)}\nglobs: ${JSON.stringify(skill.globs)}\nalwaysApply: false\n---\n\n${header}\n\n${parsed.body}`,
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
    current = readLf(abs);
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

// 孤儿产物扫描：清单里已移除、但磁盘上还留着的 ef-* 入口会继续给 AI 喂过期规则。
// 只报告不删除（删除属于破坏性操作，需人工确认）。
// 只认带「由 sync.mjs 生成」标记的文件，避免把手写的 AGENTS.md / 规则误判成孤儿。
const GENERATED_MARK = '由 tools/ai-skills/sync.mjs 生成';

function isGeneratedFile(abs) {
  try {
    return readFileSync(abs, 'utf8').includes(GENERATED_MARK);
  } catch {
    return false;
  }
}

function listOrphans() {
  const known = new Set(outputs.keys());
  const candidates = [];

  for (const root of ['.claude/skills', '.trae/skills', '.agents/skills']) {
    const abs = join(repoRoot, root);
    if (!existsSync(abs)) continue;
    for (const entry of readdirSync(abs, { withFileTypes: true })) {
      if (entry.name.startsWith('ef-')) {
        candidates.push(`${root}/${entry.name}/SKILL.md`);
      }
    }
  }

  for (const [root, suffix] of [
    ['.cursor/rules', '.mdc'],
    ['.github/instructions', '.instructions.md'],
  ]) {
    const abs = join(repoRoot, root);
    if (!existsSync(abs)) continue;
    for (const entry of readdirSync(abs, { withFileTypes: true })) {
      if (entry.name.startsWith('ef-') && entry.name.endsWith(suffix)) {
        candidates.push(`${root}/${entry.name}`);
      }
    }
  }

  const packagesAbs = join(repoRoot, 'Packages');
  if (existsSync(packagesAbs)) {
    for (const entry of readdirSync(packagesAbs, { withFileTypes: true })) {
      if (entry.name.startsWith('cn.efefef.')) {
        candidates.push(`Packages/${entry.name}/AGENTS.md`);
      }
    }
  }

  return candidates.filter((rel) => {
    if (known.has(rel)) return false;
    const abs = join(repoRoot, rel);
    return existsSync(abs) && isGeneratedFile(abs);
  });
}

const orphans = listOrphans();
for (const rel of orphans) {
  console.warn(`  ? 孤儿产物（清单中已无对应技能，请人工确认后删除）：${rel}`);
}

console.log(
  checkOnly
    ? outdated === 0
      ? '全部入口均为最新。'
      : `有 ${outdated} 个入口需要同步，运行 node tools/ai-skills/sync.mjs 更新。`
    : `完成：${outdated} 个入口已更新，其余保持不变。`,
);

// --check 下过期入口或孤儿产物都算不通过，CI 才拦得住。
if (checkOnly && (outdated > 0 || orphans.length > 0)) process.exitCode = 1;
