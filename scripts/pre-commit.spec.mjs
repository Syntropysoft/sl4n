// chasis-kit v19
/**
 * Tests de las redes del pre-commit — `.githooks/chasis-pre-commit` — con `node:test`, contra un
 * repo Git efímero con un `scripts/chasis-check.mjs` STUB que sale con el código que el caso pida.
 * Lo que se prueba son las redes, no el gate: ¿se disparan cuando deben, y traducen bien
 * 0 / 1 / 2 a "pasa" / "bloquea" / "avisa y pasa"?
 *
 *   node --test scripts/pre-commit.spec.mjs
 *
 * Existe porque el hook era la única pieza del kit sin spec, y por eso M2 (análisis 2026-10-17)
 * vivió meses: la red 1 filtraba por `.claude/|.githooks/|scripts/` y en un repo Cursor-only
 * `chasis-check` nunca corría desde el hook. Se reprodujo a mano con un stub que siempre bloquea
 * (el commit PASÓ) y se arregló en v16; el caso 1 es esa reproducción, ya permanente.
 *
 * v19: las redes viven en `chasis-pre-commit`, un archivo propio que cualquier hook invoca, y el
 * fixture las llama desde un hook AJENO sintético. Antes el spec copiaba `.githooks/pre-commit`
 * tal cual: en un repo con hook propio (sl4n, 2026-12-04: `source _gate.sh` + `dotnet build`) daba
 * 7/7 en rojo por razones ajenas a las redes, y la receta tenía que mandar no copiarlo. Ahora no
 * depende de cuál sea el `pre-commit` del destino; sólo el caso 12 mira el del kit, y se saltea
 * —diciéndolo— cuando el destino tiene el suyo.
 */
import { test, describe, after } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync, spawnSync } from 'node:child_process';

const REPO_ROOT = path.resolve(import.meta.dirname, '..');
const REDES = path.join(REPO_ROOT, '.githooks', 'chasis-pre-commit');
const HOOK_KIT = path.join(REPO_ROOT, '.githooks', 'pre-commit');

// ¿El `.githooks/pre-commit` de este repo es el del kit (delega en las redes) o uno propio?
const hookDelKit = fs.existsSync(HOOK_KIT)
  && /chasis-kit v\d+/.test(fs.readFileSync(HOOK_KIT, 'utf8'))
  && fs.readFileSync(HOOK_KIT, 'utf8').includes('chasis-pre-commit');

// Un hook de repo que NO es del kit: estricto (bash -euo pipefail), llama a las redes y después
// hace lo suyo — lo que haría un gate de build. Deja marca para ver si siguió.
function hookAjeno(argsRedes) {
  return [
    '#!/usr/bin/env bash',
    'set -euo pipefail',
    'root="$(git rev-parse --show-toplevel)"',
    `"$root/.githooks/chasis-pre-commit"${argsRedes ? ' ' + argsRedes : ''}`,
    'echo "HOOK AJENO siguio" >&2',
    '',
  ].join('\n');
}

const tempDirs = [];
after(() => {
  for (const d of tempDirs) fs.rmSync(d, { recursive: true, force: true });
});

const GIT_CFG = ['-c', 'commit.gpgsign=false', '-c', 'user.email=fixture@convertix.local', '-c', 'user.name=fixture'];
function git(cwd, args) {
  return execFileSync('git', [...GIT_CFG, ...args], { cwd, stdio: 'pipe', encoding: 'utf8' });
}
function escribir(dir, rel, contenido) {
  const full = path.join(dir, rel);
  fs.mkdirSync(path.dirname(full), { recursive: true });
  fs.writeFileSync(full, contenido);
}

// Repo con las redes del kit, un pre-commit que las invoca y un chasis-check stub que sale
// `codigoStub` y deja su marca. `hook: 'ajeno'` (default) = hook propio del repo que llama a las
// redes con `argsRedes`; `hook: 'kit'` = el `.githooks/pre-commit` del kit tal cual.
function crearFixture({ codigoStub = 1, conDevelop = false, hook = 'ajeno', argsRedes = '' } = {}) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'pre-commit-fixture-'));
  tempDirs.push(dir);
  git(dir, ['init', '-q', '-b', 'main']);
  escribir(dir, 'scripts/chasis-check.mjs', `process.stderr.write("STUB chasis-check corrio\\n"); process.exit(${codigoStub});\n`);
  escribir(dir, 'README.md', 'base\n');
  fs.mkdirSync(path.join(dir, '.githooks'));
  fs.copyFileSync(REDES, path.join(dir, '.githooks/chasis-pre-commit'));
  if (hook === 'kit') fs.copyFileSync(HOOK_KIT, path.join(dir, '.githooks/pre-commit'));
  else escribir(dir, '.githooks/pre-commit', hookAjeno(argsRedes));
  for (const h of ['chasis-pre-commit', 'pre-commit']) fs.chmodSync(path.join(dir, '.githooks', h), 0o755);
  git(dir, ['add', '-A']);
  git(dir, ['commit', '-qm', 'base']);
  if (conDevelop) git(dir, ['branch', 'develop']);
  git(dir, ['config', 'core.hooksPath', '.githooks']);
  return dir;
}

