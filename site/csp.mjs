import { createHash } from 'node:crypto';
import { readFile, readdir, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const configName = 'staticwebapp.config.json';
const header = 'Content-Security-Policy';
const readConfig = async (path) => JSON.parse(await readFile(path, 'utf8'));

/** @returns {import('astro').AstroIntegration} */
export default function contentSecurityPolicy() {
  let apiUrl;
  return {
    name: 'academy-csp',
    hooks: {
      'astro:config:setup': async ({ updateConfig, config, command }) => {
        if (command === 'preview') {
          const { globalHeaders } = await readConfig(new URL(configName, config.outDir));
          updateConfig({ server: { headers: globalHeaders } });
          return;
        }
        updateConfig({
          vite: {
            plugins: [{
              name: 'academy-csp',
              configResolved(resolved) {
                apiUrl = resolved.env.PUBLIC_API_URL;
              },
            }],
          },
        });
      },
      'astro:build:done': async ({ dir }) => {
        // Keep the source policy stable while hashing the exact scripts shipped in dist.
        const dist = fileURLToPath(dir);
        const configPath = resolve(dist, configName);
        const config = await readConfig(configPath);
        const hashes = new Set();
        for (const file of await readdir(dist, { recursive: true })) {
          if (!file.endsWith('.html')) continue;
          const html = await readFile(resolve(dist, file), 'utf8');
          // HTML parsing normalizes line endings before browsers hash script bodies.
          for (const [, attrs, body] of html.replace(/\r\n?/g, '\n').matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/gi)) {
            if (body && !/\bsrc\s*=/i.test(attrs)) {
              hashes.add(`'sha256-${createHash('sha256').update(body).digest('base64')}'`);
            }
          }
        }
        const origin = apiUrl ? new URL(apiUrl).origin : undefined;
        if (origin && !/^https?:\/\//.test(origin)) throw new Error('PUBLIC_API_URL must use HTTP or HTTPS.');
        config.globalHeaders[header] = config.globalHeaders[header]
          .replace(/script-src [^;]+/, (directive) => [directive, ...[...hashes].sort()].join(' '))
          .replace(/connect-src [^;]+/, (directive) => origin && !directive.split(' ').includes(origin) ? `${directive} ${origin}` : directive);
        await writeFile(configPath, `${JSON.stringify(config, null, 2)}\n`);
      },
    },
  };
}
