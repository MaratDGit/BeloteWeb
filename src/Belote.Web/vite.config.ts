import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// Dev: Vite on :5173 proxies /api (HTTP + WebSocket) to the .NET server on :5301.
// Build: output goes into the server's wwwroot so the server serves the whole app on one port.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'http://localhost:5301', ws: true },
    },
  },
  build: {
    outDir: '../Belote.Server/wwwroot',
    emptyOutDir: true,
  },
})
