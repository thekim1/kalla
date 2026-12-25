import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { useAuthStore } from '@/stores/auth'
import { bffUser } from '@/test/fixtures'
import BrandMark from './BrandMark.vue'
import { KALLA_MARK } from './kallaMark'

function mark(logoUrl: string | null | undefined, size?: 'sm' | 'md' | 'lg') {
  const auth = useAuthStore()
  auth.user = bffUser({ logoUrl })
  return { wrapper: mount(BrandMark, { props: size ? { size } : {} }), auth }
}

describe('the brand mark: the gateway organisation logo, else Källa\'s own', () => {
  it('shows the logo kalla-admin serves when the gateway has one', () => {
    const { wrapper } = mark('/bff/branding/logo?v=abc')
    const img = wrapper.get('[data-test=brand-logo]')
    expect(img.attributes('src')).toBe('/bff/branding/logo?v=abc')
    expect(img.attributes('alt')).toBe('')
    expect(img.classes()).toContain('h-9')
    expect(img.classes()).toContain('w-auto') // a wide wordmark keeps its shape
    expect(wrapper.find('[data-test=brand-icon]').exists()).toBe(false)
  })

  it('shows Källa\'s mark without a logo, or from a gateway that does not offer one', () => {
    for (const logoUrl of [null, undefined]) {
      const { wrapper } = mark(logoUrl)
      expect(wrapper.find('[data-test=brand-logo]').exists()).toBe(false)
      expect(wrapper.get('[data-test=brand-icon]').attributes('aria-hidden')).toBe('true')
    }
  })

  it('draws the mark in the colour of the text around it, in every size', () => {
    for (const [size, height] of [['sm', 'h-6'], ['md', 'h-9'], ['lg', 'h-11']] as const) {
      const icon = mark(null, size).wrapper.get('svg[data-test=brand-icon]')
      expect(icon.classes()).toContain(height)
      expect(icon.classes().filter(c => c.startsWith('text-'))).toEqual([]) // a colour of its own would stay in high contrast
      expect(icon.attributes('fill')).toBe('currentColor')
      expect(icon.get('path').attributes('d')).toBe(KALLA_MARK)
    }
  })

  it('falls back to Källa\'s mark when the logo does not load, and tries a new one again', async () => {
    const { wrapper, auth } = mark('/bff/branding/logo?v=abc', 'lg')
    await wrapper.get('[data-test=brand-logo]').trigger('error')
    expect(wrapper.find('[data-test=brand-logo]').exists()).toBe(false)
    expect(wrapper.get('[data-test=brand-icon]').classes()).toContain('h-11')

    auth.user = bffUser({ logoUrl: '/bff/branding/logo?v=def' })
    await wrapper.vm.$nextTick()
    expect(wrapper.get('[data-test=brand-logo]').attributes('src')).toBe('/bff/branding/logo?v=def')
  })
})
