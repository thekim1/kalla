<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '@/api'
import type { Department, Level, ToolServer, ToolServerRequest } from '@/api/types'
import CheckField from '@/components/ui/CheckField.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextAreaField from '@/components/ui/TextAreaField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useFormErrors } from '@/composables/useFormErrors'
import { COMMON, LEVEL_LABEL, RESIDENCY_LABEL, TOOL_SERVERS as L } from '@/utils/labels'

// Register or edit a tool server (tools design §4.4's registration row, §5.3; V22), platform admins only: name, the prefix
// models see, the address, the token scope, the two levels, residency, third-party text, the owner department and the system
// owners. The API checks the address against the mcp network and the clearance against the residency.
const props = defineProps<{ open: boolean; server?: ToolServer | null }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'saved', server: ToolServer): void }>()

const LEVELS: Level[] = ['public', 'internal', 'sensitive']
const RESIDENCIES = ['OnPrem', 'Eu', 'External']
const departments = ref<Department[]>([])
const name = ref('')
const slug = ref('')
const url = ref('')
const scope = ref('')
const clearance = ref<string>('internal')
const resultLevel = ref<string>('internal')
const residency = ref('OnPrem')
const thirdParty = ref(true)
const ownerDepartmentId = ref('')
const owners = ref('')
const active = ref(true)
const saving = ref(false)
const form = useFormErrors({
  name: 'ts-name', slug: 'ts-slug', url: 'ts-url', scope: 'ts-scope', clearance: 'ts-clearance', resultClassification: 'ts-result',
  residency: 'ts-residency', ownerDepartmentId: 'ts-owner', systemOwnerSubjects: 'ts-owners',
})
const editing = computed(() => !!props.server)
const levelOptions = LEVELS.map((l) => ({ value: l, label: LEVEL_LABEL[l] }))
const residencyOptions = RESIDENCIES.map((r) => ({ value: r, label: RESIDENCY_LABEL[r] ?? r }))
const departmentOptions = computed(() => departments.value.filter((d) => d.isActive || d.id === ownerDepartmentId.value).map((d) => ({ value: d.id, label: d.name })))

watch(
  () => props.open,
  async (open) => {
    if (!open) return
    const s = props.server
    name.value = s?.name ?? ''
    slug.value = s?.slug ?? ''
    url.value = s?.url ?? ''
    scope.value = s?.scope ?? ''
    clearance.value = s?.clearance ?? 'internal'
    resultLevel.value = s?.resultClassification ?? 'internal'
    residency.value = s?.residency ?? 'OnPrem'
    thirdParty.value = s?.containsThirdPartyText ?? true
    ownerDepartmentId.value = s?.ownerDepartmentId ?? ''
    owners.value = (s?.systemOwnerSubjects ?? []).join('\n')
    active.value = s?.state !== 'disabled'
    form.clear()
    if (!departments.value.length) departments.value = await api.organisation.departments().catch(() => [])
  },
  { immediate: true },
)

async function save(): Promise<void> {
  if (!form.validate({
    name: !name.value.trim() && L.nameRequired,
    slug: !slug.value.trim() && L.slugRequired,
    url: !url.value.trim() && L.urlRequired,
    ownerDepartmentId: !ownerDepartmentId.value && L.chooseDepartment,
  })) return
  const body: ToolServerRequest = {
    name: name.value.trim(), slug: slug.value.trim(), url: url.value.trim(), scope: scope.value.trim() || null, clearance: clearance.value as Level,
    resultClassification: resultLevel.value as Level, residency: residency.value, containsThirdPartyText: thirdParty.value,
    ownerDepartmentId: ownerDepartmentId.value, ownerTeamId: props.server?.ownerTeamId ?? null,
    systemOwnerSubjects: owners.value.split(/\r?\n/).map((o) => o.trim()).filter(Boolean),
  }
  saving.value = true
  try {
    const saved = props.server
      ? await api.toolServers.update(props.server.id, {
          ...body,
          // pending-approval is where a server starts; afterwards a platform admin turns it on and off.
          state: props.server.state === 'pending-approval' ? null : active.value ? 'active' : 'disabled',
          version: props.server.version,
        })
      : await api.toolServers.create(body)
    emit('saved', saved)
    emit('update:open', false)
  } catch (e) {
    form.applyServerError(e)
  } finally {
    saving.value = false
  }
}
</script>

<template>
  <UiDrawer :open="open" :title="editing ? L.edit : L.register" @update:open="emit('update:open', $event)">
    <form id="tool-server-form" class="grid gap-5" novalidate @submit.prevent="save">
      <TextField id="ts-name" v-model="name" :label="L.name" :error="form.errors.name" autocomplete="off" />
      <TextField id="ts-slug" v-model="slug" class="max-w-sm" mono :label="L.slug" :hint="L.slugHint" :error="form.errors.slug" autocomplete="off" />
      <TextField id="ts-url" v-model="url" type="url" inputmode="url" mono :label="L.url" :hint="L.urlHint" :error="form.errors.url" autocomplete="off" />
      <TextField id="ts-scope" v-model="scope" mono :label="L.scope" :hint="L.scopeHint" :error="form.errors.scope" autocomplete="off" />
      <SelectField id="ts-clearance" v-model="clearance" class="max-w-sm" :label="L.clearance" :hint="L.clearanceHint" :options="levelOptions" :error="form.errors.clearance" />
      <SelectField id="ts-result" v-model="resultLevel" class="max-w-sm" :label="L.resultLevel" :hint="L.resultLevelHint" :options="levelOptions" :error="form.errors.resultClassification" />
      <SelectField id="ts-residency" v-model="residency" class="max-w-sm" :label="L.residency" :options="residencyOptions" :error="form.errors.residency" />
      <CheckField v-model="thirdParty" :label="L.thirdParty" :description="L.thirdPartyHint" />
      <SelectField
        id="ts-owner" v-model="ownerDepartmentId" class="max-w-sm" :label="L.ownerDepartment" :options="departmentOptions" :placeholder="L.chooseDepartment"
        :error="form.errors.ownerDepartmentId"
      />
      <TextAreaField id="ts-owners" v-model="owners" mono :rows="3" :label="L.systemOwners" :hint="L.systemOwnersHint" :error="form.errors.systemOwnerSubjects" />
      <CheckField v-if="server && server.state !== 'pending-approval'" v-model="active" :label="L.activeLabel" :description="active ? undefined : L.stateTurnedOff" data-test="active" />
      <InlineError v-if="form.formError.value" :message="form.formError.value" data-test="form-error" />
    </form>
    <template #footer>
      <UiButton variant="primary" type="submit" form="tool-server-form" :loading="saving" data-test="save">{{ editing ? L.save : L.register }}</UiButton>
      <UiButton variant="quiet" @click="emit('update:open', false)">{{ COMMON.cancel }}</UiButton>
    </template>
  </UiDrawer>
</template>
