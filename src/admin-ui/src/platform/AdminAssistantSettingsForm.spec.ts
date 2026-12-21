import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { api } from '@/api'
import { ApiError } from '@/api/client'
import type { AdminAssistantSettings, GatewayKey, GatewayModel } from '@/api/types'
import { useAdminAssistantStore } from '@/stores/assistant'
import { signedInAs } from '@/test/helpers'
import { ADMIN_ASSISTANT_SETTINGS as L, GATEWAY_KEY, MODEL_AVAILABILITY } from '@/utils/labels'
import { ERROR_MESSAGES, formatMessage } from '@/utils/messages'
import AdminAssistantSettingsForm from './AdminAssistantSettingsForm.vue'

const model = (name: string, extra: Partial<GatewayModel> = {}): GatewayModel =>
  ({ name, kind: 'model', modelKind: 'chat', residencies: ['Eu'], available: true, supportsTools: true, ...extra })

const MODELS: GatewayModel[] = [
  model('fors/tools-eu'),
  model('fors/tools-onprem', { residencies: ['OnPrem'] }),
  model('fors/no-tools', { supportsTools: false }),
  model('fors/embed', { modelKind: 'embedding' }),
  model('fors/not-for-key', { available: false }),
]

const KEY: GatewayKey = {
  id: 'k1', name: 'assistant-key', teamId: 't1', teamName: 'Platform', departmentId: 'd1', status: 'Active', ownerActive: true, expiresAt: null,
  allowedModels: [], allowedResidencies: [], piiPolicy: 'Off', contentGuardPolicy: 'Off', requestsPerMinute: null, tokensPerMinute: null,
  maxConcurrentRequests: null, maxOutputTokens: null, hasSystemPrompt: false, usable: true, selectable: true, reason: null, syncedAt: '2026-12-01T00:00:00Z', usedBy: 0,
}

const OFF: AdminAssistantSettings = {
  model: null, ceiling: null, gatewayKeyId: null, limits: { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05 }, writes: 'off', handbook: 'off', enabled: false,
  version: '7',
}
const ON: AdminAssistantSettings = { ...OFF, model: 'fors/tools-eu', ceiling: 'Eu', enabled: true }

beforeEach(() => {
  signedInAs('rag-platform-admin')
  vi.spyOn(api.gateway, 'models').mockResolvedValue(MODELS)
  vi.spyOn(api.gateway, 'allKeys').mockResolvedValue({ adminUrl: null, departments: [{ id: 'd1', name: 'DoIT', keys: [KEY] }] })
  vi.spyOn(api.gateway, 'keys')
})

async function mountForm(initial: AdminAssistantSettings = OFF) {
  const wrapper = mount(AdminAssistantSettingsForm, { props: { initial: { ...initial } as Record<string, unknown> }, attachTo: document.body })
  await flushPromises()
  return wrapper
}

const radio = (wrapper: VueWrapper, c: string) => wrapper.get(`#admin-assistant-ceiling-${c}`).element as HTMLInputElement
const optionsOf = (wrapper: VueWrapper, id: string) =>
  [...(wrapper.get(`#${id}`).element as HTMLSelectElement).options].map((o) => ({ value: o.value, label: o.text, disabled: o.disabled }))

async function save(wrapper: VueWrapper) {
  await wrapper.get('[data-test=save-bar-save]').trigger('click')
  await flushPromises()
}

async function chooseOn(wrapper: VueWrapper) {
  await wrapper.get('#admin-assistant-model').setValue('fors/tools-eu')
  await wrapper.get('#admin-assistant-ceiling-Eu').setValue(true)
}

