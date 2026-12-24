#!/usr/bin/env node
// Finds links to files, headings and pictures that do not exist, and pictures that no page shows: node docs/check.mjs
import {existsSync, readFileSync, readdirSync} from "node:fs";
import {dirname, join, relative, resolve} from "node:path";
import {fileURLToPath} from "node:url";

const docs = dirname(fileURLToPath(import.meta.url));
const root = dirname(docs);
const pages = [join(root, "README.md"), join(root, "AGENTS.md"), ...readdirSync(docs).filter(file => file.endsWith(".md")).map(file => join(docs, file))];
const problems = [];
const shown = new Set();

/** What a page says outside of its examples. */
const text = page => readFileSync(page, "utf8").replace(/^```[\s\S]*?^```/gm, "").replace(/`[^`\n]*`/g, code => code.replace(/[[\]<>]/g, ""));
/** The anchors that GitHub gives the headings of a page. */
const anchors = page => new Set([...text(page).matchAll(/^#+ (.+)$/gm)].map(([, title]) =>
  title.toLowerCase().replace(/[^\p{L}\p{N}\s_-]/gu, "").trim().replace(/\s/g, "-")));

for (const page of pages) {
  const content = text(page);
  const targets = [...content.matchAll(/\]\(([^)\s]+)\)/g), ...content.matchAll(/\b(?:src|srcset|href)="([^"]+)"/g)].map(([, target]) => target);
  for (const target of targets.filter(target => !/^[a-z]+:/.test(target))) {
    const [path, anchor] = target.split("#");
    const file = path ? resolve(dirname(page), path) : page;
    const problem = !existsSync(file) ? "does not exist" : anchor && !anchors(file).has(anchor) ? "has no such heading" : null;
    if (problem) problems.push(`${relative(root, page)}: ${target} ${problem}`);
    shown.add(file);
  }
  for (const [picture] of content.matchAll(/<img [^>]*>/g)) {
    if (!/ alt="[^"]+"/.test(picture)) problems.push(`${relative(root, page)}: ${picture} says nothing to somebody who cannot see it`);
  }
}
for (const picture of readdirSync(join(docs, "img"))) {
  if (!shown.has(join(docs, "img", picture))) problems.push(`docs/img/${picture} is on no page`);
}

for (const problem of problems) console.error(problem);
console.log(`${pages.length} pages, ${shown.size} files they lead to, ${problems.length} problems`);
process.exit(problems.length ? 1 : 0);
