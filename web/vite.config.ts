import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// The Gateway serves the output. Its Content-Security-Policy allows only files from its own origin, so nothing is inlined.
export default defineConfig({
  plugins: [react()],
  build: { assetsInlineLimit: 0, sourcemap: false },
  // Only these folders are readable by the dev server, not the whole repository.
  server: { fs: { allow: ['.', '../packages'] } },
});
