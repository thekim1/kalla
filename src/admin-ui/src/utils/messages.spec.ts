import { describe, expect, it } from 'vitest'
import raw from '../../../../contracts/admin/v1/error-codes.json?raw'
import { SETUP_COMPLETE_REASONS, SETUP_TEST_REASONS } from '@/setup/setupValues'
import { SOURCE, SOURCE_PAGE } from './labels'
import {
  EMBEDDING_TEST_MESSAGES,
  ERROR_MESSAGES,
  JOB_MESSAGES,
  JOB_MESSAGE_PREFIXES,
  OPENWEBUI_CHECK_MESSAGES,
  SETUP_COMPLETE_MESSAGES,
  SETUP_TEST_MESSAGES,
  embeddingTestMessage,
  formatMessage,
  jobMessage,
  openWebUiCheckMessage,
  setupCompleteMessage,
  setupTestMessage,
} from './messages'

// The exported list of the admin API's error codes (admin design §4.1); CI fails when the UI misses one.
const contract = JSON.parse(raw) as { codes: { code: string; message: string }[] }

describe('error messages', () => {
  it('has a UI text for every error code of the API, and no others', () => {
    expect(Object.keys(ERROR_MESSAGES).sort()).toEqual(contract.codes.map((c) => c.code).sort())
  })

  it('uses the same placeholders as the contract message', () => {
    const names = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort()
    for (const { code, message } of contract.codes) expect(names(ERROR_MESSAGES[code]!), code).toEqual(names(message))
  })

  it('names the source page\'s button as it reads, Fetch now, where a message sends the reader to it (#1271 point 8)', () => {
    expect(ERROR_MESSAGES.run_not_continuable).toContain(`Use ${SOURCE_PAGE.syncNow}.`)
    expect(contract.codes.find((c) => c.code === 'run_not_continuable')!.message).toContain(`Use ${SOURCE_PAGE.syncNow}.`)
    for (const text of [...Object.values(ERROR_MESSAGES), ...contract.codes.map((c) => c.message)]) expect(text).not.toContain('Sync now')
  })

  it('fills placeholders and drops missing ones', () => {
    expect(formatMessage('Rule ({constraint}).', { constraint: 'CK_X' })).toBe('Rule (CK_X).')
    expect(formatMessage('Rule ({constraint}).')).toBe('Rule ().')
  })
})

describe('worker messages', () => {
  it('gives a code built at run time the text of its longest prefix, naming the code', () => {
    expect(jobMessage('gateway.http_502')).toBe(`${JOB_MESSAGE_PREFIXES['gateway.http_']} (gateway.http_502)`)
    expect(jobMessage('gateway.model_not_allowed')).toBe(`${JOB_MESSAGE_PREFIXES['gateway.']} (gateway.model_not_allowed)`)
    expect(jobMessage('parser.ner_busy')).toBe(`${JOB_MESSAGE_PREFIXES['parser.ner_']} (parser.ner_busy)`)
    expect(jobMessage('gateway.timeout')).toBe(JOB_MESSAGES['gateway.timeout'])
  })

  it('tells why a page can come out empty', () => {
    expect(jobMessage('parse.empty')).toContain('JavaScript')
  })

  it('names the ready-selector field by its label where the setting is the cause', () => {
    for (const code of ['render.bad_selector', 'render.selector_not_found', 'render.mostly_empty', 'render.empty'])
      expect(jobMessage(code), code).toContain(`“${SOURCE.readySelector}”`)
  })
})

describe('embedding profile test messages', () => {
  const profile = { gatewayModel: 'text-embedding-3-large', dimensions: 1024, maxResidency: 'Eu' }

  it('says each refusal in plain words with the fix on the gateway side', () => {
    expect(embeddingTestMessage({ ok: false, error: 'model_not_allowed' }, profile)).toBe(
      "The AI gateway key of this residency may not use text-embedding-3-large. In the gateway, add the model to the key's allowed models, or choose a model the key may use.",
    )
    expect(embeddingTestMessage({ ok: false, error: 'max_residency_not_met' }, profile)).toContain(
      'no provider for text-embedding-3-large at or below the residency Eu',
    )
    expect(embeddingTestMessage({ ok: false, error: 'bad_vector', dimensions: 3072, residency: 'Eu' }, profile)).toBe(
      "The AI gateway returned 3072 dimensions, but the profile has 1024. Turn on Send dimensions if the model can shorten its vectors, or set the profile's size to 3072.",
    )
  })

  it('reports a working test with the residency that answered', () => {
    expect(embeddingTestMessage({ ok: true, dimensions: 1024, residency: 'Eu' }, profile)).toBe(
      'The test worked: text-embedding-3-large answered with 1024 dimensions at the residency Eu.',
    )
  })

  it('leaves no placeholder unfilled', () => {
    for (const error of Object.keys(EMBEDDING_TEST_MESSAGES)) {
      const text = embeddingTestMessage({ ok: error === 'ok', error, dimensions: 768, residency: 'Eu' }, profile)
      expect(text).not.toMatch(/\{\w+\}/)
    }
  })
})

describe('setup wizard messages (identity design §19)', () => {
  it('has a text for every reason a test sign-in ends with, and no others', () => {
    expect(Object.keys(SETUP_TEST_MESSAGES).sort()).toEqual([...SETUP_TEST_REASONS].sort())
  })

  it('has a text for every reason a completion is refused, and no others', () => {
    expect(Object.keys(SETUP_COMPLETE_MESSAGES).sort()).toEqual([...SETUP_COMPLETE_REASONS].sort())
  })

  it('covers Open WebUI\'s check reasons, and words only known reasons its own way', () => {
    for (const reason of ['provider_url_invalid', 'client_refused', 'client_unverified']) expect(SETUP_TEST_REASONS).toContain(reason)
    expect(SETUP_COMPLETE_REASONS).toContain('admin_test_required')
    const known: string[] = [...SETUP_TEST_REASONS, ...SETUP_COMPLETE_REASONS]
    for (const reason of Object.keys(OPENWEBUI_CHECK_MESSAGES)) expect(known).toContain(reason)
    expect(openWebUiCheckMessage('not_discovery')).toBe(OPENWEBUI_CHECK_MESSAGES.not_discovery)
    expect(openWebUiCheckMessage('client_refused')).toBe(SETUP_TEST_MESSAGES.client_refused)
    expect(openWebUiCheckMessage('admin_test_required')).toBe(SETUP_COMPLETE_MESSAGES.admin_test_required)
  })
})

describe('unknown codes', () => {
  const embeddingTest = (error: string) => embeddingTestMessage({ ok: false, error }, { gatewayModel: 'text-embedding-3-large', dimensions: 1024, maxResidency: 'Eu' })

  it.each([
    ['a worker code', jobMessage, 'robots.ok', JOB_MESSAGES['robots.ok'], 'new.code'],
    ['an embedding test code', embeddingTest, 'gateway_unavailable', EMBEDDING_TEST_MESSAGES.gateway_unavailable, 'quota_exceeded'],
    ['a test sign-in reason', setupTestMessage, 'token_refused', SETUP_TEST_MESSAGES.token_refused, 'new_reason'],
    ['a completion reason', setupCompleteMessage, 'values_changed', SETUP_COMPLETE_MESSAGES.values_changed, 'new_reason'],
  ])('gives %s its text, and names an unknown one in a generic text', (_, message, known, text, unknown) => {
    expect(message(known)).toBe(text)
    expect(message(unknown)).toContain(`(${unknown})`)
  })
})
