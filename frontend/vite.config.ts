import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const api = 'http://localhost:5090';

// In development the API runs separately; proxying keeps everything same-origin, so the
// SameSite=Strict refresh cookie works without CORS.
export default defineConfig({
  plugins: [react()],
  build: {
    rollupOptions: {
      output: {
        manualChunks: {
          react: ['react', 'react-dom', 'react-router-dom'],
          query: ['@tanstack/react-query'],
        },
      },
    },
  },
  server: {
    port: 5173,
    proxy: { '/api': api, '/openapi': api, '/scalar': api, '/health': api },
  },
});