// Intenta commitear `rel` y devuelve si el hook lo dejó pasar y qué dijo.
function commitear(dir, rel, contenido, env = {}) {
  escribir(dir, rel, contenido);
  git(dir, ['add', rel]);
  const r = spawnSync('git', [...GIT_CFG, 'commit', '-qm', `toca ${rel}`], {
    cwd: dir, encoding: 'utf8', env: { ...process.env, ...env },
  });
  return { paso: r.status === 0, err: r.stderr ?? '' };
}

describe('pre-commit — redes del kit (chasis-pre-commit)', () => {
  test('1 · bloquea: sólo .cursor/ stageado dispara chasis-check (M2 — en v8 el commit PASABA)', () => {
    const dir = crearFixture({ codigoStub: 1 });
    const { paso, err } = commitear(dir, '.cursor/rules/zona.mdc', 'regla\n');
    assert.equal(paso, false, err);
    assert.match(err, /STUB chasis-check corrio/);
    assert.match(err, /chasis-check en rojo/);
  });

  test('2 · bloquea: .claude/ stageado dispara chasis-check y un 1 frena el commit', () => {
    const dir = crearFixture({ codigoStub: 1 });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, false, err);
    assert.match(err, /STUB chasis-check corrio/);
  });

  test('3 · pasa con aviso: código 2 del gate es "no pude medir", no "repo roto"', () => {
    const dir = crearFixture({ codigoStub: 2 });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, true, err);
    assert.match(err, /no pudo medir/);
  });

  test('4 · pasa sin correr: un commit que no toca la carpeta del agente no dispara la red 1', () => {
    const dir = crearFixture({ codigoStub: 1 });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n');
    assert.equal(paso, true, err);
    assert.doesNotMatch(err, /STUB chasis-check corrio/);
  });

  test('5 · bloquea: commit sobre main cuando existe develop (la guarda global que el chasis desplaza)', () => {
    const dir = crearFixture({ codigoStub: 0, conDevelop: true });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n');
    assert.equal(paso, false, err);
    assert.match(err, /no commitees sobre 'main'/);
  });

  test('6 · pasa: GIT_ALLOW_MAIN=1 es el bypass explícito del hotfix', () => {
    const dir = crearFixture({ codigoStub: 0, conDevelop: true });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n', { GIT_ALLOW_MAIN: '1' });
    assert.equal(paso, true, err);
  });

  test('7 · pasa: main sin develop no es un flujo de ramas — el hook no opina', () => {
    const dir = crearFixture({ codigoStub: 0 });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n');
    assert.equal(paso, true, err);
  });

  test('8 · bloquea y corta: si una red bloquea, el hook ajeno que la llamó no sigue', () => {
    const dir = crearFixture({ codigoStub: 1 });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, false, err);
    assert.match(err, /chasis-check en rojo/);
    assert.doesNotMatch(err, /HOOK AJENO siguio/);
  });

  test('9 · pasa y sigue: con las redes en verde, el hook ajeno sigue con lo suyo', () => {
    const dir = crearFixture({ codigoStub: 0 });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, true, err);
    assert.match(err, /STUB chasis-check corrio/);
    assert.match(err, /HOOK AJENO siguio/);
  });

  test('10 · pasa: --sin-guarda-de-rama deja la guarda de main al hook que ya tiene la suya', () => {
    const dir = crearFixture({ codigoStub: 0, conDevelop: true, argsRedes: '--sin-guarda-de-rama' });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n');
    assert.equal(paso, true, err);
    assert.doesNotMatch(err, /no commitees sobre/);
  });

  test('11 · bloquea: --sin-guarda-de-rama apaga SÓLO la guarda — las otras redes siguen corriendo', () => {
    const dir = crearFixture({ codigoStub: 1, conDevelop: true, argsRedes: '--sin-guarda-de-rama' });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, false, err);
    assert.match(err, /STUB chasis-check corrio/);
  });

  test('12 · bloquea: un argumento desconocido es un cableado roto, no se ignora', () => {
    const dir = crearFixture({ codigoStub: 0, argsRedes: '--sin-guarda' });
    const { paso, err } = commitear(dir, 'src/index.ts', 'export {}\n');
    assert.equal(paso, false, err);
    assert.match(err, /argumento desconocido/);
  });
});

describe('pre-commit — el hook del kit', () => {
  test('13 · bloquea: el .githooks/pre-commit del kit delega en chasis-pre-commit', {
    skip: hookDelKit ? false : 'este repo tiene su propio .githooks/pre-commit (las redes se prueban igual, arriba)',
  }, () => {
    const dir = crearFixture({ codigoStub: 1, hook: 'kit' });
    const { paso, err } = commitear(dir, '.claude/rules/00-chasis.md', 'regla\n');
    assert.equal(paso, false, err);
    assert.match(err, /STUB chasis-check corrio/);
  });
});
