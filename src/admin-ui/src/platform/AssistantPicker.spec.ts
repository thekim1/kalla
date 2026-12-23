import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { assistantSummary } from '@/test/fixtures'
import AssistantPicker from './AssistantPicker.vue'

describe('The assistants of an app with one key for all its users', () => {
  const assistants = [assistantSummary({ id: 'a1', classification: 'internal', closedHosts: ['intra.example'] }), assistantSummary({ id: 'a2', classification: 'internal' })]
  const picker = (modelValue: string[], withoutUsers: string | null) =>
    mount(AssistantPicker, { props: { modelValue, idPrefix: 'x', assistants, departments: [], ceiling: 'internal', withoutUsers } })

  it('says who gets answers from a website that isn’t open to everyone, once such an assistant is ticked', () => {
    expect(picker(['a1'], 'Reception').get('[data-test=closed-app]').text()).toBe(
      'Reception doesn’t tell Källa who is asking. Everyone who can open Reception can get answers from intra.example, which isn’t open to everyone.')
    expect(picker(['a2'], 'Reception').find('[data-test=closed-app]').exists()).toBe(false)
    expect(picker(['a1'], null).find('[data-test=closed-app]').exists()).toBe(false) // an app whose users Källa knows
  })
})
