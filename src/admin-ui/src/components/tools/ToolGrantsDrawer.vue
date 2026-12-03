<script setup lang="ts">
import { computed, ref, useId, watch } from 'vue'
import { api } from '@/api'
import type { ToolGrants, ToolSummary } from '@/api/types'
import CheckField from '@/components/ui/CheckField.vue'
import InlineError from '@/components/ui/InlineError.vue'
import SelectField from '@/components/ui/SelectField.vue'
import TextField from '@/components/ui/TextField.vue'
import UiButton from '@/components/ui/UiButton.vue'
import UiDrawer from '@/components/ui/UiDrawer.vue'
import { useUiStore } from '@/stores/ui'
import { actorText, formatDate } from '@/utils/format'
import { problemMessage } from '@/utils/problem'
import { TOOL_GRANTS as L } from '@/utils/labels'
import { toolRefusal } from '@/utils/tools'

// A tool's access (tools design §4.5, §5.5): allowed (an approved, read-only tool only), every department or the departments
// it is granted to, and its rate limits. The grants are a platform admin's (on a department's request through the platform
// team's intake); a revoke the department's assistants or skills still use is refused with them named (V12, V19).
// Anyone else sees the grants read-only.
const props = defineProps<{ open: boolean; tool: ToolSummary | null; platformAdmin: boolean }>()
const emit = defineEmits<{ (e: 'update:open', value: boolean): void; (e: 'changed'): void }>()
const ui = useUiStore()
const uid = useId()

const grants = ref<ToolGrants | null>(null)
const departments = ref<{ id: string; name: string }[]>([])
const allowed = ref(false)
const allDepartments = ref(false)
const perMinute = ref('')
const perUser = ref('')
const errors = ref<{ perMinute?: string; perUser?: string }>({})
const error = ref<string | null>(null)
/** A refused save, grant or revoke, with the assistants and skills it names. */
const lines = ref<string[]>([])
const adding = ref('')
const busy = ref<string | null>(null)

const candidates = computed(() =>
  departments.value.filter((d) => !grants.value?.grants.some((g) => g.departmentId === d.id)).map((d) => ({ value: d.id, label: d.name })),
)

watch(
  () => [props.open, props.tool?.id] as const,
  async ([open]) => {
    if (!open || !props.tool) return
    const t = props.tool
    allowed.value = t.isAllowed
    allDepartments.value = t.allDepartments
    perMinute.value = String(t.callsPerMinute)
    perUser.value = String(t.callsPerMinutePerUser)
    errors.value = {}
    error.value = null
    lines.value = []
    adding.value = ''
    grants.value = null
    try {
      grants.value = await api.tools.grants(t.id)
    } catch (e) {
      error.value = problemMessage(e)
    }
    if (props.platformAdmin && !departments.value.length) departments.value = await api.organisation.departmentNames().catch(() => [])
  },
  { immediate: true },
)

function whole(raw: string, min: number, max: number): number | null {
  const n = Number(raw.trim())
  return raw.trim() && Number.isInteger(n) && n >= min && n <= max ? n : null
}

async function run(key: string, action: () => Promise<void>): Promise<void> {
  busy.value = key
  error.value = null
  lines.value = []
  try {
    await action()
    emit('changed')
  } catch (e) {
    lines.value = toolRefusal(e)
  } finally {
    busy.value = null
  }
}

async function save(): Promise<void> {
  const minute = whole(perMinute.value, 1, 100_000)
  const user = whole(perUser.value, 1, 10_000)
  errors.value = { perMinute: minute === null ? L.rangeInvalid(1, 100_000) : undefined, perUser: user === null ? L.rangeInvalid(1, 10_000) : undefined }
  if (minute === null || user === null || !props.tool) return
  await run('save', async () => {
    await api.tools.update(props.tool!.id, { isAllowed: allowed.value, allDepartments: allDepartments.value, callsPerMinute: minute, callsPerMinutePerUser: user })
    grants.value = await api.tools.grants(props.tool!.id)
    ui.notify(L.saved)
  })
}

