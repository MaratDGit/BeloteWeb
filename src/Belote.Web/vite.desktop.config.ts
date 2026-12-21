import { defineConfig } from 'vite'

// The desktop bot of the agent: the site's commentary (liveCommentary.ts) as one classic script for the agent's JavaScript
// engine (Jint), built into tools/Belote.Agent/Bot and embedded in the agent's exe (`npm run build:desktop`).
export default defineConfig({
  publicDir: false,
  build: {
    outDir: '../../tools/Belote.Agent/Bot',
    emptyOutDir: true,
    minify: true,
    target: 'es2020',
    lib: { entry: 'src/desktop/commentary.ts', formats: ['iife'], name: 'beloteCommentaryBundle', fileName: () => 'bot-commentary.js' },
  },
})
