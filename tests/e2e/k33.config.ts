import base from './playwright.config'
import { defineConfig } from '@playwright/test'

// Scratch config for K-33's browser check; never committed.
export default defineConfig({ ...base, projects: [{ name: 'k33', testMatch: /k33-scratch\.spec\.ts/ }] })
