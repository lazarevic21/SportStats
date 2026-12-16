import { defineConfig } from 'vitest/config';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  // Development only: same-origin /api requests go to the local SportStats API, so it needs no CORS.
  server: { proxy: { '/api': 'http://127.0.0.1:5080' } },
  // `vite preview` would inherit server.proxy; keep the proxy out of it.
  preview: { proxy: {} },
  test: { environment: 'jsdom', setupFiles: ['./src/tests/setup.ts'], clearMocks: true },
});
