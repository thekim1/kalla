import { expect, test, type Page } from '@playwright/test'
import { getJson, login, ready, scan } from '../helpers'

// Platform → Health (proposal health-page; K-1) on the running stack: every .NET service writes its heartbeat every 30 s.

const themes = ['light', 'dark', 'lumen'] as const
const themeStorageKey = 'ume-theme'
const services = ['kalla-api', 'kalla-admin', 'kalla-worker']

interface Part { id: string; service: string; state: string; version: string | null; instances: { checks: unknown[] }[] }

async function live(page: Page): Promise<Part[]> {
  const health = await getJson(page, '/api/platform/health')
  return (health.parts as Part[]).filter(p => services.includes(p.service) && p.state !== 'silent')
}

test.afterEach(async ({ page }) => { await page.close() })

test('every service reports in within a minute with its version and checks, and the page passes axe at three widths (K-1)', async ({ page }) => {
  await login(page, 'rag-platform-admin')
  await expect.poll(async () => {
    const parts = await live(page)
    return services.filter(s => parts.some(p => p.service === s && p.version && p.instances.some(i => i.checks.length > 0)))
  }, { message: 'a live row with a version and checks for each service', timeout: 60_000, intervals: [5_000] }).toEqual(services)

  await ready(page, '/plattform/health')
  await expect(page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Health', exact: true })).toBeVisible()
  const table = page.getByRole('table', { name: 'Parts of the platform' })
  for (const part of await live(page)) await expect(table.locator(`[data-test="part-${part.id}"]`)).toBeVisible()
  await expect(table.locator('[data-test="part-database:postgres"]')).toBeVisible()
  await expect(page.getByText('Open WebUI and the proxy are not on this page. The host’s monitoring watches them.')).toBeVisible()

  for (const theme of themes) {
    await page.evaluate(([key, value]) => localStorage.setItem(key, value), [themeStorageKey, theme])
    for (const width of [1280, 390, 320]) {
      await page.setViewportSize({ width, height: 900 })
      await ready(page, '/plattform/health')
      await expect(page.locator('html')).toHaveAttribute('data-theme', theme)
      await scan(page, `health ${theme} ${width}px`)
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      expect.soft(overflow, `${width}px: /plattform/health`).toBe(false)
    }
  }

  // The keyboard: a part's instances open from their summary.
  await page.setViewportSize({ width: 1280, height: 900 })
  await ready(page, '/plattform/health')
  const summary = page.locator('[data-test^="instances-kalla_api"] summary').first()
  await summary.focus()
  await page.keyboard.press('Enter')
  await expect(page.locator('[data-test^="instances-kalla_api"]').first()).toHaveAttribute('open', '')
  await scan(page, 'health with a part’s instances open')
})

test('a department admin has no Health in the menu, No access at its address and a 403 from the API (K-1)', async ({ page }) => {
  await login(page, 'rag-department-admin')
  await ready(page, '/')
  await expect(page.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: 'Health', exact: true })).toHaveCount(0)
  await ready(page, '/plattform/health')
  await expect(page.locator('#page-title')).toHaveText('No access')
  const response = await page.request.get('/api/platform/health')
  expect(response.status()).toBe(403)
})
