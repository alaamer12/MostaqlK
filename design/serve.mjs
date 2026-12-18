import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoResourcesDir = path.resolve(__dirname, '..', 'packages', 'MostaqlK.Maui.Shared', 'Resources');
const portArgIdx = process.argv.indexOf('--port');
const PORT = Number(
  (portArgIdx !== -1 && process.argv[portArgIdx + 1]) || process.env.PORT || 8123
);

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.mjs': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.md': 'text/markdown; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
};

function resolveSafeStaticPath(relPath) {
  for (const prefix of ['/packages/MostaqlK.Maui.Shared/Resources/', '/apps/desktop/Resources/']) {
    if (relPath.startsWith(prefix)) {
      const sub = relPath.slice(prefix.length);
      const candidate = path.resolve(repoResourcesDir, sub);
      return candidate.startsWith(repoResourcesDir + path.sep) ? candidate : null;
    }
  }
  const candidate = path.resolve(__dirname, '.' + relPath);
  if (candidate === __dirname || candidate.startsWith(__dirname + path.sep)) {
    return candidate;
  }
  return null;
}

const server = http.createServer((req, res) => {
  const rawUrl = (req.url || '/').split('?')[0];
  let relPath = decodeURIComponent(rawUrl);
  if (relPath === '/') relPath = '/index.html';

  const resolved = resolveSafeStaticPath(relPath);
  if (!resolved) {
    res.writeHead(403, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end('Forbidden');
    return;
  }

  let filePath = resolved;
  if (fs.existsSync(filePath) && fs.statSync(filePath).isDirectory()) {
    filePath = path.join(filePath, 'index.html');
  }

  if (!fs.existsSync(filePath) || !fs.statSync(filePath).isFile()) {
    res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end('Not found: ' + relPath);
    return;
  }

  const ext = path.extname(filePath).toLowerCase();
  res.writeHead(200, {
    'Content-Type': MIME_TYPES[ext] || 'application/octet-stream',
    'Cache-Control': 'no-cache',
  });
  fs.createReadStream(filePath).pipe(res);
});

server.listen(PORT, '127.0.0.1', () => {
  console.log(`MostaqlK Design Studio listening at http://127.0.0.1:${PORT}/`);
});
