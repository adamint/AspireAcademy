import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [{
    name: 'catalog',
    configureServer(server) {
      server.middlewares.use('/api/products', (_request, response) => {
        response.setHeader('Content-Type', 'application/json');
        response.end(JSON.stringify([{ id: 1, name: 'Walnut desk organizer', price: 34 }]));
      });
    },
  }],
  server: { strictPort: true },
});