async function grant(): Promise<void> {
  if (!adding.value || !props.tool) return
  const name = departments.value.find((d) => d.id === adding.value)?.name ?? ''
  await run('grant', async () => {
    grants.value = await api.tools.grant(props.tool!.id, adding.value)
    adding.value = ''
    ui.notify(L.granted(name))
  })
}

async function revoke(departmentId: string, name: string): Promise<void> {
  if (!props.tool) return
  await run(departmentId, async () => {
    grants.value = await api.tools.revoke(props.tool!.id, departmentId)
    ui.notify(L.revoked(name))
  })
}
</script>

<template>
  <UiDrawer :open="open" :title="L.title(tool?.name ?? '')" :subtitle="tool?.serverSlug" @update:open="emit('update:open', $event)">
    <div v-if="tool" class="grid gap-6" data-test="grants-drawer">
      <form v-if="platformAdmin" :id="`${uid}-access`" class="grid gap-4" novalidate @submit.prevent="save">
        <CheckField v-model="allowed" :label="L.allowed" :description="L.allowedHint" data-test="allowed" />
        <CheckField v-model="allDepartments" :label="L.allDepartments" :description="L.allDepartmentsHint" data-test="all-departments" />
        <TextField :id="`${uid}-minute`" v-model="perMinute" short inputmode="numeric" :label="L.callsPerMinute" :error="errors.perMinute" />
        <TextField :id="`${uid}-user`" v-model="perUser" short inputmode="numeric" :label="L.callsPerMinutePerUser" :error="errors.perUser" />
        <div><UiButton type="submit" variant="primary" :loading="busy === 'save'" data-test="save-access">{{ L.save }}</UiButton></div>
      </form>

      <section class="grid gap-2" :aria-labelledby="`${uid}-departments`">
        <h3 :id="`${uid}-departments`" class="font-medium">{{ L.departments }}</h3>
        <p v-if="grants?.allDepartments" class="text-fg-2">{{ L.allDepartmentsHint }}</p>
        <p v-if="grants && grants.grants.length === 0 && !grants.allDepartments" class="text-fg-3">{{ L.noGrants }}</p>
        <ul v-else-if="grants" class="divide-y divide-border rounded-card border border-border" data-test="grants">
          <li v-for="g in grants.grants" :key="g.departmentId" class="flex flex-wrap items-center justify-between gap-2 px-3 py-2.5" :data-test="`grant-${g.departmentId}`">
            <span class="min-w-0">
              <span class="block font-medium">{{ g.departmentName }}</span>
              <span class="block text-small text-fg-2">{{ g.grantedBy ? L.grantedBy(actorText(g.grantedBy, g.grantedByName), formatDate(g.grantedAt)) : L.grantedOn(formatDate(g.grantedAt)) }}</span>
            </span>
            <UiButton
              v-if="platformAdmin" size="sm" variant="quiet" :loading="busy === g.departmentId" :aria-label="L.revokeFor(g.departmentName)"
              :data-test="`revoke-${g.departmentId}`" @click="revoke(g.departmentId, g.departmentName)"
            >
              {{ L.revoke }}
            </UiButton>
          </li>
        </ul>
        <form v-if="platformAdmin" class="flex flex-wrap items-end gap-2" novalidate @submit.prevent="grant">
          <SelectField :id="`${uid}-add`" v-model="adding" class="min-w-60" :label="L.add" :options="candidates" :placeholder="L.choose" />
          <UiButton type="submit" :disabled="!adding" :loading="busy === 'grant'" data-test="grant">{{ L.grant }}</UiButton>
        </form>
      </section>

      <div v-if="lines.length" role="alert" class="rounded-control bg-danger-soft p-3 text-small text-danger" data-test="grants-error">
        <ul class="ml-5 list-disc"><li v-for="line in lines" :key="line">{{ line }}</li></ul>
      </div>
    </div>
    <InlineError v-else-if="error" :message="error" />
  </UiDrawer>
</template>
