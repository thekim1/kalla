import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { PreviewProfileFallback, PreviewSiteProfile, StagePreviewResult } from '@/api/types'
import PreviewResult from './PreviewResult.vue'

const result: StagePreviewResult = {
  expiresAt: '2026-11-03T10:00:00Z',
  documents: [
    {
      documentId: 'doc1',
      stages: [
        { stage: 'parse', state: 'succeeded', output: 'previews/j/0/parse.json' },
        { stage: 'personal-data', state: 'succeeded', output: 'previews/j/0/personal-data.json', estimatedCostUsd: 0.0012 },
      ],
    },
  ],
}

describe('Preview (admin design §6.4)', () => {
  it('shows a document without a site profile at its last stage: the personal-data counts and the state the set would get', async () => {
    const output = vi.spyOn(api.previews, 'output').mockResolvedValue({
      stage: 'personal-data', truncated: false,
      value: { counts: { personnummer: 0, email: 2, phone: 1, ner: 'skipped' }, typesFired: ['email'], state: 'held' },
    })
    const wrapper = mount(PreviewResult, { props: { jobId: 'j', result } })
    await flushPromises()

    expect(output).toHaveBeenCalledWith('j', 0, 'personal-data')
    const text = wrapper.text()
    expect(text).not.toContain('Before / After')
    expect(text).toContain('State in the knowledge base: Kept out of the search')
    expect(text).toContain('Email addresses2Makes the document flagged')
    expect(text).toContain('Phone numbers1')
    expect(text).not.toContain('Personal identity numbers')
    expect(text).toContain('US$')
  })

  it('shows in the stage strip how the page was fetched (connectors design §8.1)', async () => {
    vi.spyOn(api.previews, 'output').mockResolvedValue({ stage: 'parse', truncated: false, value: { blocks: [] } })
    const fetched = (fetchMode: string): StagePreviewResult => ({
      ...result,
      documents: [{ url: 'https://app.example.se/', stages: [{ stage: 'fetch', state: 'succeeded', facts: { fetchMode } }, result.documents[0]!.stages[0]!] }],
    })
    const browser = mount(PreviewResult, { props: { jobId: 'j', result: fetched('browser') } })
    await flushPromises()
    expect(browser.get('[data-test=fetch-mode]').text()).toBe('· in a browser')
    const http = mount(PreviewResult, { props: { jobId: 'j', result: fetched('http') } })
    await flushPromises()
    expect(http.get('[data-test=fetch-mode]').text()).toBe('· over HTTP')
    const upload = mount(PreviewResult, { props: { jobId: 'j', result } })
    await flushPromises()
    expect(upload.find('[data-test=fetch-mode]').exists()).toBe(false)
  })

  it('says that the page is a sign-in page and names its host', async () => {
    const wrapper = mount(PreviewResult, { props: { jobId: 'j', result: {
      ...result,
      documents: [{
        url: 'https://www.example.se/',
        stages: [{ stage: 'fetch', state: 'failed', error: 'http.sign_in_page', facts: { signInHost: 'id.example.se' } }, { stage: 'parse', state: 'skipped' }],
      }],
    } } })
    await flushPromises()
    expect(wrapper.text()).toContain('Sign-in page found')
    expect(wrapper.text()).not.toContain('sign_in_page')
    expect(wrapper.get('[data-test=sign-in-host]').text()).toBe('The sign-in page is on id.example.se')
  })

  it('says where the site profile comes from: learned by this preview, applied, or a preset with the reason nothing was learned', async () => {
    vi.spyOn(api.previews, 'output').mockResolvedValue({ stage: 'parse', truncated: false, value: { blocks: [] } })
    const lines = async (siteProfile: Partial<PreviewSiteProfile>) => {
      const document = { ...result.documents[0]!, siteProfile: { host: 'www.example.se', before: 'b', after: 'a', origin: 'preset' as const, ...siteProfile } }
      const wrapper = mount(PreviewResult, { props: { jobId: 'j', result: { ...result, documents: [document] } } })
      await flushPromises()
      const fallback = wrapper.find('[data-test=site-profile-fallback]')
      return [wrapper.get('[data-test=site-profile]').text(), fallback.exists() ? fallback.text() : null]
    }

    expect(await lines({ origin: 'learned', notStored: true, sampledPages: 40 }))
      .toEqual(['Site profile for www.example.se: Learned from 40 sampled pages; saved when the source first fetches', null])
    expect(await lines({ origin: 'learned', siteProfileVersionId: 'v1' })).toEqual(['Site profile for www.example.se: learned by Källa', null])
    expect(await lines({ origin: 'manual', siteProfileVersionId: 'v1' })).toEqual(['Site profile for www.example.se: own profile', null])
    expect(await lines({ presetId: 'sitevision' })).toEqual(['Site profile for www.example.se: the preset sitevision', null])
    const reasons: [PreviewProfileFallback, string][] = [
      ['time', 'there was too little time to read enough of its pages.'], ['pages', 'fewer than ten of its pages could be read.'],
      ['off', 'learning is switched off here.'], ['listing', 'its robots.txt or a sitemap could not be read, so too few pages were found.'],
      ['other-host', 'the page is on a different website from the start addresses.'], ['error', 'something went wrong while learning. Run the preview again.'],
    ]
    for (const [fallback, reason] of reasons) {
      expect(await lines({ presetId: 'sitevision', fallback }))
        .toEqual(['Site profile for www.example.se: the preset sitevision', `No profile was learned for the website: ${reason}`])
    }
  })

  it('says the preview has expired when its outputs are gone (404 after 24 h)', async () => {
    vi.spyOn(api.previews, 'output').mockRejectedValue(new ApiError(404, 'GET', null))
    const wrapper = mount(PreviewResult, { props: { jobId: 'j', result } })
    await flushPromises()
    expect(wrapper.text()).toContain('The preview no longer exists (it is kept for 24 hours). Run it again.')
  })
})
