import vue from '@vitejs/plugin-vue';
import type { Plugin } from 'vite';
import { defineConfig } from 'vitest/config';

const platform = 'http://localhost:5180';

/** Answers the API while developing without a platform. Never part of the build. */
const mockServer: Plugin = {
  name: 'gkp-mock-server',
  apply: 'serve',
  async configureServer(server) {
    const { handle } = await server.ssrLoadModule('/mock/server.ts');
    server.middlewares.use(handle);
  },
};

// `pnpm dev` uses the mock server, `pnpm dev:api` forwards to a running platform.
export default defineConfig(({ mode }) => ({
  plugins: [vue(), mode === 'development' && mockServer],
  server: {
    proxy: mode === 'api' ? { '/api': platform, '/auth': platform, '/health': platform } : undefined,
  },
  // The components choose their colours with light-dark(). What Vite writes for older browsers instead
  // loses them, because the scheme is set through a variable.
  build: { cssTarget: ['chrome123', 'edge123', 'firefox120', 'safari17.5'] },
  test: { include: ['src/**/*.test.ts'] },
}));