describe('Settings, Admin assistant (admin design §18.6, §18.9)', () => {
  it('says the assistant is off and chooses no ceiling while none is saved, with the sentence beside the ceiling', async () => {
    const wrapper = await mountForm()
    expect(wrapper.get('[data-test=admin-assistant-off]').text()).toBe('The assistant is off until a model and a ceiling are chosen.')
    expect(radio(wrapper, 'Eu').checked).toBe(false)
    expect(radio(wrapper, 'OnPrem').checked).toBe(false)
    expect(wrapper.get('[data-test=admin-assistant-ceiling-note]').text())
      .toBe('The assistant sends names, crawled text and usage figures to this model. Choose EU only when your data protection assessment covers it.')
    expect(wrapper.get('[data-test=admin-assistant-ceiling]').attributes('aria-describedby')).toContain('admin-assistant-ceiling-note')
    // Nothing to clear, nothing unsaved.
    expect(wrapper.find('[data-test=admin-assistant-switch-off]').exists()).toBe(false)
    expect(wrapper.find('[data-test=save-bar]').exists()).toBe(false)
  })

  it('has no off line once a model and a ceiling are saved, and shows them', async () => {
    const wrapper = await mountForm({ ...OFF, model: 'fors/tools-eu', ceiling: 'Eu', enabled: true })
    expect(wrapper.find('[data-test=admin-assistant-off]').exists()).toBe(false)
    expect(radio(wrapper, 'Eu').checked).toBe(true)
    expect((wrapper.get('#admin-assistant-model').element as HTMLSelectElement).value).toBe('fors/tools-eu')
  })

  it('offers only chat models with tool support, greys out those the key may not use or the ceiling does not allow', async () => {
    const wrapper = await mountForm()
    expect(optionsOf(wrapper, 'admin-assistant-model')).toEqual([
      { value: '', label: '(none)', disabled: false },
      { value: 'fors/tools-eu', label: 'fors/tools-eu', disabled: false },
      { value: 'fors/tools-onprem', label: 'fors/tools-onprem', disabled: false },
      { value: 'fors/not-for-key', label: `fors/not-for-key — ${MODEL_AVAILABILITY.notAvailable}`, disabled: true },
    ])
    await wrapper.get('#admin-assistant-ceiling-OnPrem').setValue(true)
    expect(optionsOf(wrapper, 'admin-assistant-model')[1]).toEqual({ value: 'fors/tools-eu', label: `fors/tools-eu — ${L.notAtCeiling('On-prem')}`, disabled: true })
  })

  it('names the key whose model list it is once a key is chosen: that key, or the platform\'s while the gateway does not check keys', async () => {
    const listOf = (availableTo: 'key' | 'platform') => MODELS.map((m) => ({ ...m, availableTo }))
    const labelWith = async (availableTo: 'key' | 'platform') => {
      vi.mocked(api.gateway.models).mockResolvedValue(listOf(availableTo))
      const wrapper = await mountForm({ ...ON, gatewayKeyId: 'k1' })
      expect(api.gateway.models).toHaveBeenLastCalledWith(undefined, 'k1')
      const label = optionsOf(wrapper, 'admin-assistant-model').find((o) => o.value === 'fors/not-for-key')!.label
      wrapper.unmount()
      return label
    }
    expect(await labelWith('key')).toBe(`fors/not-for-key — ${MODEL_AVAILABILITY.notAvailableToKey}`)
    expect(await labelWith('platform')).toBe(`fors/not-for-key — ${MODEL_AVAILABILITY.notAvailable}`)
  })

  it('asks for the models as the chosen key, and lists the keys of every department', async () => {
    const wrapper = await mountForm()
    expect(api.gateway.models).toHaveBeenLastCalledWith(undefined, null)
    expect(optionsOf(wrapper, 'admin-assistant-key').map((o) => o.label)).toEqual([L.keyNone, 'assistant-key (DoIT)'])
    // One call for every department's keys, not one per department.
    expect(api.gateway.allKeys).toHaveBeenCalledTimes(1)
    expect(api.gateway.keys).not.toHaveBeenCalled()
    await wrapper.get('#admin-assistant-key').setValue('k1')
    await flushPromises()
    expect(api.gateway.models).toHaveBeenLastCalledWith(undefined, 'k1')
    expect(wrapper.get('[data-test=key-settings]').text()).toContain(GATEWAY_KEY.settings)
  })

  it('lists each department\'s keys under its name from the one call, links the chosen key and marks a saved key that is gone', async () => {
    vi.spyOn(api.gateway, 'allKeys').mockResolvedValue({
      adminUrl: 'https://fors.example',
      departments: [{ id: 'd1', name: 'DoIT', keys: [KEY] }, { id: 'd2', name: 'Skola', keys: [{ ...KEY, id: 'k2', name: 'school-key', departmentId: 'd2' }] }],
    })
    const wrapper = await mountForm({ ...OFF, gatewayKeyId: 'k1' })
    expect(optionsOf(wrapper, 'admin-assistant-key').map((o) => o.label)).toEqual([L.keyNone, 'assistant-key (DoIT)', 'school-key (Skola)'])
    expect(wrapper.get('[data-test=key-link]').attributes('href')).toBe('https://fors.example/keys')
    wrapper.unmount()

    const gone = await mountForm({ ...OFF, gatewayKeyId: 'revoked' })
    expect(gone.find('[data-test=key-gone]').exists()).toBe(true)
    expect(optionsOf(gone, 'admin-assistant-key')[1]).toEqual({ value: 'revoked', label: `revoked — ${GATEWAY_KEY.gone}`, disabled: true })
  })

  it('says no department has a key when the call lists none', async () => {
    vi.spyOn(api.gateway, 'allKeys').mockResolvedValue({ adminUrl: null, departments: [] })
    const wrapper = await mountForm()
    expect(wrapper.get('[data-test=no-keys]').text()).toBe(L.noKeys)
  })

  it('sends the route\'s body with the version, and the store reads the capabilities again', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings').mockResolvedValue({ ...OFF, model: 'fors/tools-eu', ceiling: 'Eu', enabled: true, version: '8' })
    const capabilities = vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: false })
    const store = useAdminAssistantStore()
    await store.loadCapabilities()
    expect(store.enabled).toBe(false)
    capabilities.mockResolvedValue({ enabled: true, model: 'fors/tools-eu', ceiling: 'Eu', tools: [] })

    const wrapper = await mountForm()
    await chooseOn(wrapper)
    await wrapper.get('[data-test=admin-assistant-maxToolCalls]').setValue('12')
    await wrapper.get('[data-test=admin-assistant-maxCostUsd]').setValue('0,1')
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain(L.switchesOn)
    await save(wrapper)

    expect(put).toHaveBeenCalledWith({
      model: 'fors/tools-eu', ceiling: 'Eu', gatewayKeyId: null, limits: { maxToolCalls: 12, maxSeconds: 60, maxCostUsd: 0.1 }, writes: 'off', handbook: 'off', version: '7',
    })
    expect(capabilities).toHaveBeenCalledTimes(2)
    expect(store.enabled).toBe(true)
    expect(wrapper.emitted('saved')).toHaveLength(1)
  })

  it('switches off: clears the model and the ceiling, and saves them empty', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings').mockResolvedValue({ ...OFF, version: '9' })
    const capabilities = vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: false })
    const wrapper = await mountForm({ ...OFF, model: 'fors/tools-eu', ceiling: 'Eu', gatewayKeyId: 'k1', enabled: true, version: '8' })
    await wrapper.get('[data-test=admin-assistant-switch-off]').trigger('click')
    expect(radio(wrapper, 'Eu').checked).toBe(false)
    expect((wrapper.get('#admin-assistant-model').element as HTMLSelectElement).value).toBe('')
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain(L.switchesOff)
    await save(wrapper)
    expect(put).toHaveBeenCalledWith({
      model: '', ceiling: '', gatewayKeyId: 'k1', limits: { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05 }, writes: 'off', handbook: 'off', version: '8',
    })
    expect(capabilities).toHaveBeenCalled()
  })

  it('checks the limits against their hard caps before sending', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings')
    const wrapper = await mountForm()
    await wrapper.get('[data-test=admin-assistant-maxToolCalls]').setValue('21')
    await wrapper.get('[data-test=admin-assistant-maxSeconds]').setValue('2.5')
    await wrapper.get('[data-test=admin-assistant-maxCostUsd]').setValue('0.26')
    await save(wrapper)
    expect(put).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain(L.wholeNumber(20))
    expect(wrapper.text()).toContain(L.wholeNumber(120))
    expect(wrapper.text()).toContain(L.costRange)
    expect(wrapper.get('#admin-assistant-maxToolCalls').attributes('aria-invalid')).toBe('true')
  })

  const writesSwitch = (wrapper: VueWrapper) => wrapper.get('#admin-assistant-writes')

  it('has no Writes switch while the assistant is off, and shows it, off, once a model and a ceiling are chosen', async () => {
    const wrapper = await mountForm()
    expect(wrapper.find('[data-test=admin-assistant-writes]').exists()).toBe(false)
    expect(wrapper.find('#admin-assistant-writes').exists()).toBe(false)
    await wrapper.get('#admin-assistant-model').setValue('fors/tools-eu')
    expect(wrapper.find('#admin-assistant-writes').exists()).toBe(false) // a model alone is not on
    await wrapper.get('#admin-assistant-ceiling-Eu').setValue(true)

    const button = writesSwitch(wrapper)
    expect(button.attributes('role')).toBe('switch')
    expect(button.attributes('aria-checked')).toBe('false')
    expect(wrapper.get(`#${button.attributes('aria-labelledby')}`).text()).toBe(L.writes)
    expect(wrapper.get(`#${button.attributes('aria-describedby')}`).text())
      .toBe('The assistant can then propose changes; each one is shown first and runs only when the person confirms it, as that person.')
    expect(wrapper.get('[data-test=admin-assistant-writes-note]').text()).toBe(L.writesNote)
  })

  it('sends writes off when the switch is left off, and on when it is switched on', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings').mockResolvedValue({ ...ON, version: '9' })
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: true })

    const left = await mountForm(ON)
    expect(writesSwitch(left).attributes('aria-checked')).toBe('false')
    await left.get('[data-test=admin-assistant-maxSeconds]').setValue('30')
    await save(left)
    expect(put).toHaveBeenLastCalledWith(expect.objectContaining({ writes: 'off', limits: { maxToolCalls: 8, maxSeconds: 30, maxCostUsd: 0.05 } }))
    left.unmount()

    const switched = await mountForm(ON)
    await writesSwitch(switched).trigger('click')
    expect(writesSwitch(switched).attributes('aria-checked')).toBe('true')
    expect(switched.get('[data-test=save-bar-consequence]').text()).toContain(L.writesSwitchOn)
    await save(switched)
    expect(put).toHaveBeenLastCalledWith({
      model: 'fors/tools-eu', ceiling: 'Eu', gatewayKeyId: null, limits: { maxToolCalls: 8, maxSeconds: 60, maxCostUsd: 0.05 }, writes: 'on', handbook: 'off', version: '7',
    })
    switched.unmount()
  })

  it('shows writes on as saved, sends off when switched off, and never sends on while the assistant is switched off', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings').mockResolvedValue({ ...OFF, version: '9' })
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: false })

    const off = await mountForm({ ...ON, writes: 'on' })
    expect(writesSwitch(off).attributes('aria-checked')).toBe('true')
    await writesSwitch(off).trigger('click')
    expect(off.get('[data-test=save-bar-consequence]').text()).toContain(L.writesSwitchOff)
    await save(off)
    expect(put).toHaveBeenLastCalledWith(expect.objectContaining({ model: 'fors/tools-eu', writes: 'off' }))
    off.unmount()

    const cleared = await mountForm({ ...ON, writes: 'on' })
    await cleared.get('[data-test=admin-assistant-switch-off]').trigger('click')
    expect(cleared.find('#admin-assistant-writes').exists()).toBe(false)
    await save(cleared)
    expect(put).toHaveBeenLastCalledWith(expect.objectContaining({ model: '', ceiling: '', writes: 'off' }))
    cleared.unmount()
  })

  const refused = (status: number, problem: Record<string, unknown>) => new ApiError(status, 'PUT', problem)

  it.each([
    ['model_no_tools', { model: 'fors/tools-eu' }, 'admin-assistant-model'],
    ['settings_model_residency', { model: 'fors/tools-eu', setting: 'Settings.AdminAssistant.Model', kind: 'chat', ceiling: 'OnPrem' }, 'admin-assistant-model'],
    ['model_not_listed', { model: 'fors/tools-eu', ceiling: 'Eu' }, 'admin-assistant-model'],
    ['gateway_key_invalid', { key: 'assistant-key', reason: 'revoked' }, 'admin-assistant-key'],
    ['gateway_key_residency', { key: 'assistant-key', ceiling: 'Eu' }, 'admin-assistant-key'],
    ['gateway_key_model', { key: 'assistant-key' }, 'admin-assistant-key'],
  ])('shows the refusal %s on its field', async (code, params, id) => {
    vi.spyOn(api.adminAssistant, 'saveSettings').mockRejectedValue(refused(409, { code, params }))
    const wrapper = await mountForm()
    await chooseOn(wrapper)
    await save(wrapper)
    expect(wrapper.get(`#${id}-err`).text()).toContain(formatMessage(ERROR_MESSAGES[code]!, params))
    expect(wrapper.get(`#${id}`).attributes('aria-invalid')).toBe('true')
  })

  it.each([
    ['ceiling', '#admin-assistant-ceiling-error'],
    ['limits.maxToolCalls', '#admin-assistant-maxToolCalls-err'],
    ['limits.maxSeconds', '#admin-assistant-maxSeconds-err'],
    ['limits.maxCostUsd', '#admin-assistant-maxCostUsd-err'],
  ])('shows the server\'s invalid_value for %s on its field', async (field, selector) => {
    vi.spyOn(api.adminAssistant, 'saveSettings').mockRejectedValue(refused(400, {
      errors: { [field]: ['The field is out of range.'] }, errorCodes: { [field]: [{ code: 'invalid_value' }] },
    }))
    const wrapper = await mountForm()
    await chooseOn(wrapper)
    await save(wrapper)
    expect(wrapper.get(selector).text()).toContain(ERROR_MESSAGES.invalid_value)
  })

  it('shows a refusal of no field above the save bar', async () => {
    vi.spyOn(api.adminAssistant, 'saveSettings').mockRejectedValue(refused(409, { code: 'concurrent_change' }))
    const wrapper = await mountForm()
    await chooseOn(wrapper)
    await save(wrapper)
    expect(wrapper.get('[role=alert]').text()).toContain(ERROR_MESSAGES.concurrent_change)
  })

  const handbookSwitch = (wrapper: VueWrapper) => wrapper.get('#admin-assistant-handbook')

  it('shows the Handbook switch with the assistant off too, and sends handbook on when it is switched on', async () => {
    const put = vi.spyOn(api.adminAssistant, 'saveSettings').mockResolvedValue({ ...OFF, handbook: 'on', version: '9' })
    vi.spyOn(api.adminAssistant, 'capabilities').mockResolvedValue({ enabled: false })
    const wrapper = await mountForm()
    const button = handbookSwitch(wrapper)
    expect(button.attributes('role')).toBe('switch')
    expect(button.attributes('aria-checked')).toBe('false')
    expect(wrapper.get(`#${button.attributes('aria-labelledby')}`).text()).toBe(L.handbook)
    expect(wrapper.get('[data-test=admin-assistant-handbook-note]').text()).toBe(L.handbookNote)
    await button.trigger('click')
    expect(wrapper.get('[data-test=save-bar-consequence]').text()).toContain(L.handbookSwitchOn)
    await save(wrapper)
    expect(put).toHaveBeenLastCalledWith(expect.objectContaining({ handbook: 'on', writes: 'off' }))
  })

  it('reads a saved handbook on as on, a saved off as off, and a missing one as on (the default, admin §19.1)', async () => {
    const on = await mountForm({ ...OFF, handbook: 'on' })
    expect(handbookSwitch(on).attributes('aria-checked')).toBe('true')
    on.unmount()
    const off = await mountForm({ ...OFF, handbook: 'off' })
    expect(handbookSwitch(off).attributes('aria-checked')).toBe('false')
    off.unmount()
    const missing = await mountForm({ ...OFF, handbook: undefined } as unknown as AdminAssistantSettings)
    expect(handbookSwitch(missing).attributes('aria-checked')).toBe('true')
  })
})
