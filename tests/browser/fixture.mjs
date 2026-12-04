import { spawn, spawnSync } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve, relative, isAbsolute } from 'node:path';
import { fileURLToPath } from 'node:url';

export const repository = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const configuration = process.env.STAR_TOURS_TEST_CONFIGURATION || 'Debug';
const output = process.env.STAR_TOURS_TEST_OUTPUT || 'bin';
if (isAbsolute(output) || output.split(/[\\/]/).includes('..')) throw Error('Test output must be a relative project subdirectory.');
const dll = project => join(repository, 'src', project, output, configuration, 'net10.0', project + '.dll');

export async function createFixture() {
  for (const project of ['StarTours.Admin', 'StarTours.Web']) {
    if (!existsSync(dll(project))) throw Error('Build StarTours.sln before running browser tests.');
  }
  if (!existsSync(join(repository, 'src/StarTours.Web/wwwroot/index.html'))) throw Error('Build the Angular client before running browser tests.');
  const temporaryRoot = resolve(tmpdir());
  const directory = await mkdtemp(join(temporaryRoot, 'StarTours.Browser-'));
  const database = join(directory, 'game.db');
  let server = null, baseURL = null;
  function admin(...args) {
    // Every CLI operation explicitly targets the disposable database. Never inherit
    // a user's Game__SavePath or fall back to their default save.
    const result = spawnSync('dotnet', [dll('StarTours.Admin'), ...args, '--database', database], {
      cwd: repository, encoding: 'utf8', windowsHide: true, timeout: 30_000,
      env: { ...process.env, Game__SavePath: database }, maxBuffer: 1024 * 1024
    });
    if (result.error) throw result.error;
    if (result.status !== 0) throw Error('Isolated admin command failed: ' + args.slice(0, 2).join(' ') + '\n' + result.stderr);
    // Output can contain test passwords/invites. Keep it in memory, out of logs.
    return result.stdout;
  }
  async function stop() {
    const owned = server; server = null;
    if (!owned || !owned.pid || owned.exitCode !== null || owned.signalCode !== null) return;
    const exited = new Promise(resolve => owned.once('exit', resolve));
    owned.kill();
    let timer;
    try { await Promise.race([exited, new Promise((_, reject) => { timer = setTimeout(() => reject(Error('Test host did not stop.')), 10_000); })]); }
    finally { clearTimeout(timer); }
  }
  async function start() {
    if (server) throw Error('The isolated test host is already running.');
    const child = spawn('dotnet', [dll('StarTours.Web'), '--urls', baseURL || 'http://127.0.0.1:0'], {
      cwd: join(repository, 'src/StarTours.Web'), windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'],
      env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', DOTNET_ENVIRONMENT: 'Development', Game__SavePath: database }
    });
    server = child;
    let output = '', timer;
    const address = await new Promise((resolve, reject) => {
      timer = setTimeout(() => reject(Error('Isolated test host startup timed out.')), 20_000);
      const read = data => {
        output = (output + data.toString()).slice(-12_000);
        const listening = output.match(/Now listening on:\s*(http:\/\/127\.0\.0\.1:\d+)/);
        if (listening) resolve(listening[1]);
      };
      child.stdout.on('data', read); child.stderr.on('data', read);
      child.once('error', reject);
      child.once('exit', code => reject(Error('Isolated test host exited during startup (' + code + ').\n' + output)));
    }).finally(() => clearTimeout(timer));
    baseURL = address;
    return address;
  }
  async function close() {
    await stop();
    const target = resolve(directory), within = relative(temporaryRoot, target);
    if (!within || isAbsolute(within) || within.startsWith('..') || !within.startsWith('StarTours.Browser-'))
      throw Error('Refusing to remove an unexpected browser fixture path.');
    await rm(target, { recursive: true, force: true, maxRetries: 3, retryDelay: 200 });
  }
  try { admin('init', '--sectors', '250', '--seed', '1992'); }
  catch (error) { await close(); throw error; }
  return { directory, database, admin, start, stop, close, get baseURL() { return baseURL; } };
}

export function secret(output, label) {
  const value = output.split(/\r?\n/).find(line => line.startsWith(label))?.slice(label.length).trim();
  if (!value) throw Error('The isolated administrator command did not return the expected test credential.');
  return value;
}
