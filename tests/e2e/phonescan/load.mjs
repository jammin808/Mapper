// A test package from this folder's node_modules (npm ci), or else from the machine's global packages.
import { execSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { join } from 'node:path';

/** @param {string} name */
export async function load(name) {
  try {
    return await import(name);
  } catch {
    // Required, not imported: Node guesses a CommonJS package's names when it is imported, and Playwright's come out wrong.
    const root = execSync('npm root -g', { encoding: 'utf8' }).trim();
    return createRequire(join(root, 'noop.js'))(name);
  }
}
