import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

const read = (relative) => readFile(new URL(relative, import.meta.url), 'utf8');

test('production keeps the static website and defensive headers', async () => {
  const config = JSON.parse(await read('../vercel.json'));
  assert.equal(config.outputDirectory, 'website');
  const rule = config.headers.find(({ source }) => source === '/(.*)');
  const headers = Object.fromEntries(rule.headers.map(({ key, value }) => [key.toLowerCase(), value]));
  const csp = Object.fromEntries(headers['content-security-policy'].split(';').map((part) => {
    const [key, ...tokens] = part.trim().split(/\s+/u);
    return [key, tokens.join(' ')];
  }));
  for (const key of ['default-src', 'script-src-attr', 'style-src-attr', 'connect-src', 'base-uri', 'object-src', 'frame-ancestors', 'form-action']) {
    assert.equal(csp[key], "'none'", key);
  }
  for (const key of ['script-src', 'style-src', 'img-src']) assert.equal(csp[key], "'self'", key);
  assert.equal(headers['x-frame-options'], 'DENY');
  assert.equal(headers['x-content-type-options'], 'nosniff');
  assert.equal(headers['referrer-policy'], 'no-referrer');
  assert.match(headers['permissions-policy'], /camera=\(\).+microphone=\(\)/u);
});

test('homepage uses only local resources and no inline code under the policy', async () => {
  const page = await read('./index.html');
  assert.doesNotMatch(page, /\s(?:on[a-z]+|style)\s*=/iu);
  assert.doesNotMatch(page, /<style(?:\s|>)/iu);
  const scripts = [...page.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/giu)];
  assert.ok(scripts.length > 0);
  for (const [, attributes, contents] of scripts) {
    assert.match(attributes, /\bsrc="\.\/[a-z0-9-]+\.js"/iu);
    assert.equal(contents.trim(), '');
  }
  assert.match(page, /class="icon-sprite"/u);
  assert.match(page, /releases\/latest/u);
  assert.equal((page.match(/\/releases\/download\/v[^\/"]+\/KTGameBooster-[^"]+/gu) ?? []).length, 6);
});
