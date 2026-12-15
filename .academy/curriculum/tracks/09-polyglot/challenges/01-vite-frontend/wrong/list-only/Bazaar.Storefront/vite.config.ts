import { defineConfig } from 'vite';

const api = process.env.services__api__http__0;

export default defineConfig({
  server: {
    strictPort: true,
    proxy: api ? {
      '/api/': {
        target: api,
        changeOrigin: true,
        rewrite: (path) => path === '/api/products' ? '/products' : path,
      },
    } : undefined,
  },
});
