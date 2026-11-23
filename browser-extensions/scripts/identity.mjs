import { generateKeyPairSync, createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
export const root = fileURLToPath(new URL('../', import.meta.url));
export function chromiumId(key) {
  return [...createHash('sha256').update(Buffer.from(key, 'base64')).digest().subarray(0, 16)]
    .map(byte => String.fromCharCode(97 + (byte >> 4), 97 + (byte & 15))).join('');
}
export function identity() {
  const value = JSON.parse(readFileSync(path.join(root, 'identity/development.json'), 'utf8'));
  if (chromiumId(value.chromiumPublicKey) !== value.chromiumId || !/^\{[\da-f-]{36}\}$/i.test(value.firefoxId)) throw new Error('Invalid development identity');
  return value;
}
if (process.argv.includes('--init')) {
  const target = path.join(root, 'identity/development.json');
  if (existsSync(target)) throw new Error('Identity already exists; refusing to rotate IDs');
  mkdirSync(path.dirname(target), { recursive: true }); mkdirSync(path.join(root, '.local'), { recursive: true });
  const pair = generateKeyPairSync('rsa', { modulusLength: 2048 });
  const key = pair.publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
  writeFileSync(path.join(root, '.local/development-private.pem'), pair.privateKey.export({ type: 'pkcs8', format: 'pem' }));
  writeFileSync(target, JSON.stringify({ channel: 'development-only', chromiumId: chromiumId(key), chromiumPublicKey: key, firefoxId: '{' + crypto.randomUUID() + '}' }, null, 2) + '\n');
  console.log(JSON.stringify(identity(), null, 2));
}
