import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

const teamsFrameAncestors =
  "frame-ancestors 'self' https://teams.microsoft.com https://*.teams.microsoft.com https://*.skype.com https://*.cloud.microsoft https://*.microsoft365.com https://*.office.com https://*.office365.com"

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    strictPort: true,
    host: true,
    allowedHosts: true,
    cors: true,
    headers: {
      'Content-Security-Policy': teamsFrameAncestors,
    },
    proxy: {
      '/api': {
        target: 'http://localhost:5288',
        changeOrigin: true,
        secure: false,
      },
    },
  },
  preview: {
    port: 5173,
    strictPort: true,
    host: true,
    headers: {
      'Content-Security-Policy': teamsFrameAncestors,
    },
  },
})
